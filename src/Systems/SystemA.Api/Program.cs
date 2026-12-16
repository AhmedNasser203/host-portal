using HostPortal.Audit;
using HostPortal.Common.Security;
using HostPortal.Data;
using HostPortal.Logging;
using HostPortal.Notifications;
using HostPortal.Security;
using HostPortal.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using SystemA.Api;
using SystemA.Api.Data;

var builder = WebApplication.CreateBuilder(args);

builder.AddPortalServiceDefaults(OrderEndpoints.SystemId);
builder.AddPortalDbContext<OrdersDbContext>("orders", "system-a.db");
builder.AddPortalAudit<OrdersDbContext>(OrderEndpoints.SystemId);
builder.AddPortalNotifications(OrderEndpoints.SystemId);

// System A trusts the portal's identity server directly: a standard JWT bearer with audience "system-a".
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddPortalJwtBearer(builder.Configuration, builder.Environment, PortalScopes.SystemAResource);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Program.UserPolicy, policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(PortalRoles.SystemAUser)
        .RequireAssertion(ctx => ctx.User.FindAll(PortalClaimTypes.Scope)
            .SelectMany(c => c.Value.Split(' ')).Contains(PortalScopes.SystemAApi)));

var app = builder.Build();

app.UsePortalForwardedHeaders();
app.UsePortalDefaults();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UsePortalUserLogContext();

app.MapOrderEndpoints();
app.MapPortalHealthEndpoints();

app.Run();

public partial class Program
{
    public const string UserPolicy = "system-a-user";
}
