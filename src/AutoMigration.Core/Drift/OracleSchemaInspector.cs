using System.Text;
using Oracle.ManagedDataAccess.Client;

namespace AutoMigration.Core.Drift;

public sealed class OracleSchemaInspector : ISchemaInspector
{
    public string? GetCurrentVersion(string connectionString)
    {
        using var conn = new OracleConnection(connectionString);
        conn.Open();

        using (var existsCmd = new OracleCommand("SELECT COUNT(*) FROM USER_TABLES WHERE TABLE_NAME = 'SCHEMA_MIGRATION_HISTORY'", conn))
        {
            if (Convert.ToInt32(existsCmd.ExecuteScalar()) == 0)
            {
                return null;
            }
        }

        using var cmd = new OracleCommand(@"
            SELECT VERSION
            FROM SCHEMA_MIGRATION_HISTORY
            WHERE SCRIPT_TYPE = 'Versioned' AND VERSION IS NOT NULL
            ORDER BY ID DESC
            FETCH FIRST 1 ROWS ONLY", conn);

        return cmd.ExecuteScalar() as string;
    }

    public CanonicalSchemaSnapshot Inspect(string connectionString)
    {
        using var conn = new OracleConnection(connectionString);
        conn.Open();

        // 1. Tables & Columns
        var tableColumns = new Dictionary<string, Dictionary<string, ColumnSchema>>(StringComparer.OrdinalIgnoreCase);
        using (var tblCmd = new OracleCommand(@"
            SELECT TABLE_NAME
            FROM USER_TABLES
            WHERE NESTED = 'NO'
              AND TABLE_NAME <> 'SCHEMA_MIGRATION_HISTORY'
            ORDER BY TABLE_NAME", conn))
        using (var reader = tblCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                if (!SchemaNormalizer.IsInternalTable(name))
                {
                    tableColumns[name] = new Dictionary<string, ColumnSchema>(StringComparer.OrdinalIgnoreCase);
                }
            }
        }

        using (var colCmd = new OracleCommand(@"
            SELECT
                TABLE_NAME,
                COLUMN_NAME,
                DATA_TYPE,
                DATA_LENGTH,
                DATA_PRECISION,
                DATA_SCALE,
                NULLABLE,
                DATA_DEFAULT
            FROM USER_TAB_COLUMNS
            ORDER BY TABLE_NAME, COLUMN_ID", conn) { InitialLONGFetchSize = -1 })
        using (var reader = colCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var tableName = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                if (!tableColumns.TryGetValue(tableName, out var cols))
                {
                    continue;
                }

                var colName = SchemaNormalizer.NormalizeIdentifier(reader.GetString(1));
                var baseType = reader.GetString(2);
                var dataLength = reader.IsDBNull(3) ? (int?)null : Convert.ToInt32(reader.GetValue(3));
                var precision = reader.IsDBNull(4) ? (int?)null : Convert.ToInt32(reader.GetValue(4));
                var scale = reader.IsDBNull(5) ? (int?)null : Convert.ToInt32(reader.GetValue(5));
                var dataType = FormatOracleType(baseType, dataLength, precision, scale);
                var isNullable = string.Equals(reader.GetString(6), "Y", StringComparison.OrdinalIgnoreCase);
                var defaultVal = reader.IsDBNull(7) ? null : SchemaNormalizer.NormalizeDefaultValue(reader.GetString(7));

                cols[colName] = new ColumnSchema(colName, dataType, isNullable, defaultVal);
            }
        }

        // 2. Constraints (P, U, R)
        var rawConstraints = new Dictionary<string, (string Table, string Type, string? RefConstraintName)>(StringComparer.OrdinalIgnoreCase);
        var constraintCols = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        using (var conCmd = new OracleCommand(@"
            SELECT CONSTRAINT_NAME, TABLE_NAME, CONSTRAINT_TYPE, R_CONSTRAINT_NAME
            FROM USER_CONSTRAINTS
            WHERE CONSTRAINT_TYPE IN ('P', 'U', 'R')
              AND TABLE_NAME <> 'SCHEMA_MIGRATION_HISTORY'", conn))
        using (var reader = conCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var conName = reader.GetString(0);
                var tblName = SchemaNormalizer.NormalizeIdentifier(reader.GetString(1));
                var conType = reader.GetString(2);
                var rConName = reader.IsDBNull(3) ? null : reader.GetString(3);

                if (tableColumns.ContainsKey(tblName))
                {
                    rawConstraints[conName] = (tblName, conType, rConName);
                    constraintCols[conName] = [];
                }
            }
        }

        using (var conColCmd = new OracleCommand(@"
            SELECT CONSTRAINT_NAME, COLUMN_NAME
            FROM USER_CONS_COLUMNS
            ORDER BY CONSTRAINT_NAME, POSITION", conn))
        using (var reader = conColCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var conName = reader.GetString(0);
                if (constraintCols.TryGetValue(conName, out var list))
                {
                    list.Add(SchemaNormalizer.NormalizeIdentifier(reader.GetString(1)));
                }
            }
        }

        var tableConstraints = tableColumns.Keys.ToDictionary(k => k, _ => new List<ConstraintSchema>(), StringComparer.OrdinalIgnoreCase);
        foreach (var (conName, meta) in rawConstraints)
        {
            var mappedType = meta.Type switch
            {
                "P" => "PRIMARY KEY",
                "U" => "UNIQUE",
                "R" => "FOREIGN KEY",
                _ => meta.Type
            };

            string? refTable = null;
            List<string> refCols = [];
            if (meta.RefConstraintName is not null && rawConstraints.TryGetValue(meta.RefConstraintName, out var refMeta))
            {
                refTable = refMeta.Table;
                refCols = constraintCols.GetValueOrDefault(meta.RefConstraintName, []);
            }

            tableConstraints[meta.Table].Add(new ConstraintSchema(
                mappedType,
                constraintCols[conName],
                refTable,
                refCols));
        }

        // 3. Non-constraint Indexes
        var tableIndexes = tableColumns.Keys.ToDictionary(k => k, _ => new List<IndexSchema>(), StringComparer.OrdinalIgnoreCase);
        var rawIndexes = new Dictionary<string, (string Table, bool IsUnique)>(StringComparer.OrdinalIgnoreCase);
        var indexCols = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        using (var idxCmd = new OracleCommand(@"
            SELECT INDEX_NAME, TABLE_NAME, UNIQUENESS
            FROM USER_INDEXES
            WHERE INDEX_TYPE <> 'LOB'
              AND TABLE_NAME <> 'SCHEMA_MIGRATION_HISTORY'
              AND INDEX_NAME NOT IN (
                  SELECT INDEX_NAME FROM USER_CONSTRAINTS WHERE INDEX_NAME IS NOT NULL
              )", conn))
        using (var reader = idxCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var idxName = reader.GetString(0);
                var tblName = SchemaNormalizer.NormalizeIdentifier(reader.GetString(1));
                var isUnique = string.Equals(reader.GetString(2), "UNIQUE", StringComparison.OrdinalIgnoreCase);

                if (tableColumns.ContainsKey(tblName))
                {
                    rawIndexes[idxName] = (tblName, isUnique);
                    indexCols[idxName] = [];
                }
            }
        }

        using (var idxColCmd = new OracleCommand(@"
            SELECT INDEX_NAME, COLUMN_NAME
            FROM USER_IND_COLUMNS
            ORDER BY INDEX_NAME, COLUMN_POSITION", conn))
        using (var reader = idxColCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var idxName = reader.GetString(0);
                if (indexCols.TryGetValue(idxName, out var list))
                {
                    list.Add(SchemaNormalizer.NormalizeIdentifier(reader.GetString(1)));
                }
            }
        }

        foreach (var (idxName, meta) in rawIndexes)
        {
            tableIndexes[meta.Table].Add(new IndexSchema(meta.IsUnique, indexCols[idxName]));
        }

        var tables = tableColumns.ToDictionary(
            kvp => kvp.Key,
            kvp => new TableSchema(
                kvp.Key,
                kvp.Value,
                tableConstraints[kvp.Key].OrderBy(c => c.SemanticKey, StringComparer.Ordinal).ToList(),
                tableIndexes[kvp.Key].OrderBy(i => i.SemanticKey, StringComparer.Ordinal).ToList()),
            StringComparer.OrdinalIgnoreCase);

        // 4. Views
        var views = new Dictionary<string, ViewSchema>(StringComparer.OrdinalIgnoreCase);
        using (var viewCmd = new OracleCommand("SELECT VIEW_NAME, TEXT FROM USER_VIEWS ORDER BY VIEW_NAME", conn) { InitialLONGFetchSize = -1 })
        using (var reader = viewCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                var def = SchemaNormalizer.NormalizeSqlDefinition(reader.IsDBNull(1) ? null : reader.GetString(1));
                views[name] = new ViewSchema(name, def);
            }
        }

        // 5. Routines (Functions, Procedures, Packages, Triggers, Types)
        var routines = new Dictionary<string, RoutineSchema>(StringComparer.OrdinalIgnoreCase);
        var sourceBuffers = new Dictionary<(string Name, string Type), StringBuilder>();
        using (var srcCmd = new OracleCommand(@"
            SELECT NAME, TYPE, TEXT
            FROM USER_SOURCE
            WHERE TYPE IN ('FUNCTION', 'PROCEDURE', 'PACKAGE', 'PACKAGE BODY', 'TRIGGER', 'TYPE', 'TYPE BODY')
            ORDER BY NAME, TYPE, LINE", conn))
        using (var reader = srcCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                var type = reader.GetString(1).ToUpperInvariant();
                var lineText = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);

                var key = (name, type);
                if (!sourceBuffers.TryGetValue(key, out var sb))
                {
                    sb = new StringBuilder();
                    sourceBuffers[key] = sb;
                }
                sb.Append(lineText);
            }
        }

        foreach (var ((name, type), sb) in sourceBuffers)
        {
            var routine = new RoutineSchema(name, type, SchemaNormalizer.NormalizeSqlDefinition(sb.ToString()));
            routines[routine.Key] = routine;
        }

        return new CanonicalSchemaSnapshot(tables, views, routines);
    }

    private static string FormatOracleType(string baseType, int? length, int? precision, int? scale)
    {
        var lower = baseType.Trim().ToLowerInvariant();
        if (lower is "varchar2" or "nvarchar2" or "char" or "nchar" or "raw")
        {
            return length.HasValue ? $"{lower}({length.Value})" : lower;
        }

        if (lower == "number")
        {
            if (precision.HasValue && scale.HasValue)
            {
                return $"{lower}({precision.Value},{scale.Value})";
            }
            if (precision.HasValue)
            {
                return $"{lower}({precision.Value})";
            }
        }

        return lower;
    }
}
