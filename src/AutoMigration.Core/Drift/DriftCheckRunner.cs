using AutoMigration.Core.Execution;
using AutoMigration.Core.Models;

namespace AutoMigration.Core.Drift;

public sealed record DriftCheckOptions(
    DatabaseProvider Provider,
    string TargetConnectionString,
    string EphemeralConnectionString,
    string ScriptsPath);

public sealed record DriftCheckResult(
    bool Success,
    SchemaDriftReport? Report,
    IReadOnlyList<string> Errors);

public sealed class DriftCheckRunner
{
    private readonly MigrationRunner _migrationRunner = new();

    public DriftCheckResult Run(DriftCheckOptions options)
    {
        ISchemaInspector inspector = options.Provider switch
        {
            DatabaseProvider.Postgres => new PostgresSchemaInspector(),
            DatabaseProvider.Oracle => new OracleSchemaInspector(),
            _ => throw new NotSupportedException($"Unsupported provider: {options.Provider}")
        };

        var targetCurrentVersion = inspector.GetCurrentVersion(options.TargetConnectionString);

        if (!string.IsNullOrWhiteSpace(targetCurrentVersion))
        {
            var migrateEphemeral = _migrationRunner.Migrate(new MigrationOptions(
                options.Provider,
                options.EphemeralConnectionString,
                options.ScriptsPath,
                TargetVersion: targetCurrentVersion,
                AppliedBy: "drift-check-ephemeral"));

            if (!migrateEphemeral.Success)
            {
                return new DriftCheckResult(false, null, migrateEphemeral.Errors);
            }
        }

        var expectedSnapshot = inspector.Inspect(options.EphemeralConnectionString);
        var actualSnapshot = inspector.Inspect(options.TargetConnectionString);

        var report = SchemaDiffEngine.Compare(
            options.Provider.ToString(),
            targetCurrentVersion,
            expectedSnapshot,
            actualSnapshot);

        return new DriftCheckResult(true, report, []);
    }
}
