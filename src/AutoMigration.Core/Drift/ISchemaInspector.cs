namespace AutoMigration.Core.Drift;

public interface ISchemaInspector
{
    string? GetCurrentVersion(string connectionString);
    CanonicalSchemaSnapshot Inspect(string connectionString);
}
