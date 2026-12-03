using AutoMigration.Core.Execution;
using AutoMigration.Core.Models;
using Testcontainers.PostgreSql;

namespace AutoMigration.Tests;

public sealed class PostgresMigrationIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("appdb")
        .WithUsername("appuser")
        .WithPassword("apppass")
        .Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    [Fact]
    public void Postgres_FullLifecycle_Fresh_Idempotent_RepeatableChange_And_ImmutableBlock()
    {
        var tempScripts = CopySampleScripts("postgres");
        try
        {
            var runner = new MigrationRunner();
            var options = new MigrationOptions(
                DatabaseProvider.Postgres,
                _container.GetConnectionString(),
                tempScripts,
                AppliedBy: "ci-test");

            // 1. Fresh migrate
            var firstRun = runner.Migrate(options);
            Assert.True(firstRun.Success, string.Join("; ", firstRun.Errors));
            Assert.Equal(4, firstRun.ExecutedScripts.Count);

            // 2. Idempotency check
            var secondRun = runner.Migrate(options);
            Assert.True(secondRun.Success, string.Join("; ", secondRun.Errors));
            Assert.Empty(secondRun.ExecutedScripts);

            // 3. Modify repeatable script -> only that repeatable script re-runs
            var viewPath = Path.Combine(tempScripts, "repeatable", "R__01_views_summary.sql");
            File.AppendAllText(viewPath, "\n-- modified view comment\n");

            var thirdRun = runner.Migrate(options);
            Assert.True(thirdRun.Success, string.Join("; ", thirdRun.Errors));
            Assert.Equal(["repeatable/R__01_views_summary.sql"], thirdRun.ExecutedScripts);

            // 4. Modify already-applied versioned script -> must fail checksum immutability
            var v1Path = Path.Combine(tempScripts, "versioned", "V001__init_core_tables.sql");
            File.AppendAllText(v1Path, "\n-- illegal edit\n");

            var fourthRun = runner.Migrate(options);
            Assert.False(fourthRun.Success);
            Assert.Contains(fourthRun.Errors, e => e.Contains("Checksum mismatch", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(tempScripts, recursive: true);
        }
    }

    [Fact]
    public async Task Postgres_TargetVersion_StopsAtSpecifiedVersion()
    {
        await using var freshDb = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("targetdb")
            .WithUsername("appuser")
            .WithPassword("apppass")
            .Build();
        await freshDb.StartAsync();

        var tempScripts = CopySampleScripts("postgres");
        try
        {
            var runner = new MigrationRunner();
            var options = new MigrationOptions(
                DatabaseProvider.Postgres,
                freshDb.GetConnectionString(),
                tempScripts,
                TargetVersion: "V001");

            var result = runner.Migrate(options);
            Assert.True(result.Success, string.Join("; ", result.Errors));
            Assert.Contains("versioned/V001__init_core_tables.sql", result.ExecutedScripts);
            Assert.DoesNotContain("versioned/V002__add_audit_columns.sql", result.ExecutedScripts);
        }
        finally
        {
            Directory.Delete(tempScripts, recursive: true);
        }
    }

    internal static string CopySampleScripts(string providerFolder)
    {
        var source = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "migrations", providerFolder));
        var dest = Path.Combine(Path.GetTempPath(), $"automig-it-{providerFolder}-{Guid.NewGuid():N}");

        var versionedDest = Path.Combine(dest, "versioned");
        var repeatableDest = Path.Combine(dest, "repeatable");
        Directory.CreateDirectory(versionedDest);
        Directory.CreateDirectory(repeatableDest);

        string[] baselineVersioned = ["V001__init_core_tables.sql", "V002__add_audit_columns.sql"];
        string[] baselineRepeatable = ["R__01_views_summary.sql", "R__02_fn_user_order_count.sql"];

        foreach (var file in baselineVersioned)
        {
            File.Copy(Path.Combine(source, "versioned", file), Path.Combine(versionedDest, file));
        }

        foreach (var file in baselineRepeatable)
        {
            File.Copy(Path.Combine(source, "repeatable", file), Path.Combine(repeatableDest, file));
        }

        return dest;
    }
}
