using AutoMigration.Core.Execution;
using AutoMigration.Core.Models;
using AutoMigration.Core.Validation;

namespace AutoMigration.Tests;

public sealed class DestructiveSqlGuardTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"automig-guard-{Guid.NewGuid():N}");

    public DestructiveSqlGuardTests()
    {
        Directory.CreateDirectory(Path.Combine(_tempDir, "versioned"));
        Directory.CreateDirectory(Path.Combine(_tempDir, "repeatable"));
    }

    [Theory]
    [InlineData("DROP TABLE users;", "SAFETY001")]
    [InlineData("DROP TABLE IF EXISTS orders CASCADE;", "SAFETY001")]
    [InlineData("TRUNCATE TABLE audit_logs;", "SAFETY002")]
    [InlineData("TRUNCATE sessions;", "SAFETY002")]
    [InlineData("ALTER TABLE users DROP COLUMN legacy_pin;", "SAFETY003")]
    [InlineData("ALTER TABLE ORDERS DROP (TEMP_COL, OLD_FLAG);", "SAFETY003")]
    [InlineData("DROP SCHEMA reporting;", "SAFETY004")]
    public void Check_BlocksDestructiveSql_WithoutAnnotation(string sql, string expectedRuleId)
    {
        var script = CreateScript("versioned/V001__destructive.sql", sql);
        var result = DestructiveSqlGuard.Check([script]);

        Assert.False(result.IsSafe);
        Assert.Contains(result.Violations, v => v.RuleId == expectedRuleId);
    }

    [Theory]
    [InlineData("-- @allow-destructive: JIRA-123\nDROP TABLE legacy_users;")]
    [InlineData("/* cleanup */\n-- @allow-destructive: OPS-999\nTRUNCATE TABLE temp_stage;")]
    [InlineData("-- @allow-destructive: DBA-42\nALTER TABLE users DROP COLUMN old_col;")]
    public void Check_AllowsDestructiveSql_WithExplicitAnnotation(string sql)
    {
        var script = CreateScript("versioned/V002__approved.sql", sql);
        var result = DestructiveSqlGuard.Check([script]);

        Assert.True(result.IsSafe);
        Assert.Empty(result.Violations);
        Assert.Single(result.ApprovedScripts);
    }

    [Fact]
    public void Check_IgnoresDestructiveKeywords_InsideCommentsAndStringLiterals()
    {
        const string sql = """
            -- Do not run DROP TABLE users; here
            /* Multi-line comment: TRUNCATE TABLE orders; ALTER TABLE t DROP COLUMN c; */
            INSERT INTO audit_notes (id, note) VALUES (1, 'DROP TABLE users; TRUNCATE orders;');
            CREATE TABLE safe_table (id INT PRIMARY KEY);
            """;

        var script = CreateScript("versioned/V003__safe.sql", sql);
        var result = DestructiveSqlGuard.Check([script]);

        Assert.True(result.IsSafe);
        Assert.Empty(result.Violations);
    }

    [Fact]
    public void ValidateScripts_FailsOnUnannotatedDropTable_AndPassesWhenAnnotated()
    {
        var file = Path.Combine(_tempDir, "versioned", "V001__drop_it.sql");
        File.WriteAllText(file, "DROP TABLE temp_data;");

        var runner = new MigrationRunner();
        var failed = runner.ValidateScripts(_tempDir);
        Assert.False(failed.IsValid);
        Assert.Contains(failed.Errors, e => e.Contains("SAFETY001", StringComparison.Ordinal));

        File.WriteAllText(file, "-- @allow-destructive: TICKET-101\nDROP TABLE temp_data;");
        var passed = runner.ValidateScripts(_tempDir);
        Assert.True(passed.IsValid);
        Assert.Empty(passed.Errors);
    }

    private static MigrationScript CreateScript(string name, string content) => new(
        ScriptName: name,
        FullPath: name,
        ScriptType: MigrationScriptType.Versioned,
        Version: "V001",
        SortKey: "000000000001",
        Description: "test",
        Content: content,
        Sha256Checksum: "0000");

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
