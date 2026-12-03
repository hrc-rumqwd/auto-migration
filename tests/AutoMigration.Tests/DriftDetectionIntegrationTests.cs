using AutoMigration.Core.Drift;
using AutoMigration.Core.Execution;
using AutoMigration.Core.Models;
using Npgsql;
using Oracle.ManagedDataAccess.Client;
using Testcontainers.Oracle;
using Testcontainers.PostgreSql;

namespace AutoMigration.Tests;

public sealed class DriftDetectionIntegrationTests
{
    [Fact]
    public async Task Postgres_DriftCheck_ZeroFalsePositives_VersionBound_And_DetectsManualDrift()
    {
        await using var targetDb = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("targetdb").WithUsername("appuser").WithPassword("apppass").Build();
        await using var ephemeralV1 = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("ephv1").WithUsername("appuser").WithPassword("apppass").Build();
        await using var ephemeralV2 = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("ephv2").WithUsername("appuser").WithPassword("apppass").Build();

        await Task.WhenAll(targetDb.StartAsync(), ephemeralV1.StartAsync(), ephemeralV2.StartAsync());

        var scripts = PostgresMigrationIntegrationTests.CopySampleScripts("postgres");
        try
        {
            var migrator = new MigrationRunner();
            var driftRunner = new DriftCheckRunner();

            // 1. Target at V001 while repo already has V001 + V002 -> ephemeral stops at V001 -> NO DRIFT
            var m1 = migrator.Migrate(new MigrationOptions(
                DatabaseProvider.Postgres, targetDb.GetConnectionString(), scripts, TargetVersion: "V001"));
            Assert.True(m1.Success, string.Join("; ", m1.Errors));

            var checkAtV1 = driftRunner.Run(new DriftCheckOptions(
                DatabaseProvider.Postgres, targetDb.GetConnectionString(), ephemeralV1.GetConnectionString(), scripts));
            Assert.True(checkAtV1.Success, string.Join("; ", checkAtV1.Errors));
            Assert.NotNull(checkAtV1.Report);
            Assert.Equal("V001", checkAtV1.Report.TargetCurrentVersion);
            Assert.False(checkAtV1.Report.HasDrift, checkAtV1.Report.FormatConsole());

            // 2. Upgrade target to V002, then simulate manual out-of-band drift
            var m2 = migrator.Migrate(new MigrationOptions(
                DatabaseProvider.Postgres, targetDb.GetConnectionString(), scripts));
            Assert.True(m2.Success, string.Join("; ", m2.Errors));

            await using (var conn = new NpgsqlConnection(targetDb.GetConnectionString()))
            {
                await conn.OpenAsync();
                await using var cmd = new NpgsqlCommand(@"
                    ALTER TABLE users ADD COLUMN rogue_col VARCHAR(50);
                    DROP INDEX idx_orders_user_id;", conn);
                await cmd.ExecuteNonQueryAsync();
            }

            var checkAfterDrift = driftRunner.Run(new DriftCheckOptions(
                DatabaseProvider.Postgres, targetDb.GetConnectionString(), ephemeralV2.GetConnectionString(), scripts));
            Assert.True(checkAfterDrift.Success, string.Join("; ", checkAfterDrift.Errors));
            Assert.NotNull(checkAfterDrift.Report);
            Assert.True(checkAfterDrift.Report.HasDrift);
            Assert.Contains(checkAfterDrift.Report.Items, i =>
                i.ChangeType == DriftChangeType.ExtraInTarget &&
                i.ObjectType == SchemaObjectType.Column &&
                i.ObjectName == "users.rogue_col");
            Assert.Contains(checkAfterDrift.Report.Items, i =>
                i.ChangeType == DriftChangeType.MissingInTarget &&
                i.ObjectType == SchemaObjectType.Index &&
                i.ObjectName.Contains("user_id", StringComparison.OrdinalIgnoreCase));

            // Verify CLI exit code 2 + report artifact generation
            var reportPath = Path.Combine(Path.GetTempPath(), $"pg-drift-{Guid.NewGuid():N}.md");
            try
            {
                var exitCode = AutoMigration.Cli.Program.Main([
                    "drift-check",
                    "--provider", "postgres",
                    "--target-connection", targetDb.GetConnectionString(),
                    "--ephemeral-connection", ephemeralV2.GetConnectionString(),
                    "--scripts-path", scripts,
                    "--report-path", reportPath
                ]);
                Assert.Equal(2, exitCode);
                Assert.True(File.Exists(reportPath));
                var md = await File.ReadAllTextAsync(reportPath);
                Assert.Contains("rogue_col", md);
            }
            finally
            {
                if (File.Exists(reportPath)) File.Delete(reportPath);
            }
        }
        finally
        {
            Directory.Delete(scripts, recursive: true);
        }
    }

    [Fact]
    public async Task Oracle_DriftCheck_ZeroFalsePositives_And_DetectsManualDrift()
    {
        await using var targetDb = new OracleBuilder("gvenzl/oracle-free:23-slim-faststart").Build();
        await using var ephemeralClean = new OracleBuilder("gvenzl/oracle-free:23-slim-faststart").Build();
        await using var ephemeralDrift = new OracleBuilder("gvenzl/oracle-free:23-slim-faststart").Build();

        await Task.WhenAll(targetDb.StartAsync(), ephemeralClean.StartAsync(), ephemeralDrift.StartAsync());

        var scripts = PostgresMigrationIntegrationTests.CopySampleScripts("oracle");
        try
        {
            var migrator = new MigrationRunner();
            var driftRunner = new DriftCheckRunner();

            var mTarget = migrator.Migrate(new MigrationOptions(
                DatabaseProvider.Oracle, targetDb.GetConnectionString(), scripts));
            Assert.True(mTarget.Success, string.Join("; ", mTarget.Errors));

            // 1. Clean check -> 0 false positives (SYS_C*, DATA_DEFAULT, USER_VIEWS, USER_SOURCE)
            var cleanCheck = driftRunner.Run(new DriftCheckOptions(
                DatabaseProvider.Oracle, targetDb.GetConnectionString(), ephemeralClean.GetConnectionString(), scripts));
            Assert.True(cleanCheck.Success, string.Join("; ", cleanCheck.Errors));
            Assert.NotNull(cleanCheck.Report);
            Assert.False(cleanCheck.Report.HasDrift, cleanCheck.Report.FormatConsole());

            // 2. Simulate manual out-of-band column addition on Oracle target
            await using (var conn = new OracleConnection(targetDb.GetConnectionString()))
            {
                await conn.OpenAsync();
                await using var cmd = new OracleCommand("ALTER TABLE USERS ADD (ROGUE_COL VARCHAR2(50))", conn);
                await cmd.ExecuteNonQueryAsync();
            }

            var driftCheck = driftRunner.Run(new DriftCheckOptions(
                DatabaseProvider.Oracle, targetDb.GetConnectionString(), ephemeralDrift.GetConnectionString(), scripts));
            Assert.True(driftCheck.Success, string.Join("; ", driftCheck.Errors));
            Assert.NotNull(driftCheck.Report);
            Assert.True(driftCheck.Report.HasDrift);
            Assert.Contains(driftCheck.Report.Items, i =>
                i.ChangeType == DriftChangeType.ExtraInTarget &&
                i.ObjectType == SchemaObjectType.Column &&
                i.ObjectName == "users.rogue_col");
        }
        finally
        {
            Directory.Delete(scripts, recursive: true);
        }
    }
}
