using AutoMigration.Core.Execution;
using AutoMigration.Core.Models;
using Testcontainers.Oracle;

namespace AutoMigration.Tests;

public sealed class OracleMigrationIntegrationTests : IAsyncLifetime
{
    private readonly OracleContainer _container = new OracleBuilder("gvenzl/oracle-free:23-slim-faststart")
        .Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    [Fact]
    public void Oracle_FullLifecycle_Fresh_Idempotent_RepeatableChange_And_ImmutableBlock()
    {
        var tempScripts = PostgresMigrationIntegrationTests.CopySampleScripts("oracle");
        try
        {
            var runner = new MigrationRunner();
            var options = new MigrationOptions(
                DatabaseProvider.Oracle,
                _container.GetConnectionString(),
                tempScripts,
                AppliedBy: "ci-test");

            // 1. Fresh migrate (V001, V002, R__01, R__02 PL/SQL)
            var firstRun = runner.Migrate(options);
            Assert.True(firstRun.Success, string.Join("; ", firstRun.Errors));
            Assert.Equal(4, firstRun.ExecutedScripts.Count);

            // 2. Idempotency check
            var secondRun = runner.Migrate(options);
            Assert.True(secondRun.Success, string.Join("; ", secondRun.Errors));
            Assert.Empty(secondRun.ExecutedScripts);

            // 3. Modify repeatable PL/SQL script -> only that repeatable script re-runs
            var fnPath = Path.Combine(tempScripts, "repeatable", "R__02_fn_user_order_count.sql");
            File.AppendAllText(fnPath, "\n-- modified plsql comment\n");

            var thirdRun = runner.Migrate(options);
            Assert.True(thirdRun.Success, string.Join("; ", thirdRun.Errors));
            Assert.Equal(["repeatable/R__02_fn_user_order_count.sql"], thirdRun.ExecutedScripts);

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
}
