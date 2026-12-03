using System.Text.RegularExpressions;
using AutoMigration.Core.Journal;

namespace AutoMigration.Core.Drift;

public static partial class SchemaNormalizer
{
    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    public static bool IsInternalTable(string tableName) =>
        string.Equals(tableName, ExtendedMigrationJournal.TableName, StringComparison.OrdinalIgnoreCase);

    public static string NormalizeIdentifier(string identifier) =>
        identifier.Trim().ToLowerInvariant();

    public static string NormalizeSqlDefinition(string? definition)
    {
        if (string.IsNullOrWhiteSpace(definition))
        {
            return string.Empty;
        }

        var collapsed = WhitespaceRegex().Replace(definition.Trim(), " ");
        collapsed = collapsed.TrimEnd(';', '/', ' ');
        return collapsed.ToLowerInvariant();
    }

    public static string? NormalizeDefaultValue(string? defaultValue)
    {
        if (string.IsNullOrWhiteSpace(defaultValue))
        {
            return null;
        }

        var normalized = WhitespaceRegex().Replace(defaultValue.Trim(), " ");
        while (normalized.StartsWith('(') && normalized.EndsWith(')') && normalized.Length > 2)
        {
            normalized = normalized[1..^1].Trim();
        }

        // Remove PostgreSQL type casts like 'PENDING'::character varying -> 'PENDING'
        var castIdx = normalized.IndexOf("::", StringComparison.Ordinal);
        if (castIdx > 0)
        {
            normalized = normalized[..castIdx].Trim();
        }

        return normalized.ToLowerInvariant();
    }
}
