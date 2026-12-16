using HostPortal.Audit.Outbox;
using HostPortal.Security;
using HostPortal.Security.ServiceTokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace HostPortal.Audit;

public static class AuditExtensions
{
    /// <summary>
    /// Audit through the outbox in the system's own <typeparamref name="TContext"/>. The context must call
    /// <see cref="AuditOutboxModel.AddPortalAuditOutbox"/> in <c>OnModelCreating</c>.
    /// Events are delivered to the central store at <c>Audit:CentralStoreUrl</c> with a service token.
    /// </summary>
    public static IHostApplicationBuilder AddPortalAudit<TContext>(this IHostApplicationBuilder builder, string systemName)
        where TContext : DbContext
    {
        var section = builder.Configuration.GetSection(AuditOptions.SectionName);
        builder.Services.AddOptions<AuditOptions>()
            .Bind(section)
            .PostConfigure(o => o.SourceSystem = string.IsNullOrEmpty(o.SourceSystem) ? systemName : o.SourceSystem);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddPortalUserContext();
        builder.Services.TryAddScoped<IAuditOutbox, EfAuditOutbox<TContext>>();
        builder.Services.TryAddScoped<IAuditLogger, AuditLogger>();
        builder.Services.AddHostedService<AuditOutboxDispatcher<TContext>>();

        // The central store is remote by default. The host portal replaces this with a sink that writes locally.
        builder.Services.AddPortalServiceTokens(builder.Configuration);
        builder.Services.AddHttpClient<IAuditSink, HttpAuditSink>(HttpAuditSink.HttpClientName, (sp, client) =>
            {
                var url = section[nameof(AuditOptions.CentralStoreUrl)];
                if (!string.IsNullOrEmpty(url))
                    client.BaseAddress = new Uri(url);
            })
            .AddHttpMessageHandler<ServiceTokenHandler>();

        return builder;
    }

    /// <summary>Audit for a system without its own database: the outbox gets a small SQLite file of its own.</summary>
    public static IHostApplicationBuilder AddPortalAudit(this IHostApplicationBuilder builder, string systemName)
    {
        var connectionString = builder.Configuration.GetConnectionString("audit-outbox")
            ?? $"Data Source={Path.Combine(AppContext.BaseDirectory, $"{systemName}-audit-outbox.db")}";
        builder.Services.AddDbContext<AuditOutboxDbContext>(options => options.UseSqlite(connectionString));
        // Registered before the dispatcher so the table exists when it first runs.
        builder.Services.AddHostedService<AuditOutboxInitializer>();
        return builder.AddPortalAudit<AuditOutboxDbContext>(systemName);
    }
}

/// <summary>Creates the stand-alone outbox database on start-up.</summary>
internal sealed class AuditOutboxInitializer(IServiceScopeFactory scopeFactory) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AuditOutboxDbContext>().Database.EnsureCreatedAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
