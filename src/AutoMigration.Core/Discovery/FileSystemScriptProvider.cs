using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AutoMigration.Core.Models;

namespace AutoMigration.Core.Discovery;

public sealed partial class FileSystemScriptProvider
{
    [GeneratedRegex(@"^V(\d+(?:[._]\d+)*)__([a-z0-9_]+)\.sql$", RegexOptions.Compiled)]
    private static partial Regex VersionedFileRegex();

    [GeneratedRegex(@"^R__([a-z0-9_]+)\.sql$", RegexOptions.Compiled)]
    private static partial Regex RepeatableFileRegex();

    public ScriptDiscoveryResult Discover(string scriptsRootPath, string? targetVersion = null, bool includeRepeatable = true)
    {
        if (!Directory.Exists(scriptsRootPath))
        {
            return new ScriptDiscoveryResult([], [$"Scripts directory not found: '{scriptsRootPath}'"]);
        }

        var errors = new List<string>();
        var versionedScripts = new List<MigrationScript>();
        var repeatableScripts = new List<MigrationScript>();
        var seenVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var versionedDir = Path.Combine(scriptsRootPath, "versioned");
        if (Directory.Exists(versionedDir))
        {
            foreach (var file in Directory.GetFiles(versionedDir, "*.sql", SearchOption.TopDirectoryOnly))
            {
                var fileName = Path.GetFileName(file);
                var match = VersionedFileRegex().Match(fileName);
                if (!match.Success)
                {
                    errors.Add($"Invalid versioned script name '{fileName}'. Expected pattern: V{{number}}__{{snake_case_description}}.sql (e.g., V001__init_core_tables.sql).");
                    continue;
                }

                var rawVersion = match.Groups[1].Value;
                var normalizedVersion = $"V{rawVersion}";
                var sortKey = BuildVersionSortKey(rawVersion);

                if (seenVersions.TryGetValue(sortKey, out var existingFile))
                {
                    errors.Add($"Duplicate version '{normalizedVersion}' found in '{fileName}' and '{existingFile}'.");
                    continue;
                }

                seenVersions[sortKey] = fileName;
                var content = File.ReadAllText(file, Encoding.UTF8);
                versionedScripts.Add(new MigrationScript(
                    ScriptName: $"versioned/{fileName}",
                    FullPath: file,
                    ScriptType: MigrationScriptType.Versioned,
                    Version: normalizedVersion,
                    SortKey: sortKey,
                    Description: match.Groups[2].Value,
                    Content: content,
                    Sha256Checksum: ComputeNormalizedSha256(content)));
            }
        }

        var repeatableDir = Path.Combine(scriptsRootPath, "repeatable");
        if (includeRepeatable && Directory.Exists(repeatableDir))
        {
            foreach (var file in Directory.GetFiles(repeatableDir, "*.sql", SearchOption.TopDirectoryOnly))
            {
                var fileName = Path.GetFileName(file);
                var match = RepeatableFileRegex().Match(fileName);
                if (!match.Success)
                {
                    errors.Add($"Invalid repeatable script name '{fileName}'. Expected pattern: R__{{snake_case_description}}.sql (e.g., R__01_views_summary.sql).");
                    continue;
                }

                var content = File.ReadAllText(file, Encoding.UTF8);
                repeatableScripts.Add(new MigrationScript(
                    ScriptName: $"repeatable/{fileName}",
                    FullPath: file,
                    ScriptType: MigrationScriptType.Repeatable,
                    Version: null,
                    SortKey: fileName,
                    Description: match.Groups[1].Value,
                    Content: content,
                    Sha256Checksum: ComputeNormalizedSha256(content)));
            }
        }

        // Check for stray .sql files in root
        foreach (var strayFile in Directory.GetFiles(scriptsRootPath, "*.sql", SearchOption.TopDirectoryOnly))
        {
            errors.Add($"Stray SQL file '{Path.GetFileName(strayFile)}' in root '{scriptsRootPath}'. Place scripts under 'versioned/' or 'repeatable/'.");
        }

        versionedScripts.Sort((a, b) => string.CompareOrdinal(a.SortKey, b.SortKey));
        repeatableScripts.Sort((a, b) => string.CompareOrdinal(a.SortKey, b.SortKey));

        if (!string.IsNullOrWhiteSpace(targetVersion))
        {
            var normalizedTarget = targetVersion.StartsWith('V') || targetVersion.StartsWith('v')
                ? targetVersion[1..]
                : targetVersion;
            var targetSortKey = BuildVersionSortKey(normalizedTarget);
            versionedScripts = versionedScripts
                .Where(s => string.CompareOrdinal(s.SortKey, targetSortKey) <= 0)
                .ToList();
        }

        var allScripts = new List<MigrationScript>(versionedScripts.Count + repeatableScripts.Count);
        allScripts.AddRange(versionedScripts);
        allScripts.AddRange(repeatableScripts);

        return new ScriptDiscoveryResult(allScripts, errors);
    }

    public static string BuildVersionSortKey(string rawVersion)
    {
        var parts = rawVersion.Split(['.', '_'], StringSplitOptions.RemoveEmptyEntries);
        return string.Join(".", parts.Select(p => p.PadLeft(12, '0')));
    }

    public static string ComputeNormalizedSha256(string content)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
        var bytes = Encoding.UTF8.GetBytes(normalized);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }
}

public sealed record ScriptDiscoveryResult(
    IReadOnlyList<MigrationScript> Scripts,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}
