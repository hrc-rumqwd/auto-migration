namespace AutoMigration.Core.Drift;

public sealed record CanonicalSchemaSnapshot(
    IReadOnlyDictionary<string, TableSchema> Tables,
    IReadOnlyDictionary<string, ViewSchema> Views,
    IReadOnlyDictionary<string, RoutineSchema> Routines);

public sealed record TableSchema(
    string Name,
    IReadOnlyDictionary<string, ColumnSchema> Columns,
    IReadOnlyList<ConstraintSchema> Constraints,
    IReadOnlyList<IndexSchema> Indexes);

public sealed record ColumnSchema(
    string Name,
    string DataType,
    bool IsNullable,
    string? DefaultValue);

public sealed record ConstraintSchema(
    string ConstraintType,
    IReadOnlyList<string> Columns,
    string? ReferencedTable,
    IReadOnlyList<string> ReferencedColumns)
{
    public string SemanticKey =>
        $"{ConstraintType}({string.Join(",", Columns)})" +
        (ReferencedTable is not null ? $"->{ReferencedTable}({string.Join(",", ReferencedColumns)})" : string.Empty);
}

public sealed record IndexSchema(
    bool IsUnique,
    IReadOnlyList<string> Columns)
{
    public string SemanticKey => $"{(IsUnique ? "UNIQUE" : "INDEX")}({string.Join(",", Columns)})";
}

public sealed record ViewSchema(
    string Name,
    string NormalizedDefinition);

public sealed record RoutineSchema(
    string Name,
    string RoutineType,
    string NormalizedDefinition)
{
    public string Key => $"{RoutineType}:{Name}";
}
