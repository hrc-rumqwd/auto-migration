namespace AutoMigration.Core.Models;

public enum DatabaseProvider
{
    Postgres,
    Oracle
}

public enum MigrationScriptType
{
    Versioned,
    Repeatable
}

public sealed record MigrationScript(
    string ScriptName,
    string FullPath,
    MigrationScriptType ScriptType,
    string? Version,
    string SortKey,
    string Description,
    string Content,
    string Sha256Checksum);

public sealed record AppliedScriptRecord(
    string ScriptName,
    MigrationScriptType ScriptType,
    string? Version,
    string ChecksumSha256,
    DateTime AppliedAtUtc,
    long ExecutionMs,
    string AppliedBy);
