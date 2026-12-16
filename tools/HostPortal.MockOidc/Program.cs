using System.Net;
using System.Security.Claims;
using System.Text;
using HostPortal.MockOidc;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

// A stand-in for an outside identity provider (a partner's Entra ID, Okta, Keycloak and so on). It speaks real OpenID
// Connect (discovery, code flow with PKCE, signed identity tokens, user info), but anyone can sign in as any configured
// user with one click. For tests and the container demo only.
var builder = WebApplication.CreateBuilder(args);
var settings = builder.Configuration.Get<MockSettings>() ?? new();

// One throwaway database per run.
var database = $"Data Source={Path.Combine(Path.GetTempPath(), $"mock-oidc-{Guid.NewGuid():N}.db")}";
builder.Services.AddDbContext<MockDbContext>(db =>
{
    db.UseSqlite(database);
    db.UseOpenIddict();
});

builder.Services.AddOpenIddict()
    .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<MockDbContext>())
    .AddServer(options =>
    {
        if (!string.IsNullOrEmpty(settings.Issuer))
            options.SetIssuer(new Uri(settings.Issuer, UriKind.Absolute));
        options.SetAuthorizationEndpointUris("connect/authorize")
            .SetTokenEndpointUris("connect/token")
            .SetUserInfoEndpointUris("connect/userinfo");
        options.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
        options.RegisterScopes(Scopes.OpenId, Scopes.Profile, Scopes.Email, "roles");
        options.AddEphemeralSigningKey().AddEphemeralEncryptionKey().DisableAccessTokenEncryption();
        options.UseAspNetCore()
            .EnableAuthorizationEndpointPassthrough()
            .EnableUserInfoEndpointPassthrough()
            .DisableTransportSecurityRequirement();
    });

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<MockDbContext>().Database.EnsureCreatedAsync();
    var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
    foreach (var client in settings.Clients)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = client.ClientId,
            ClientSecret = client.ClientSecret,
            ClientType = ClientTypes.Confidential,
            Permissions =
            {
                Permissions.Endpoints.Authorization, Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode, Permissions.ResponseTypes.Code,
                Permissions.Scopes.Profile, Permissions.Scopes.Email, Permissions.Prefixes.Scope + "roles",
            },
        };
        foreach (var uri in client.RedirectUris)
            descriptor.RedirectUris.Add(new Uri(uri, UriKind.Absolute));
        await applications.CreateAsync(descriptor);
    }
}

app.MapGet("/", () => Results.Text("Mock OpenID Connect provider for tests. Discovery: /.well-known/openid-configuration"));

app.MapMethods("/connect/authorize", [HttpMethods.Get, HttpMethods.Post], (HttpContext context) =>
{
    var request = context.GetOpenIddictServerRequest()!;
    var chosen = context.Request.HasFormContentType ? context.Request.Form["mock_user"].ToString() : null;
    var user = settings.Users.FirstOrDefault(u => u.Subject == chosen);
    if (user is null)
        return Results.Content(ChooserPage(request, settings), "text/html; charset=utf-8");

    var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
    identity.SetClaim(Claims.Subject, user.Subject)
        .SetClaim(Claims.Name, user.Name)
        .SetClaim(Claims.PreferredUsername, user.UserName)
        .SetClaim(Claims.Email, user.Email)
        .SetClaims("roles", [.. user.Roles]);
    identity.AddClaim(new Claim(Claims.EmailVerified, user.EmailVerified ? "true" : "false", ClaimValueTypes.Boolean));
    identity.SetScopes(request.GetScopes());
    identity.SetDestinations(_ => [Destinations.AccessToken, Destinations.IdentityToken]);
    return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
});

app.MapMethods("/connect/userinfo", [HttpMethods.Get, HttpMethods.Post], async (HttpContext context) =>
{
    var principal = (await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme)).Principal!;
    var user = settings.Users.First(u => u.Subject == principal.GetClaim(Claims.Subject));
    return Results.Ok(new Dictionary<string, object?>
    {
        [Claims.Subject] = user.Subject, [Claims.Name] = user.Name, [Claims.PreferredUsername] = user.UserName,
        [Claims.Email] = user.Email, [Claims.EmailVerified] = user.EmailVerified, ["roles"] = user.Roles,
    });
});

app.Run();

static string ChooserPage(OpenIddictRequest request, MockSettings settings)
{
    var hidden = new StringBuilder();
    foreach (var (name, value) in request.GetParameters())
        hidden.Append($"<input type=\"hidden\" name=\"{WebUtility.HtmlEncode(name)}\" value=\"{WebUtility.HtmlEncode((string?)value)}\" />");
    var buttons = string.Concat(settings.Users.Select(u =>
        $"<button type=\"submit\" name=\"mock_user\" value=\"{WebUtility.HtmlEncode(u.Subject)}\">Sign in as {WebUtility.HtmlEncode(u.Name)} ({WebUtility.HtmlEncode(u.Email)})</button>"));
    return $$"""
        <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>{{WebUtility.HtmlEncode(settings.Title)}}</title>
        <style>body{font-family:system-ui,sans-serif;display:grid;place-items:center;min-height:100vh;margin:0;background:#fbf7f0}
        main{background:#fff;padding:2rem;border-radius:12px;box-shadow:0 8px 30px rgba(0,0,0,.08);width:min(420px,92vw)}
        button{display:block;width:100%;margin:.5rem 0;padding:.7rem;border:0;border-radius:8px;background:#b45309;color:#fff;font-size:1rem;cursor:pointer}</style>
        </head><body><main><h1>{{WebUtility.HtmlEncode(settings.Title)}}</h1><p>Test provider: pick who to be.</p>
        <form method="post" action="/connect/authorize">{{hidden}}{{buttons}}</form></main></body></html>
        """;
}

namespace HostPortal.MockOidc
{
    public sealed class MockDbContext(DbContextOptions<MockDbContext> options) : DbContext(options);

    public sealed class MockSettings
    {
        public string? Issuer { get; set; }
        public string Title { get; set; } = "Partner sign-in (test)";
        public List<MockClient> Clients { get; set; } = [];
        public List<MockUser> Users { get; set; } = [];
    }

    public sealed class MockClient
    {
        public string ClientId { get; set; } = string.Empty;
        public string ClientSecret { get; set; } = string.Empty;
        public List<string> RedirectUris { get; set; } = [];
    }

    public sealed class MockUser
    {
        public string Subject { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public bool EmailVerified { get; set; } = true;
        public List<string> Roles { get; set; } = [];
    }

    /// <summary>Lets tests start this app with WebApplicationFactory.</summary>
    public sealed class MockOidcEntryPoint;
}
