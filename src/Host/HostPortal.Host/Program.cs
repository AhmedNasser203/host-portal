using HostPortal.Audit;
using HostPortal.Host;
using HostPortal.Host.AuditStore;
using HostPortal.Host.Auth;
using HostPortal.Host.Configuration;
using HostPortal.Host.Endpoints;
using HostPortal.Host.Gateway;
using HostPortal.Logging;
using HostPortal.Notifications;
using HostPortal.ServiceDefaults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

const string SystemName = "host-portal";

var builder = WebApplication.CreateBuilder(args);

builder.AddPortalServiceDefaults(SystemName);
builder.Services.AddOptions<PortalOptions>().Bind(builder.Configuration.GetSection(PortalOptions.SectionName));

// Central audit store, plus the portal's own outbox in the same database.
builder.Services.AddDbContext<PortalDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("portal") ?? "Data Source=host-portal.db"));
builder.Services.AddHostedService<PortalDatabaseInitializer>();
builder.AddPortalAudit<PortalDbContext>(SystemName);
builder.Services.AddScoped<CentralAuditStore>();
builder.Services.Replace(ServiceDescriptor.Scoped<IAuditSink, LocalAuditSink>());

builder.AddPortalNotifications(SystemName);
builder.AddPortalNotificationHub();

builder.AddPortalAuthentication();
builder.AddPortalGateway();

var app = builder.Build();

app.UsePortalDefaults();
app.Use(async (context, next) =>
{
    // The shell frames systems from the same origin only.
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "SAMEORIGIN";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UsePortalUserLogContext();

app.MapPortalEndpoints();
app.MapInternalEndpoints();
app.MapPortalNotificationHub();
app.MapReverseProxy(proxy => proxy.UsePortalCsrfCheck());
app.MapPortalHealthEndpoints();

app.Run();

namespace HostPortal.Host
{
    /// <summary>Lets tests start this app with WebApplicationFactory.</summary>
    public sealed class HostEntryPoint;

    internal sealed class PortalDatabaseInitializer(IServiceScopeFactory scopeFactory) : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            using var scope = scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<PortalDbContext>().Database.EnsureCreatedAsync(cancellationToken);
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
