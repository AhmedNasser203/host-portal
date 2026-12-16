using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HostPortal.Data;

public static class DatabaseExtensions
{
    /// <summary>
    /// Registers <typeparamref name="TContext"/> on the engine named by <c>Database:Provider</c>, with the connection string
    /// <c>ConnectionStrings:{connectionName}</c>. On SQLite, a missing connection string means the file
    /// <paramref name="sqliteFile"/> in the working directory. The schema is brought up to date on start-up, before
    /// any hosted service registered after this call runs.
    /// </summary>
    public static IHostApplicationBuilder AddPortalDbContext<TContext>(this IHostApplicationBuilder builder,
        string connectionName, string sqliteFile, Action<DbContextOptionsBuilder>? configure = null)
        where TContext : DbContext
    {
        var options = builder.Configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new();
        var connectionString = builder.Configuration.GetConnectionString(connectionName);

        builder.Services.AddDbContext<TContext>(db =>
        {
            UseProvider(db, options.Provider, connectionString, sqliteFile, connectionName);
            configure?.Invoke(db);
        });

        if (options.MigrateOnStart)
            builder.Services.AddHostedService<DatabaseInitializer<TContext>>();
        builder.Services.AddSingleton(new PortalDatabaseInfo(options.Provider));
        return builder;
    }

    /// <summary>Points <paramref name="db"/> at the chosen engine. Public so design-time factories and tests use the same rules.</summary>
    public static DbContextOptionsBuilder UseProvider(DbContextOptionsBuilder db, DatabaseProvider provider,
        string? connectionString, string sqliteFile, string connectionName)
    {
        switch (provider)
        {
            case DatabaseProvider.PostgreSql:
                if (string.IsNullOrWhiteSpace(connectionString))
                    throw new InvalidOperationException(
                        $"Database:Provider is PostgreSql, so ConnectionStrings:{connectionName} must be set.");
                db.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure());
                break;
            default:
                db.UseSqlite(string.IsNullOrWhiteSpace(connectionString) ? $"Data Source={sqliteFile}" : connectionString);
                break;
        }
        return db;
    }
}

/// <summary>Which engine the app's databases use; read by start-up checks.</summary>
public sealed record PortalDatabaseInfo(DatabaseProvider Provider);

/// <summary>
/// Brings the schema up to date before the app takes requests. PostgreSQL databases run their migrations, so an
/// upgrade keeps the data; a context without migrations (the demo systems) has its tables created if missing.
/// SQLite files are created if missing, and gain the tables a newer version added.
/// </summary>
internal sealed class DatabaseInitializer<TContext>(IServiceScopeFactory scopeFactory, ILogger<DatabaseInitializer<TContext>> logger)
    : IHostedService where TContext : DbContext
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<TContext>().Database;

        if (database.IsNpgsql() && database.GetMigrations().Any())
        {
            // EF logs each migration it applies; on an up-to-date database this is a no-op.
            logger.LogInformation("Bringing {Context} up to date", typeof(TContext).Name);
            await database.MigrateAsync(cancellationToken);
        }
        else if (!await database.EnsureCreatedAsync(cancellationToken) && database.IsSqlite())
        {
            // A SQLite file from an older version: add the tables and indexes that are new since, keeping the data.
            // A changed column still needs the file deleted; SQLite is for laptops and tests only.
            await AddMissingSqliteTablesAsync(database, cancellationToken);
        }
    }

    private static async Task AddMissingSqliteTablesAsync(Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade database,
        CancellationToken cancellationToken)
    {
        var script = database.GenerateCreateScript()
            .Replace("CREATE TABLE \"", "CREATE TABLE IF NOT EXISTS \"", StringComparison.Ordinal)
            .Replace("CREATE UNIQUE INDEX \"", "CREATE UNIQUE INDEX IF NOT EXISTS \"", StringComparison.Ordinal)
            .Replace("CREATE INDEX \"", "CREATE INDEX IF NOT EXISTS \"", StringComparison.Ordinal);
        var connection = database.GetDbConnection();
        await database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = script;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            await database.CloseConnectionAsync();
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
