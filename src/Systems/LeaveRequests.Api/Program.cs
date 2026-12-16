using HostPortal.Audit;
using HostPortal.Common.Security;
using HostPortal.Logging;
using HostPortal.Notifications;
using HostPortal.Security;
using HostPortal.ServiceDefaults;
using LeaveRequests.Api;
using LeaveRequests.Api.Application;
using LeaveRequests.Api.Data;
using LeaveRequests.Api.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Step 4 of "Adding a new system" in the README: the shared defaults, audit, notifications and the sign-in mode.
builder.AddPortalServiceDefaults(LeaveEndpoints.SystemId);
builder.Services.AddDbContext<LeaveDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("leave") ?? "Data Source=leave-requests.db"));
builder.AddPortalAudit<LeaveDbContext>(LeaveEndpoints.SystemId);
builder.AddPortalNotifications(LeaveEndpoints.SystemId);

builder.Services.Configure<LeaveOptions>(builder.Configuration.GetSection(LeaveOptions.SectionName));
builder.Services.AddScoped<LeaveService>();

// BearerToken mode: the gateway exchanges the user's portal token for one whose audience is "leave-requests".
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddPortalJwtBearer(builder.Configuration, builder.Environment, LeaveEndpoints.SystemId);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(LeaveEndpoints.UserPolicy, policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(LeaveEndpoints.UserRole)
        .RequireAssertion(ctx => ctx.User.FindAll(PortalClaimTypes.Scope)
            .SelectMany(c => c.Value.Split(' ')).Contains("leave-requests.api")))
    .AddPolicy(LeaveEndpoints.ApproverPolicy, policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(LeaveEndpoints.ApproverRole));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<LeaveDbContext>().Database.EnsureCreated();

app.UsePortalForwardedHeaders();
app.UsePortalDefaults();
// The UI (built from src/Frontend/apps/leave-requests): remoteEntry.js for the shell and index.html for a page of its
// own. Hashed files under /assets never change; the rest is revalidated so a new build is picked up at once.
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
        context.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
});
app.UseAuthentication();
app.UseAuthorization();
app.UsePortalUserLogContext();

app.MapLeaveEndpoints();
app.MapPortalHealthEndpoints();
// Deep links such as /approvals load the page, which picks the tab from the path.
app.MapFallback("api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("{*path:nonfile}", "index.html").AllowAnonymous();

app.Run();
