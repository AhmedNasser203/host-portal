using System.Security.Claims;
using HostPortal.Audit;
using HostPortal.Common.Security;
using HostPortal.Logging;
using HostPortal.Notifications;
using HostPortal.Security;
using HostPortal.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using SystemB.Legacy.Data;
using SystemB.Legacy.Legacy;

var builder = WebApplication.CreateBuilder(args);

builder.AddPortalServiceDefaults(Program.SystemId);
builder.Services.AddDbContext<LegacyDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("legacy") ?? "Data Source=system-b.db"));
builder.AddPortalAudit<LegacyDbContext>(Program.SystemId);
builder.AddPortalNotifications(Program.SystemId);
builder.Services.AddSingleton<LegacyAccountDirectory>();

// System B keeps its own login form and cookie. The gateway's signed headers are an extra way in, translated into
// that same cookie by GatewaySessionBridge.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "hp.system-b";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.LoginPath = "/login";
        options.LogoutPath = "/logout";
        options.ExpireTimeSpan = TimeSpan.FromHours(1);
    })
    .AddPortalTrustedHeaders(options =>
    {
        options.SystemId = Program.SystemId;
        options.SharedSecret = builder.Configuration["Gateway:SharedSecret"]
            ?? throw new InvalidOperationException("Gateway:SharedSecret is not configured.");
    });
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options => options.Cookie.Name = "hp.system-b.af");
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Login");
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<LegacyDbContext>().Database.EnsureCreated();

app.UsePortalForwardedHeaders();
app.UsePortalDefaults();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<GatewaySessionBridge>();
app.UseAuthorization();
app.UsePortalUserLogContext();

app.MapRazorPages();
app.MapPortalHealthEndpoints();

app.Run();

public partial class Program
{
    public const string SystemId = "system-b";

    /// <summary>The identity legacy code sees: its own account number, plus the portal user id when signed in through the portal.</summary>
    public static ClaimsPrincipal CreateLegacyPrincipal(LegacyAccount account, string signedInVia, string? portalUserId)
    {
        var claims = new List<Claim>
        {
            new(PortalClaimTypes.Subject, portalUserId ?? $"legacy:{account.Number}"),
            new(PortalClaimTypes.Name, account.DisplayName),
            new(PortalClaimTypes.Email, account.Email),
            new(LegacyClaimTypes.AccountNumber, account.Number),
            new(LegacyClaimTypes.SignedInVia, signedInVia),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme,
            PortalClaimTypes.Name, PortalClaimTypes.Role));
    }
}
