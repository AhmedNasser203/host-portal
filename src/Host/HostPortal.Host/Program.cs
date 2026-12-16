using HostPortal.Audit;
using HostPortal.Data;
using HostPortal.Host;
using HostPortal.Host.AuditStore;
using HostPortal.Host.Auth;
using HostPortal.Host.Configuration;
using HostPortal.Host.Endpoints;
using HostPortal.Host.Gateway;
using HostPortal.Logging;
using HostPortal.Notifications;
using HostPortal.ServiceDefaults;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

const string SystemName = "host-portal";

var builder = WebApplication.CreateBuilder(args);

builder.AddPortalServiceDefaults(SystemName);
builder.Services.AddOptions<PortalOptions>().Bind(builder.Configuration.GetSection(PortalOptions.SectionName)).ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<PortalOptions>, PortalOptionsValidator>();

// Central audit store, plus the portal's own outbox in the same database.
// SQLite on a laptop, PostgreSQL in production (Database:Provider); migrated on start-up.
builder.AddPortalDbContext<PortalDbContext>("portal", "host-portal.db");
builder.AddPortalDataProtection<PortalDbContext>("host-portal");
builder.AddPortalAudit<PortalDbContext>(SystemName);
builder.Services.AddScoped<CentralAuditStore>();
builder.Services.Replace(ServiceDescriptor.Scoped<IAuditSink, LocalAuditSink>());

builder.AddPortalNotifications(SystemName);
builder.AddPortalNotificationHub();

builder.AddPortalAuthentication();
builder.AddPortalGateway();
builder.AddPortalAdmin();

var app = builder.Build();
var contentSecurityPolicy = ShellHosting.ContentSecurityPolicy(app.Configuration["Identity:Authority"]);

app.UsePortalForwardedHeaders();
app.UsePortalDefaults();
app.UsePortalHsts();
app.Use(async (context, next) =>
{
    // The shell frames systems from the same origin only.
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "SAMEORIGIN";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    // The portal's own pages get a strict policy; the systems behind the gateway send their own.
    if (!context.Request.Path.StartsWithSegments("/systems"))
        context.Response.Headers.ContentSecurityPolicy = contentSecurityPolicy;
    await next();
});
app.UsePortalShell();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UsePortalUserLogContext();

app.MapPortalEndpoints();
app.MapInternalEndpoints();
app.MapAdminEndpoints();
app.MapPortalNotificationHub();
app.MapReverseProxy(proxy => proxy.UsePortalCsrfCheck());
app.MapPortalHealthEndpoints();

app.Run();

namespace HostPortal.Host
{
    /// <summary>Lets tests start this app with WebApplicationFactory.</summary>
    public sealed class HostEntryPoint;
}
