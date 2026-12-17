using System.Security.Cryptography.X509Certificates;
using HostPortal.Audit;
using HostPortal.Common.Security;
using HostPortal.Data;
using HostPortal.Identity.Data;
using HostPortal.Identity.Endpoints;
using HostPortal.Identity.Users;
using HostPortal.Identity.Users.External;
using HostPortal.Identity.Users.Ldap;
using OpenIddict.Client;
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

// Accounts live in the identity database. People prove who they are with the company directory (LDAP or Active
// Directory), an outside OpenID Connect provider, or (demo only) a user from configuration; each way in is linked to
// one account, so every system sees the same user id.
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<IPortalUserStore, AccountUserStore>();
builder.Services.AddScoped<PasswordSignIn>();
// Too many wrong passwords lock the user name for a while, and one address may only post so many passwords a minute.
builder.Services.AddSignInLimits(builder.Configuration);
builder.Services.AddIdentityAdmin();

var ldap = builder.Configuration.GetSection(LdapOptions.SectionName).Get<LdapOptions>() ?? new();
builder.Services.AddOptions<LdapOptions>().Bind(builder.Configuration.GetSection(LdapOptions.SectionName));
builder.Services.AddSingleton<ILdapDirectory, LdapDirectory>();
builder.Services.AddScoped<LdapSignInSource>();
if (ldap.Enabled)
{
    if (string.IsNullOrWhiteSpace(ldap.Host) || string.IsNullOrWhiteSpace(ldap.BaseDn))
        throw new InvalidOperationException("Ldap:Enabled is true, so set Ldap:Host and Ldap:BaseDn.");
    if (ldap.Security == LdapSecurity.None && !isLocal)
        throw new InvalidOperationException("Ldap:Security None sends passwords in clear text; use Ldaps or StartTls outside Development.");
    // Registered first, so a directory user wins over a demo user with the same name.
    builder.Services.AddScoped<IPasswordSignInSource>(services => services.GetRequiredService<LdapSignInSource>());
}

builder.Services.AddOptions<UserStoreOptions>().Bind(builder.Configuration.GetSection(UserStoreOptions.SectionName));
if (builder.Configuration.GetSection(UserStoreOptions.SectionName).Get<UserStoreOptions>()?.Users.Count > 0)
    builder.Services.AddSingleton<IPasswordSignInSource, ConfiguredUserSource>();

var external = builder.Configuration.GetSection(ExternalSignInOptions.SectionName).Get<ExternalSignInOptions>() ?? new();
builder.Services.AddOptions<ExternalSignInOptions>().Bind(builder.Configuration.GetSection(ExternalSignInOptions.SectionName));
foreach (var provider in external.Providers)
{
    if (!ExternalProviderOptions.IsValidName(provider.Name) || external.Providers.Count(p => p.Name == provider.Name) > 1)
        throw new InvalidOperationException($"ExternalSignIn: provider name '{provider.Name}' must be unique, lower-case letters, digits and dashes.");
    if (provider.Name is LdapOptions.ProviderName or ConfiguredUserSource.ProviderName)
        throw new InvalidOperationException($"ExternalSignIn: '{provider.Name}' is reserved.");
    if (!Uri.TryCreate(provider.Issuer, UriKind.Absolute, out var issuer) || (issuer.Scheme != Uri.UriSchemeHttps && !isLocal))
        throw new InvalidOperationException($"ExternalSignIn: provider '{provider.Name}' needs an https Issuer.");
}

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
    })
    .AddCookie(AccountSession.PendingScheme, options =>
    {
        options.Cookie.Name = "hp.identity.link";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = isLocal ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
        options.SlidingExpiration = false;
    });
builder.Services.AddAuthorization();
builder.Services.AddRazorPages();

// The identity server's own keys: they sign and encrypt tokens, and the state it sends to outside providers.
X509Certificate2? signingCertificate = null, encryptionCertificate = null;
var signing = builder.Configuration["Identity:SigningCertificate:Path"];
if (!string.IsNullOrEmpty(signing))
{
    signingCertificate = X509CertificateLoader.LoadPkcs12FromFile(signing, builder.Configuration["Identity:SigningCertificate:Password"]);
    encryptionCertificate = X509CertificateLoader.LoadPkcs12FromFile(builder.Configuration["Identity:EncryptionCertificate:Path"]!,
        builder.Configuration["Identity:EncryptionCertificate:Password"]);
}
else if (!isLocal)
{
    throw new InvalidOperationException("Configure Identity:SigningCertificate and Identity:EncryptionCertificate outside Development.");
}

var openIddict = builder.Services.AddOpenIddict();
openIddict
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
            PortalScopes.HostPortalApi, PortalScopes.PortalInternal, PortalScopes.IdentityAdminApi,
            .. apiResources.Select(r => r.Scope)]);
        // The audiences the gateway may ask for during token exchange, including this server's own admin API.
        options.RegisterAudiences([PortalScopes.IdentityAdminResource, .. apiResources.Select(r => r.Audience)]);

        options.SetAccessTokenLifetime(TimeSpan.FromMinutes(15))
            .SetRefreshTokenLifetime(TimeSpan.FromHours(8));

        // Access tokens are signed JWTs, not encrypted, so any system can validate them with standard JWT bearer.
        options.DisableAccessTokenEncryption();

        if (signingCertificate is not null)
            options.AddSigningCertificate(signingCertificate).AddEncryptionCertificate(encryptionCertificate!);
        else
            // New keys on every start: tokens from before a restart stop working, which is fine on a laptop.
            options.AddEphemeralSigningKey().AddEphemeralEncryptionKey();

        var aspNetCore = options.UseAspNetCore()
            .EnableAuthorizationEndpointPassthrough()
            .EnableTokenEndpointPassthrough()
            .EnableUserInfoEndpointPassthrough()
            .EnableEndSessionEndpointPassthrough()
            .EnableStatusCodePagesIntegration();
        if (isLocal)
            aspNetCore.DisableTransportSecurityRequirement();
    });

// The admin API accepts this server's own access tokens, meant for the identity-admin audience only.
openIddict.AddValidation(options =>
{
    options.UseLocalServer();
    options.UseAspNetCore();
    options.AddAudiences(PortalScopes.IdentityAdminResource);
});

// The identity server is itself a client of each outside provider (authorization code flow with PKCE).
if (external.Providers.Count > 0)
{
    openIddict.AddClient(options =>
    {
        options.AllowAuthorizationCodeFlow();
        if (signingCertificate is not null)
            options.AddSigningCertificate(signingCertificate).AddEncryptionCertificate(encryptionCertificate!);
        else
            options.AddEphemeralSigningKey().AddEphemeralEncryptionKey();

        var aspNetCore = options.UseAspNetCore().EnableRedirectionEndpointPassthrough();
        if (isLocal)
            aspNetCore.DisableTransportSecurityRequirement();
        options.UseSystemNetHttp();

        foreach (var provider in external.Providers)
        {
            var registration = new OpenIddictClientRegistration
            {
                Issuer = new Uri(provider.Issuer, UriKind.Absolute),
                ProviderName = provider.Name,
                ProviderDisplayName = provider.DisplayName,
                ClientId = provider.ClientId,
                ClientSecret = provider.ClientSecret,
                RedirectUri = new Uri($"callback/login/{provider.Name}", UriKind.Relative),
            };
            foreach (var scope in provider.Scopes)
                registration.Scopes.Add(scope);
            options.AddRegistration(registration);
        }
    });
}

var app = builder.Build();

app.UsePortalForwardedHeaders();
app.UsePortalDefaults();
app.UsePortalHsts();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UsePortalUserLogContext();

app.MapRazorPages();
app.MapConnectEndpoints();
app.MapExternalSignInEndpoints();
app.MapAdminEndpoints();
app.MapPortalHealthEndpoints();
app.MapGet("/", () => Results.Text("Host portal identity server. Discovery: /.well-known/openid-configuration"));

app.Run();

namespace HostPortal.Identity
{
    /// <summary>Lets tests start this app with WebApplicationFactory.</summary>
    public sealed class IdentityEntryPoint;
}
