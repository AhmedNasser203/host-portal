namespace HostPortal.Data;

/// <summary>Which database engine an app uses. The same code runs on both; only configuration changes.</summary>
public enum DatabaseProvider
{
    /// <summary>A file next to the app. For a laptop, tests and demos; one instance only.</summary>
    Sqlite,

    /// <summary>A PostgreSQL server. For production: several instances, backups, migrations.</summary>
    PostgreSql,
}

/// <summary>The <c>Database</c> section.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary><c>Sqlite</c> (default) or <c>PostgreSql</c>.</summary>
    public DatabaseProvider Provider { get; set; } = DatabaseProvider.Sqlite;

    /// <summary>
    /// Whether the app brings its schema up to date when it starts (migrations on PostgreSQL, create-if-missing on
    /// SQLite). Turn it off when a deployment step runs the migrations instead.
    /// </summary>
    public bool MigrateOnStart { get; set; } = true;
}
