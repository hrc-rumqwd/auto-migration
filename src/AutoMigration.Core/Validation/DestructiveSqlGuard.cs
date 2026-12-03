using System.Text;
using System.Text.RegularExpressions;
using AutoMigration.Core.Models;

namespace AutoMigration.Core.Validation;

public sealed record SafetyViolation(
    string ScriptName,
    string RuleId,
    string Message);

public sealed record SafetyCheckResult(
    IReadOnlyList<SafetyViolation> Violations,
    IReadOnlyList<string> ApprovedScripts)
{
    public bool IsSafe => Violations.Count == 0;
}

/// <summary>
/// Scans SQL migration scripts for destructive operations (DROP TABLE, TRUNCATE, DROP COLUMN, DROP SCHEMA/DATABASE)
/// and blocks them unless an explicit '-- @allow-destructive: &lt;ticket&gt;' annotation is present.
/// </summary>
public static partial class DestructiveSqlGuard
{
    [GeneratedRegex(@"--\s*@allow-destructive:\s*(?<ticket>\S+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AllowDestructiveRegex();

    private static readonly (string RuleId, Regex Pattern, string Description)[] Rules =
    [
        (
            "SAFETY001",
            new Regex(@"\bDROP\s+TABLE\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "DROP TABLE"
        ),
        (
            "SAFETY002",
            new Regex(@"\bTRUNCATE\s+(?:TABLE\s+)?[A-Za-z0-9_.""]+", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "TRUNCATE"
        ),
        (
            "SAFETY003",
            new Regex(@"\bALTER\s+TABLE\b[^;]*\bDROP\s+(?:COLUMN\b|\([^)]+\))", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "ALTER TABLE ... DROP COLUMN"
        ),
        (
            "SAFETY004",
            new Regex(@"\bDROP\s+(?:SCHEMA|DATABASE)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "DROP SCHEMA/DATABASE"
        )
    ];

    public static SafetyCheckResult Check(IEnumerable<MigrationScript> scripts)
    {
        var violations = new List<SafetyViolation>();
        var approved = new List<string>();

        foreach (var script in scripts)
        {
            var approvalMatch = AllowDestructiveRegex().Match(script.Content);
            if (approvalMatch.Success)
            {
                approved.Add($"{script.ScriptName} (approved: {approvalMatch.Groups["ticket"].Value})");
                continue;
            }

            var sanitized = StripCommentsAndStringLiterals(script.Content);
            foreach (var (ruleId, pattern, description) in Rules)
            {
                if (pattern.IsMatch(sanitized))
                {
                    violations.Add(new SafetyViolation(
                        script.ScriptName,
                        ruleId,
                        $"[{ruleId}] '{script.ScriptName}' contains destructive statement ({description}) without '-- @allow-destructive: <ticket>' annotation."));
                }
            }
        }

        return new SafetyCheckResult(violations, approved);
    }

    /// <summary>
    /// Replaces SQL comments (-- and /* */) and single-quoted string literals ('...') with spaces
    /// so destructive keywords inside comments or data literals do not trigger false positives.
    /// </summary>
    internal static string StripCommentsAndStringLiterals(string sql)
    {
        var sb = new StringBuilder(sql.Length);
        var i = 0;

        while (i < sql.Length)
        {
            // Single-line comment --
            if (i + 1 < sql.Length && sql[i] == '-' && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] != '\n')
                {
                    i++;
                }
                sb.Append(' ');
                continue;
            }

            // Block comment /* ... */
            if (i + 1 < sql.Length && sql[i] == '/' && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/'))
                {
                    i++;
                }
                i = Math.Min(i + 2, sql.Length);
                sb.Append(' ');
                continue;
            }

            // Single-quoted string literal '...' (handling escaped '')
            if (sql[i] == '\'')
            {
                i++;
                while (i < sql.Length)
                {
                    if (sql[i] == '\'')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '\'')
                        {
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    i++;
                }
                sb.Append(" '' ");
                continue;
            }

            sb.Append(sql[i]);
            i++;
        }

        return sb.ToString();
    }
}
