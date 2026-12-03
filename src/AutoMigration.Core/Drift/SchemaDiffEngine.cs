using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoMigration.Core.Drift;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DriftChangeType
{
    MissingInTarget,
    ExtraInTarget,
    Modified
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SchemaObjectType
{
    Table,
    Column,
    Constraint,
    Index,
    View,
    Routine
}

public sealed record SchemaDriftItem(
    DriftChangeType ChangeType,
    SchemaObjectType ObjectType,
    string ObjectName,
    string Details);

public sealed record SchemaDriftReport(
    string Provider,
    string? TargetCurrentVersion,
    DateTime CheckedAtUtc,
    IReadOnlyList<SchemaDriftItem> Items)
{
    public bool HasDrift => Items.Count > 0;

    public string FormatConsole()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Provider: {Provider} | Target Version: {TargetCurrentVersion ?? "(none)"} | Drift Items: {Items.Count}");
        if (!HasDrift)
        {
            sb.AppendLine("[DRIFT CHECK OK] No schema drift detected.");
            return sb.ToString();
        }

        sb.AppendLine("[DRIFT DETECTED] Target database schema diverges from Git migration state:");
        foreach (var item in Items)
        {
            sb.AppendLine($"  - [{item.ChangeType}] {item.ObjectType} '{item.ObjectName}': {item.Details}");
        }
        return sb.ToString();
    }

    public string FormatMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Schema Drift Report");
        sb.AppendLine();
        sb.AppendLine($"- **Provider**: `{Provider}`");
        sb.AppendLine($"- **Target Current Version**: `{TargetCurrentVersion ?? "(none)"}`");
        sb.AppendLine($"- **Checked At (UTC)**: `{CheckedAtUtc:u}`");
        sb.AppendLine($"- **Status**: {(HasDrift ? $"**DRIFT DETECTED ({Items.Count} item(s))**" : "**NO DRIFT**")}");
        sb.AppendLine();

        if (HasDrift)
        {
            sb.AppendLine("| Change Type | Object Type | Object Name | Details |");
            sb.AppendLine("| :--- | :--- | :--- | :--- |");
            foreach (var item in Items)
            {
                sb.AppendLine($"| `{item.ChangeType}` | `{item.ObjectType}` | `{item.ObjectName}` | {item.Details.Replace("|", "\\|")} |");
            }
        }

        return sb.ToString();
    }

    public string FormatJson() =>
        JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
}

public static class SchemaDiffEngine
{
    public static SchemaDriftReport Compare(
        string provider,
        string? targetCurrentVersion,
        CanonicalSchemaSnapshot expected,
        CanonicalSchemaSnapshot actual)
    {
        var items = new List<SchemaDriftItem>();

        CompareTables(expected, actual, items);
        CompareViews(expected, actual, items);
        CompareRoutines(expected, actual, items);

        return new SchemaDriftReport(provider, targetCurrentVersion, DateTime.UtcNow, items);
    }

    private static void CompareTables(
        CanonicalSchemaSnapshot expected,
        CanonicalSchemaSnapshot actual,
        List<SchemaDriftItem> items)
    {
        foreach (var (tableName, expTable) in expected.Tables.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!actual.Tables.TryGetValue(tableName, out var actTable))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.MissingInTarget,
                    SchemaObjectType.Table,
                    tableName,
                    "Table exists in Git migrations but is missing in target database."));
                continue;
            }

            CompareColumns(tableName, expTable, actTable, items);
            CompareSemanticSet(
                tableName,
                SchemaObjectType.Constraint,
                expTable.Constraints.Select(c => c.SemanticKey),
                actTable.Constraints.Select(c => c.SemanticKey),
                items);
            CompareSemanticSet(
                tableName,
                SchemaObjectType.Index,
                expTable.Indexes.Select(i => i.SemanticKey),
                actTable.Indexes.Select(i => i.SemanticKey),
                items);
        }

        foreach (var tableName in actual.Tables.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!expected.Tables.ContainsKey(tableName))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.ExtraInTarget,
                    SchemaObjectType.Table,
                    tableName,
                    "Extra table exists in target database outside Git migrations."));
            }
        }
    }

    private static void CompareColumns(
        string tableName,
        TableSchema expected,
        TableSchema actual,
        List<SchemaDriftItem> items)
    {
        foreach (var (colName, expCol) in expected.Columns.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var fullColName = $"{tableName}.{colName}";
            if (!actual.Columns.TryGetValue(colName, out var actCol))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.MissingInTarget,
                    SchemaObjectType.Column,
                    fullColName,
                    $"Expected column ({expCol.DataType}, nullable={expCol.IsNullable})."));
                continue;
            }

            var diffs = new List<string>();
            if (!string.Equals(expCol.DataType, actCol.DataType, StringComparison.OrdinalIgnoreCase))
            {
                diffs.Add($"type expected '{expCol.DataType}' but found '{actCol.DataType}'");
            }
            if (expCol.IsNullable != actCol.IsNullable)
            {
                diffs.Add($"nullable expected '{expCol.IsNullable}' but found '{actCol.IsNullable}'");
            }
            if (!string.Equals(expCol.DefaultValue, actCol.DefaultValue, StringComparison.OrdinalIgnoreCase))
            {
                diffs.Add($"default expected '{expCol.DefaultValue ?? "NULL"}' but found '{actCol.DefaultValue ?? "NULL"}'");
            }

            if (diffs.Count > 0)
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.Modified,
                    SchemaObjectType.Column,
                    fullColName,
                    string.Join("; ", diffs)));
            }
        }

        foreach (var colName in actual.Columns.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!expected.Columns.ContainsKey(colName))
            {
                var actCol = actual.Columns[colName];
                items.Add(new SchemaDriftItem(
                    DriftChangeType.ExtraInTarget,
                    SchemaObjectType.Column,
                    $"{tableName}.{colName}",
                    $"Extra column ({actCol.DataType}, nullable={actCol.IsNullable}) added manually in target."));
            }
        }
    }

    private static void CompareSemanticSet(
        string tableName,
        SchemaObjectType objectType,
        IEnumerable<string> expectedKeys,
        IEnumerable<string> actualKeys,
        List<SchemaDriftItem> items)
    {
        var expSet = new HashSet<string>(expectedKeys, StringComparer.OrdinalIgnoreCase);
        var actSet = new HashSet<string>(actualKeys, StringComparer.OrdinalIgnoreCase);

        foreach (var key in expSet.Where(k => !actSet.Contains(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            items.Add(new SchemaDriftItem(
                DriftChangeType.MissingInTarget,
                objectType,
                $"{tableName}.{key}",
                $"{objectType} exists in Git migrations but is missing in target."));
        }

        foreach (var key in actSet.Where(k => !expSet.Contains(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            items.Add(new SchemaDriftItem(
                DriftChangeType.ExtraInTarget,
                objectType,
                $"{tableName}.{key}",
                $"Extra {objectType} exists in target outside Git migrations."));
        }
    }

    private static void CompareViews(
        CanonicalSchemaSnapshot expected,
        CanonicalSchemaSnapshot actual,
        List<SchemaDriftItem> items)
    {
        foreach (var (name, expView) in expected.Views.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!actual.Views.TryGetValue(name, out var actView))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.MissingInTarget,
                    SchemaObjectType.View,
                    name,
                    "View exists in Git migrations but is missing in target."));
                continue;
            }

            if (!string.Equals(expView.NormalizedDefinition, actView.NormalizedDefinition, StringComparison.Ordinal))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.Modified,
                    SchemaObjectType.View,
                    name,
                    "View definition in target differs from Git migrations."));
            }
        }

        foreach (var name in actual.Views.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!expected.Views.ContainsKey(name))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.ExtraInTarget,
                    SchemaObjectType.View,
                    name,
                    "Extra view exists in target outside Git migrations."));
            }
        }
    }

    private static void CompareRoutines(
        CanonicalSchemaSnapshot expected,
        CanonicalSchemaSnapshot actual,
        List<SchemaDriftItem> items)
    {
        foreach (var (key, expRoutine) in expected.Routines.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!actual.Routines.TryGetValue(key, out var actRoutine))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.MissingInTarget,
                    SchemaObjectType.Routine,
                    key,
                    "Routine exists in Git migrations but is missing in target."));
                continue;
            }

            if (!string.Equals(expRoutine.NormalizedDefinition, actRoutine.NormalizedDefinition, StringComparison.Ordinal))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.Modified,
                    SchemaObjectType.Routine,
                    key,
                    "Routine definition in target differs from Git migrations."));
            }
        }

        foreach (var key in actual.Routines.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!expected.Routines.ContainsKey(key))
            {
                items.Add(new SchemaDriftItem(
                    DriftChangeType.ExtraInTarget,
                    SchemaObjectType.Routine,
                    key,
                    "Extra routine exists in target outside Git migrations."));
            }
        }
    }
}
