using System.Security.Cryptography.X509Certificates;
using HostPortal.Audit;
using HostPortal.Common.Security;
using HostPortal.Data;
using HostPortal.Identity.Data;
using HostPortal.Identity.Endpoints;
using HostPortal.Identity.Users;
using HostPortal.Logging;
using HostPortal.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

const string SystemName = "identity";

var builder = WebApplication.CreateBuilder(args);
var isLocal = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing");

builder.AddPortalServiceDefaults(SystemName);

// SQLite on a laptop, PostgreSQL in production (Database:Provider). The schema is migrated before the seeder runs.
builder.AddPortalDbContext<IdentityDbContext>("identity", "identity.db", options => options.UseOpenIddict());
builder.AddPortalDataProtection<IdentityDbContext>("host-portal-identity");

// The seeder needs the database, so it is registered before the audit outbox dispatcher that reads it.
builder.Services.AddOptions<ClientsOptions>().Bind(builder.Configuration.GetSection(ClientsOptions.SectionName));
builder.Services.AddHostedService<ClientSeeder>();
builder.AddPortalAudit<IdentityDbContext>(SystemName);

builder.Services.AddOptions<UserStoreOptions>().Bind(builder.Configuration.GetSection(UserStoreOptions.SectionName));
builder.Services.AddSingleton<IPortalUserStore, ConfiguredUserStore>();

// The SSO session: once signed in here, every portal client gets tokens without asking for the password again.
builder.Services.AddAuthentication(ConnectEndpoints.SessionScheme)
    .AddCookie(ConnectEndpoints.SessionScheme, options =>
    {
        options.LoginPath = "/account/login";
        options.Cookie.Name = "hp.identity";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = isLocal ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization();
builder.Services.AddRazorPages();

builder.Services.AddOpenIddict()
    .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<IdentityDbContext>())
    .AddServer(options =>
    {
        options.SetAuthorizationEndpointUris("connect/authorize")
            .SetTokenEndpointUris("connect/token")
            .SetUserInfoEndpointUris("connect/userinfo")
            .SetEndSessionEndpointUris("connect/endsession")
            .SetRevocationEndpointUris("connect/revoke");

        options.AllowAuthorizationCodeFlow()
            .RequireProofKeyForCodeExchange()
            .AllowRefreshTokenFlow()
            .AllowClientCredentialsFlow()
            .AllowTokenExchangeFlow();

        // Systems that accept portal tokens come from configuration (Clients:ApiResources), so adding one needs no code.
        var apiResources = builder.Configuration.GetSection(ClientsOptions.SectionName).Get<ClientsOptions>()?.ApiResources ?? [];
        options.RegisterScopes([
            Scopes.Email, Scopes.Profile, Scopes.Roles, Scopes.OfflineAccess,
            PortalScopes.HostPortalApi, PortalScopes.PortalInternal,
            .. apiResources.Select(r => r.Scope)]);
        // The audiences the gateway may ask for during token exchange.
        if (apiResources.Count > 0)
            options.RegisterAudiences([.. apiResources.Select(r => r.Audience)]);

        options.SetAccessTokenLifetime(TimeSpan.FromMinutes(15))
            .SetRefreshTokenLifetime(TimeSpan.FromHours(8));

        // Access tokens are signed JWTs, not encrypted, so any system can validate them with standard JWT bearer.
        options.DisableAccessTokenEncryption();

        var signing = builder.Configuration["Identity:SigningCertificate:Path"];
        if (!string.IsNullOrEmpty(signing))
        {
            options.AddSigningCertificate(X509CertificateLoader.LoadPkcs12FromFile(
                signing, builder.Configuration["Identity:SigningCertificate:Password"]));
            options.AddEncryptionCertificate(X509CertificateLoader.LoadPkcs12FromFile(
                builder.Configuration["Identity:EncryptionCertificate:Path"]!,
                builder.Configuration["Identity:EncryptionCertificate:Password"]));
        }
        else if (isLocal)
        {
            // New keys on every start: tokens from before a restart stop working, which is fine on a laptop.
            options.AddEphemeralSigningKey().AddEphemeralEncryptionKey();
        }
        else
        {
            throw new InvalidOperationException("Configure Identity:SigningCertificate and Identity:EncryptionCertificate outside Development.");
        }

        var aspNetCore = options.UseAspNetCore()
            .EnableAuthorizationEndpointPassthrough()
            .EnableTokenEndpointPassthrough()
            .EnableUserInfoEndpointPassthrough()
            .EnableEndSessionEndpointPassthrough()
            .EnableStatusCodePagesIntegration();
        if (isLocal)
            aspNetCore.DisableTransportSecurityRequirement();
    });

var app = builder.Build();

app.UsePortalForwardedHeaders();
app.UsePortalDefaults();
app.UsePortalHsts();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UsePortalUserLogContext();

app.MapRazorPages();
app.MapConnectEndpoints();
app.MapPortalHealthEndpoints();
app.MapGet("/", () => Results.Text("Host portal identity server. Discovery: /.well-known/openid-configuration"));

app.Run();

namespace HostPortal.Identity
{
    /// <summary>Lets tests start this app with WebApplicationFactory.</summary>
    public sealed class IdentityEntryPoint;
}
