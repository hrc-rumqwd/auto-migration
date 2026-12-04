using System.Data;
using AutoMigration.Core.Models;
using DbUp.Engine;
using DbUp.Engine.Output;
using Npgsql;
using Oracle.ManagedDataAccess.Client;

namespace AutoMigration.Core.Journal;

public sealed class ExtendedMigrationJournal : IJournal
{
    public const string TableName = "schema_migration_history";

    private readonly DatabaseProvider _provider;
    private readonly string _connectionString;
    private readonly IUpgradeLog _log;
    private readonly IReadOnlyDictionary<string, MigrationScript> _scriptsByName;
    private readonly string _appliedBy;
    private readonly Dictionary<string, long> _executionTimingsMs = new(StringComparer.OrdinalIgnoreCase);

    public ExtendedMigrationJournal(
        DatabaseProvider provider,
        string connectionString,
        IUpgradeLog log,
        IEnumerable<MigrationScript> discoveredScripts,
        string? appliedBy = null)
    {
        _provider = provider;
        _connectionString = connectionString;
        _log = log;
        _scriptsByName = discoveredScripts.ToDictionary(s => s.ScriptName, StringComparer.OrdinalIgnoreCase);
        _appliedBy = string.IsNullOrWhiteSpace(appliedBy)
            ? $"{Environment.UserName}@{Environment.MachineName}"
            : appliedBy;
    }

    public void RecordExecutionTime(string scriptName, long elapsedMs)
    {
        _executionTimingsMs[scriptName] = elapsedMs;
    }

    public void EnsureTableExistsAndIsLatestVersion(Func<IDbCommand> dbCommandFactory)
    {
        EnsureJournalTableExists(dbCommandFactory);
    }

    public string[] GetExecutedScripts()
        => GetExecutedScripts(ReadAppliedRecords());

    public string[] GetExecutedScripts(IReadOnlyList<AppliedScriptRecord> applied)
    {
        // For Versioned scripts: always skip if already recorded in journal.
        // For Repeatable scripts: skip ONLY if the recorded SHA-256 matches the current file's SHA-256.
        var skipList = new List<string>();
        foreach (var record in applied)
        {
            if (record.ScriptType == MigrationScriptType.Versioned)
            {
                skipList.Add(record.ScriptName);
            }
            else if (_scriptsByName.TryGetValue(record.ScriptName, out var currentScript) &&
                     string.Equals(record.ChecksumSha256, currentScript.Sha256Checksum, StringComparison.OrdinalIgnoreCase))
            {
                skipList.Add(record.ScriptName);
            }
        }

        return skipList.ToArray();
    }

    public IReadOnlyList<AppliedScriptRecord> ReadAppliedRecords()
    {
        var records = new List<AppliedScriptRecord>();
        using IDbConnection connection = _provider == DatabaseProvider.Postgres
            ? new NpgsqlConnection(_connectionString)
            : new OracleConnection(_connectionString);
        connection.Open();

        EnsureJournalTableExists(() => connection.CreateCommand());

        using var cmd = connection.CreateCommand();
        cmd.CommandText = _provider == DatabaseProvider.Postgres
            ? $"SELECT script_name, script_type, version, checksum_sha256, applied_at_utc, execution_ms, applied_by FROM {TableName} ORDER BY id ASC"
            : $"SELECT SCRIPT_NAME, SCRIPT_TYPE, VERSION, CHECKSUM_SHA256, APPLIED_AT_UTC, EXECUTION_MS, APPLIED_BY FROM SCHEMA_MIGRATION_HISTORY ORDER BY ID ASC";

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var scriptName = reader.GetString(0);
            var scriptTypeRaw = reader.GetString(1);
            var scriptType = Enum.Parse<MigrationScriptType>(scriptTypeRaw, ignoreCase: true);
            var version = reader.IsDBNull(2) ? null : reader.GetString(2);
            var checksum = reader.GetString(3);
            var appliedAtUtc = DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
            var executionMs = Convert.ToInt64(reader.GetValue(5));
            var appliedBy = reader.GetString(6);

            records.Add(new AppliedScriptRecord(
                scriptName,
                scriptType,
                version,
                checksum,
                appliedAtUtc,
                executionMs,
                appliedBy));
        }

        return records;
    }

    public void StoreExecutedScript(SqlScript script, Func<IDbCommand> dbCommandFactory)
    {
        EnsureJournalTableExists(dbCommandFactory);

        if (!_scriptsByName.TryGetValue(script.Name, out var meta))
        {
            throw new InvalidOperationException($"Script metadata not found for '{script.Name}'.");
        }

        var elapsedMs = _executionTimingsMs.TryGetValue(script.Name, out var ms) ? ms : 0;
        var appliedAt = DateTime.UtcNow;

        using var cmd = dbCommandFactory();
        if (_provider == DatabaseProvider.Postgres)
        {
            cmd.CommandText = $@"
INSERT INTO {TableName} (script_name, script_type, version, checksum_sha256, applied_at_utc, execution_ms, applied_by)
VALUES (@script_name, @script_type, @version, @checksum_sha256, @applied_at_utc, @execution_ms, @applied_by)
ON CONFLICT (script_name) DO UPDATE SET
    checksum_sha256 = EXCLUDED.checksum_sha256,
    applied_at_utc = EXCLUDED.applied_at_utc,
    execution_ms = EXCLUDED.execution_ms,
    applied_by = EXCLUDED.applied_by;";
        }
        else
        {
            cmd.CommandText = @"
MERGE INTO SCHEMA_MIGRATION_HISTORY target
USING (SELECT :script_name AS SCRIPT_NAME FROM DUAL) src
ON (target.SCRIPT_NAME = src.SCRIPT_NAME)
WHEN MATCHED THEN
    UPDATE SET
        CHECKSUM_SHA256 = :checksum_sha256,
        APPLIED_AT_UTC = :applied_at_utc,
        EXECUTION_MS = :execution_ms,
        APPLIED_BY = :applied_by
WHEN NOT MATCHED THEN
    INSERT (SCRIPT_NAME, SCRIPT_TYPE, VERSION, CHECKSUM_SHA256, APPLIED_AT_UTC, EXECUTION_MS, APPLIED_BY)
    VALUES (:script_name, :script_type, :version, :checksum_sha256, :applied_at_utc, :execution_ms, :applied_by)";
        }

        // Oracle ODP.NET binds by position by default unless BindByName is true
        TrySetOracleBindByName(cmd);

        if (_provider == DatabaseProvider.Postgres)
        {
            AddParam(cmd, "@script_name", meta.ScriptName);
            AddParam(cmd, "@script_type", meta.ScriptType.ToString());
            AddParam(cmd, "@version", (object?)meta.Version ?? DBNull.Value);
            AddParam(cmd, "@checksum_sha256", meta.Sha256Checksum);
            AddParam(cmd, "@applied_at_utc", appliedAt);
            AddParam(cmd, "@execution_ms", elapsedMs);
            AddParam(cmd, "@applied_by", _appliedBy);
        }
        else
        {
            AddParam(cmd, "script_name", meta.ScriptName);
            AddParam(cmd, "checksum_sha256", meta.Sha256Checksum);
            AddParam(cmd, "applied_at_utc", appliedAt);
            AddParam(cmd, "execution_ms", elapsedMs);
            AddParam(cmd, "applied_by", _appliedBy);
            AddParam(cmd, "script_type", meta.ScriptType.ToString());
            AddParam(cmd, "version", (object?)meta.Version ?? DBNull.Value);
        }

        cmd.ExecuteNonQuery();
        _log.LogInformation("Recorded {0} ({1}) in {2}.", meta.ScriptName, meta.Sha256Checksum[..12], TableName);
    }

    public static IReadOnlyList<string> VerifyImmutability(
        IReadOnlyList<MigrationScript> discoveredScripts,
        IReadOnlyList<AppliedScriptRecord> appliedRecords)
    {
        var errors = new List<string>();
        var discoveredByName = discoveredScripts.ToDictionary(s => s.ScriptName, StringComparer.OrdinalIgnoreCase);

        foreach (var applied in appliedRecords.Where(r => r.ScriptType == MigrationScriptType.Versioned))
        {
            if (!discoveredByName.TryGetValue(applied.ScriptName, out var current))
            {
                errors.Add($"Applied versioned script '{applied.ScriptName}' is missing from repository.");
                continue;
            }

            if (!string.Equals(applied.ChecksumSha256, current.Sha256Checksum, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(
                    $"Checksum mismatch for already-applied versioned script '{applied.ScriptName}'. " +
                    $"Expected '{applied.ChecksumSha256[..12]}...', found '{current.Sha256Checksum[..12]}...'. " +
                    "Versioned scripts are immutable; create a new versioned script instead.");
            }
        }

        return errors;
    }

    private void EnsureJournalTableExists(Func<IDbCommand> dbCommandFactory)
    {
        if (_provider == DatabaseProvider.Postgres)
        {
            using var cmd = dbCommandFactory();
            cmd.CommandText = $@"
CREATE TABLE IF NOT EXISTS {TableName} (
    id SERIAL PRIMARY KEY,
    script_name VARCHAR(512) NOT NULL UNIQUE,
    script_type VARCHAR(20) NOT NULL,
    version VARCHAR(64) NULL,
    checksum_sha256 VARCHAR(64) NOT NULL,
    applied_at_utc TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW(),
    execution_ms BIGINT NOT NULL DEFAULT 0,
    applied_by VARCHAR(128) NOT NULL
);";
            cmd.ExecuteNonQuery();
        }
        else
        {
            using var checkCmd = dbCommandFactory();
            checkCmd.CommandText = "SELECT COUNT(*) FROM USER_TABLES WHERE TABLE_NAME = 'SCHEMA_MIGRATION_HISTORY'";
            var exists = Convert.ToInt32(checkCmd.ExecuteScalar()) > 0;
            if (!exists)
            {
                using var createCmd = dbCommandFactory();
                createCmd.CommandText = @"
CREATE TABLE SCHEMA_MIGRATION_HISTORY (
    ID NUMBER GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    SCRIPT_NAME VARCHAR2(512) NOT NULL UNIQUE,
    SCRIPT_TYPE VARCHAR2(20) NOT NULL,
    VERSION VARCHAR2(64) NULL,
    CHECKSUM_SHA256 VARCHAR2(64) NOT NULL,
    APPLIED_AT_UTC TIMESTAMP NOT NULL,
    EXECUTION_MS NUMBER(19) DEFAULT 0 NOT NULL,
    APPLIED_BY VARCHAR2(128) NOT NULL
)";
                createCmd.ExecuteNonQuery();
            }
        }
    }

    private static void AddParam(IDbCommand cmd, string name, object value)
    {
        var param = cmd.CreateParameter();
        param.ParameterName = name;
        param.Value = value;
        cmd.Parameters.Add(param);
    }

    private static void TrySetOracleBindByName(IDbCommand cmd)
    {
        var prop = cmd.GetType().GetProperty("BindByName");
        if (prop is not null && prop.CanWrite)
        {
            prop.SetValue(cmd, true);
        }
    }
}
