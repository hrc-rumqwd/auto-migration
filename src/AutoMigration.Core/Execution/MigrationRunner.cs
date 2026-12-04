using System.Diagnostics;
using AutoMigration.Core.Discovery;
using AutoMigration.Core.Journal;
using AutoMigration.Core.Models;
using AutoMigration.Core.Validation;
using DbUp;
using DbUp.Builder;
using DbUp.Engine;
using DbUp.Engine.Output;
using DbUp.Engine.Transactions;
using DbUp.Oracle;
using DbUp.Postgresql;

namespace AutoMigration.Core.Execution;

public sealed record MigrationOptions(
    DatabaseProvider Provider,
    string ConnectionString,
    string ScriptsPath,
    string? TargetVersion = null,
    string? AppliedBy = null);

public sealed record MigrationRunResult(
    bool Success,
    IReadOnlyList<string> ExecutedScripts,
    IReadOnlyList<string> Errors,
    Exception? Exception = null);

public sealed record MigrationStatusResult(
    bool Success,
    IReadOnlyList<AppliedScriptRecord> AppliedScripts,
    IReadOnlyList<MigrationScript> PendingScripts,
    IReadOnlyList<string> Errors);

public sealed class MigrationRunner
{
    private readonly FileSystemScriptProvider _scriptProvider = new();

    public ScriptDiscoveryResult ValidateScripts(string scriptsPath, string? targetVersion = null, bool checkSafety = true)
    {
        var discovery = _scriptProvider.Discover(scriptsPath, targetVersion);
        if (!checkSafety || discovery.Scripts.Count == 0)
        {
            return discovery;
        }

        var safety = DestructiveSqlGuard.Check(discovery.Scripts);
        if (safety.IsSafe)
        {
            return discovery;
        }

        var combinedErrors = discovery.Errors
            .Concat(safety.Violations.Select(v => v.Message))
            .ToList();

        return new ScriptDiscoveryResult(discovery.Scripts, combinedErrors);
    }

    public MigrationStatusResult GetStatus(MigrationOptions options)
    {
        var discovery = _scriptProvider.Discover(options.ScriptsPath, options.TargetVersion);
        if (!discovery.IsValid)
        {
            return new MigrationStatusResult(false, [], [], discovery.Errors);
        }

        var log = new ConsoleUpgradeLog();
        var journal = new ExtendedMigrationJournal(
            options.Provider,
            options.ConnectionString,
            log,
            discovery.Scripts,
            options.AppliedBy);

        var applied = journal.ReadAppliedRecords();
        var immutabilityErrors = ExtendedMigrationJournal.VerifyImmutability(discovery.Scripts, applied);
        var skipSet = new HashSet<string>(journal.GetExecutedScripts(applied), StringComparer.OrdinalIgnoreCase);
        var pending = discovery.Scripts.Where(s => !skipSet.Contains(s.ScriptName)).ToList();

        return new MigrationStatusResult(
            immutabilityErrors.Count == 0,
            applied,
            pending,
            immutabilityErrors);
    }

    public MigrationRunResult Migrate(MigrationOptions options, IUpgradeLog? customLog = null)
    {
        var log = customLog ?? new ConsoleUpgradeLog();
        var discovery = _scriptProvider.Discover(options.ScriptsPath, options.TargetVersion);
        if (!discovery.IsValid)
        {
            return new MigrationRunResult(false, [], discovery.Errors);
        }

        var journal = new ExtendedMigrationJournal(
            options.Provider,
            options.ConnectionString,
            log,
            discovery.Scripts,
            options.AppliedBy);

        // 1. Verify immutability of already-applied versioned scripts BEFORE executing anything
        var applied = journal.ReadAppliedRecords();
        var immutabilityErrors = ExtendedMigrationJournal.VerifyImmutability(discovery.Scripts, applied);
        if (immutabilityErrors.Count > 0)
        {
            return new MigrationRunResult(false, [], immutabilityErrors);
        }

        // 2. Build DbUp UpgradeEngine with ordered SQL scripts
        var sqlScripts = discovery.Scripts
            .Select((s, index) => new SqlScript(
                s.ScriptName,
                s.Content,
                new SqlScriptOptions
                {
                    ScriptType = DbUp.Support.ScriptType.RunOnce,
                    RunGroupOrder = index + 1
                }))
            .ToArray();

        UpgradeEngineBuilder builder;
        if (options.Provider == DatabaseProvider.Postgres)
        {
            builder = DeployChanges.To
                .PostgresqlDatabase(options.ConnectionString)
                .WithTransactionPerScript();
        }
        else if (options.Provider == DatabaseProvider.Oracle)
        {
            builder = DeployChanges.To
                .OracleDatabaseWithDefaultDelimiter(options.ConnectionString)
                .WithoutTransaction();
            builder.Configure(c => c.ConnectionManager = new OracleSmartConnectionManager(options.ConnectionString));
        }
        else
        {
            throw new NotSupportedException($"Unsupported provider: {options.Provider}");
        }

        var engine = builder
            .WithScripts(sqlScripts)
            .JournalTo(journal)
            .LogTo(log)
            .Build();

        var sw = Stopwatch.StartNew();
        var result = engine.PerformUpgrade();
        sw.Stop();

        if (!result.Successful)
        {
            return new MigrationRunResult(
                false,
                result.Scripts.Select(s => s.Name).ToList(),
                [result.Error?.Message ?? "Unknown migration error."],
                result.Error);
        }

        return new MigrationRunResult(
            true,
            result.Scripts.Select(s => s.Name).ToList(),
            []);
    }

    private static IConnectionManager CreateConnectionManager(DatabaseProvider provider, string connectionString)
    {
        return provider switch
        {
            DatabaseProvider.Postgres => new PostgresqlConnectionManager(connectionString),
            DatabaseProvider.Oracle => new OracleSmartConnectionManager(connectionString),
            _ => throw new NotSupportedException($"Unsupported provider: {provider}")
        };
    }
}
