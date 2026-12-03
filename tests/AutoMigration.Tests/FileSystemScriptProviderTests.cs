using AutoMigration.Core.Discovery;
using AutoMigration.Core.Journal;
using AutoMigration.Core.Models;

namespace AutoMigration.Tests;

public sealed class FileSystemScriptProviderTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"automig-unit-{Guid.NewGuid():N}");

    public FileSystemScriptProviderTests()
    {
        Directory.CreateDirectory(Path.Combine(_tempDir, "versioned"));
        Directory.CreateDirectory(Path.Combine(_tempDir, "repeatable"));
    }

    [Fact]
    public void Discover_OrdersVersionedNaturally_BeforeRepeatable()
    {
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "V10__tenth.sql"), "SELECT 10;");
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "V2__second.sql"), "SELECT 2;");
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "V1__first.sql"), "SELECT 1;");
        File.WriteAllText(Path.Combine(_tempDir, "repeatable", "R__02_b.sql"), "SELECT 'b';");
        File.WriteAllText(Path.Combine(_tempDir, "repeatable", "R__01_a.sql"), "SELECT 'a';");

        var provider = new FileSystemScriptProvider();
        var result = provider.Discover(_tempDir);

        Assert.True(result.IsValid);
        Assert.Equal(
            [
                "versioned/V1__first.sql",
                "versioned/V2__second.sql",
                "versioned/V10__tenth.sql",
                "repeatable/R__01_a.sql",
                "repeatable/R__02_b.sql"
            ],
            result.Scripts.Select(s => s.ScriptName).ToArray());
    }

    [Fact]
    public void Discover_RejectsInvalidNamingAndDuplicateVersions()
    {
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "bad_name.sql"), "SELECT 1;");
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "V001__one.sql"), "SELECT 1;");
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "V1__duplicate.sql"), "SELECT 1;");

        var provider = new FileSystemScriptProvider();
        var result = provider.Discover(_tempDir);

        Assert.False(result.IsValid);
        Assert.Equal(2, result.Errors.Count);
    }

    [Fact]
    public void Discover_FiltersByTargetVersion()
    {
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "V001__first.sql"), "SELECT 1;");
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "V002__second.sql"), "SELECT 2;");
        File.WriteAllText(Path.Combine(_tempDir, "versioned", "V003__third.sql"), "SELECT 3;");

        var provider = new FileSystemScriptProvider();
        var result = provider.Discover(_tempDir, targetVersion: "V002");

        Assert.True(result.IsValid);
        Assert.Equal(
            ["versioned/V001__first.sql", "versioned/V002__second.sql"],
            result.Scripts.Select(s => s.ScriptName).ToArray());
    }

    [Fact]
    public void ComputeNormalizedSha256_IgnoresCrlfVsLfDifferences()
    {
        var lf = "CREATE TABLE t (\n  id INT\n);\n";
        var crlf = "CREATE TABLE t (\r\n  id INT\r\n);\r\n";

        Assert.Equal(
            FileSystemScriptProvider.ComputeNormalizedSha256(lf),
            FileSystemScriptProvider.ComputeNormalizedSha256(crlf));
    }

    [Fact]
    public void VerifyImmutability_DetectsModifiedVersionedScript()
    {
        var script = new MigrationScript(
            "versioned/V001__init.sql",
            "V001__init.sql",
            MigrationScriptType.Versioned,
            "V001",
            "000000000001",
            "init",
            "CREATE TABLE x (id INT);",
            "new_hash_1234567890");

        var applied = new AppliedScriptRecord(
            "versioned/V001__init.sql",
            MigrationScriptType.Versioned,
            "V001",
            "old_hash_0987654321",
            DateTime.UtcNow,
            10,
            "tester");

        var errors = ExtendedMigrationJournal.VerifyImmutability([script], [applied]);

        Assert.Single(errors);
        Assert.Contains("Checksum mismatch", errors[0]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
