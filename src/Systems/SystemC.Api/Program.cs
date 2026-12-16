using HostPortal.Audit;
using HostPortal.Common.Security;
using HostPortal.Logging;
using HostPortal.Notifications;
using HostPortal.Security;
using HostPortal.Security.ApiKeys;
using HostPortal.ServiceDefaults;
using SystemC.Api;

var builder = WebApplication.CreateBuilder(args);

builder.AddPortalServiceDefaults(ReportEndpoints.SystemId);
builder.AddPortalAudit(ReportEndpoints.SystemId); // no database of its own: the outbox gets a small SQLite file
builder.AddPortalNotifications(ReportEndpoints.SystemId);
builder.Services.AddSingleton<ReportStore>();

// System C only knows API keys. The gateway holds a key that may act for users and adds who the user is.
builder.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
    .AddPortalApiKeys(options => builder.Configuration.GetSection("ApiKeys").Bind(options));
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Program.UserPolicy, policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(PortalClaimTypes.Subject)
        .RequireRole(PortalRoles.SystemCUser));

var app = builder.Build();

app.UsePortalForwardedHeaders();
app.UsePortalDefaults();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UsePortalUserLogContext();

app.MapReportEndpoints();
app.MapPortalHealthEndpoints();

app.Run();

public partial class Program
{
    public const string UserPolicy = "system-c-user";
}
