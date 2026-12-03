using Npgsql;

namespace AutoMigration.Core.Drift;

public sealed class PostgresSchemaInspector : ISchemaInspector
{
    public string? GetCurrentVersion(string connectionString)
    {
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();

        using (var existsCmd = new NpgsqlCommand("SELECT to_regclass('public.schema_migration_history') IS NOT NULL;", conn))
        {
            if (existsCmd.ExecuteScalar() is not true)
            {
                return null;
            }
        }

        using var cmd = new NpgsqlCommand(@"
            SELECT version
            FROM public.schema_migration_history
            WHERE script_type = 'Versioned' AND version IS NOT NULL
            ORDER BY id DESC
            LIMIT 1;", conn);

        return cmd.ExecuteScalar() as string;
    }

    public CanonicalSchemaSnapshot Inspect(string connectionString)
    {
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();

        // 1. Tables & Columns (using pg_catalog for exact types + attnum mapping)
        var tableColumns = new Dictionary<string, Dictionary<string, ColumnSchema>>(StringComparer.OrdinalIgnoreCase);
        var attnumMaps = new Dictionary<string, Dictionary<short, string>>(StringComparer.OrdinalIgnoreCase);

        using (var tblCmd = new NpgsqlCommand(@"
            SELECT c.relname
            FROM pg_catalog.pg_class c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind = 'r'
            ORDER BY c.relname;", conn))
        using (var reader = tblCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var rawName = reader.GetString(0);
                if (SchemaNormalizer.IsInternalTable(rawName))
                {
                    continue;
                }

                var normName = SchemaNormalizer.NormalizeIdentifier(rawName);
                tableColumns[normName] = new Dictionary<string, ColumnSchema>(StringComparer.OrdinalIgnoreCase);
                attnumMaps[normName] = new Dictionary<short, string>();
            }
        }

        using (var colCmd = new NpgsqlCommand(@"
            SELECT
                c.relname AS table_name,
                a.attnum,
                a.attname AS column_name,
                pg_catalog.format_type(a.atttypid, a.atttypmod) AS data_type,
                NOT a.attnotnull AS is_nullable,
                pg_catalog.pg_get_expr(d.adbin, d.adrelid) AS default_value
            FROM pg_catalog.pg_attribute a
            JOIN pg_catalog.pg_class c ON c.oid = a.attrelid
            JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE n.nspname = 'public'
              AND c.relkind = 'r'
              AND a.attnum > 0
              AND NOT a.attisdropped
            ORDER BY c.relname, a.attnum;", conn))
        using (var reader = colCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var tableName = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                if (!tableColumns.TryGetValue(tableName, out var cols))
                {
                    continue;
                }

                var attnum = reader.GetInt16(1);
                var colName = SchemaNormalizer.NormalizeIdentifier(reader.GetString(2));
                var dataType = SchemaNormalizer.NormalizeIdentifier(reader.GetString(3));
                var isNullable = reader.GetBoolean(4);
                var defaultVal = reader.IsDBNull(5) ? null : SchemaNormalizer.NormalizeDefaultValue(reader.GetString(5));

                attnumMaps[tableName][attnum] = colName;
                cols[colName] = new ColumnSchema(colName, dataType, isNullable, defaultVal);
            }
        }

        // 2. Constraints (PK, Unique, FK)
        var tableConstraints = tableColumns.Keys.ToDictionary(k => k, _ => new List<ConstraintSchema>(), StringComparer.OrdinalIgnoreCase);
        using (var conCmd = new NpgsqlCommand(@"
            SELECT
                rel.relname AS table_name,
                con.contype::text AS contype,
                con.conkey::smallint[] AS conkey,
                frel.relname AS ref_table,
                con.confkey::smallint[] AS confkey
            FROM pg_catalog.pg_constraint con
            JOIN pg_catalog.pg_class rel ON rel.oid = con.conrelid
            JOIN pg_catalog.pg_namespace n ON n.oid = rel.relnamespace
            LEFT JOIN pg_catalog.pg_class frel ON frel.oid = con.confrelid
            WHERE n.nspname = 'public'
              AND con.contype IN ('p', 'u', 'f');", conn))
        using (var reader = conCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var tableName = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                if (!tableConstraints.TryGetValue(tableName, out var list))
                {
                    continue;
                }

                var contype = reader.GetString(1) switch
                {
                    "p" => "PRIMARY KEY",
                    "u" => "UNIQUE",
                    "f" => "FOREIGN KEY",
                    _ => reader.GetString(1).ToUpperInvariant()
                };

                var conkey = (short[])reader.GetValue(2);
                var cols = conkey.Select(k => attnumMaps[tableName].GetValueOrDefault(k, $"#{k}")).ToList();

                string? refTable = reader.IsDBNull(3) ? null : SchemaNormalizer.NormalizeIdentifier(reader.GetString(3));
                var refCols = new List<string>();
                if (refTable is not null && !reader.IsDBNull(4) && attnumMaps.TryGetValue(refTable, out var refMap))
                {
                    var confkey = (short[])reader.GetValue(4);
                    refCols.AddRange(confkey.Select(k => refMap.GetValueOrDefault(k, $"#{k}")));
                }

                list.Add(new ConstraintSchema(contype, cols, refTable, refCols));
            }
        }

        // 3. Non-constraint Indexes
        var tableIndexes = tableColumns.Keys.ToDictionary(k => k, _ => new List<IndexSchema>(), StringComparer.OrdinalIgnoreCase);
        using (var idxCmd = new NpgsqlCommand(@"
            SELECT
                tbl.relname AS table_name,
                idx.indisunique,
                idx.indkey::smallint[] AS indkey
            FROM pg_catalog.pg_index idx
            JOIN pg_catalog.pg_class tbl ON tbl.oid = idx.indrelid
            JOIN pg_catalog.pg_namespace n ON n.oid = tbl.relnamespace
            WHERE n.nspname = 'public'
              AND NOT idx.indisprimary
              AND NOT EXISTS (
                  SELECT 1 FROM pg_catalog.pg_constraint con WHERE con.conindid = idx.indexrelid
              );", conn))
        using (var reader = idxCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var tableName = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                if (!tableIndexes.TryGetValue(tableName, out var list))
                {
                    continue;
                }

                var isUnique = reader.GetBoolean(1);
                var indkey = (short[])reader.GetValue(2);
                var cols = indkey.Select(k => attnumMaps[tableName].GetValueOrDefault(k, $"#{k}")).ToList();

                list.Add(new IndexSchema(isUnique, cols));
            }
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
        using (var viewCmd = new NpgsqlCommand(@"
            SELECT viewname, definition
            FROM pg_catalog.pg_views
            WHERE schemaname = 'public'
            ORDER BY viewname;", conn))
        using (var reader = viewCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                var def = SchemaNormalizer.NormalizeSqlDefinition(reader.IsDBNull(1) ? null : reader.GetString(1));
                views[name] = new ViewSchema(name, def);
            }
        }

        // 5. Routines (Functions / Procedures)
        var routines = new Dictionary<string, RoutineSchema>(StringComparer.OrdinalIgnoreCase);
        using (var procCmd = new NpgsqlCommand(@"
            SELECT
                p.proname,
                CASE p.prokind WHEN 'p' THEN 'PROCEDURE' ELSE 'FUNCTION' END AS routine_type,
                pg_catalog.pg_get_functiondef(p.oid) AS definition
            FROM pg_catalog.pg_proc p
            JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'public'
              AND p.prokind IN ('f', 'p')
            ORDER BY p.proname;", conn))
        using (var reader = procCmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = SchemaNormalizer.NormalizeIdentifier(reader.GetString(0));
                var type = reader.GetString(1);
                var def = SchemaNormalizer.NormalizeSqlDefinition(reader.IsDBNull(2) ? null : reader.GetString(2));
                var routine = new RoutineSchema(name, type, def);
                routines[routine.Key] = routine;
            }
        }

        return new CanonicalSchemaSnapshot(tables, views, routines);
    }
}
