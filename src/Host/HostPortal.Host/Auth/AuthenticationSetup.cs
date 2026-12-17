using Microsoft.Extensions.Logging;
using HostPortal.Common.Security;
using HostPortal.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using HostPortal.Audit;

namespace HostPortal.Host.Auth;

public static class PortalAuthSchemes
{
    public const string Cookie = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string Oidc = OpenIdConnectDefaults.AuthenticationScheme;

    /// <summary>Service tokens for the internal API that systems call (audit and notifications).</summary>
    public const string Internal = JwtBearerDefaults.AuthenticationScheme;

    public const string InternalPolicy = "portal-internal";
    public const string AdminPolicy = "portal-admin";
}

public static class AuthenticationSetup
{
    /// <summary>
    /// BFF sign-in: the browser holds only an HTTP-only cookie. The OIDC tokens stay on the server inside the cookie
    /// ticket and are never visible to JavaScript.
    /// </summary>
    public static IHostApplicationBuilder AddPortalAuthentication(this IHostApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var environment = builder.Environment;
        var isLocal = environment.IsDevelopment() || environment.IsEnvironment("Testing");

        builder.Services.AddSingleton<CookieTokenRefresher>();
        builder.Services.AddSingleton<AccessChanges>();
        builder.Services.AddSingleton<SessionAccessRefresher>();

        builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = PortalAuthSchemes.Cookie;
                options.DefaultChallengeScheme = PortalAuthSchemes.Oidc;
            })
            .AddCookie(PortalAuthSchemes.Cookie, options =>
            {
                options.Cookie.Name = "hp.portal";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = isLocal ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;
                // A signed-in user without the right role gets a plain 403 (shown as ProblemDetails), not a redirect
                // to an access denied page that does not exist.
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
                options.Events.OnSigningIn = context =>
                {
                    // A new session notes when its roles were read. A session brought up to date already has the note.
                    if (!context.Properties.Items.ContainsKey(SessionAccessRefresher.ReadAtItem))
                        context.HttpContext.RequestServices.GetRequiredService<SessionAccessRefresher>().Stamp(context.Properties);
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = async context =>
                {
                    var services = context.HttpContext.RequestServices;
                    var refreshed = await services.GetRequiredService<CookieTokenRefresher>().ValidateAsync(context);
                    // A session that just ended needs nothing more. Otherwise apply any change an admin made to its
                    // access, and read the account again whenever the tokens were refreshed (every few minutes), so
                    // roles stay current even where this host copy did not hear of a change.
                    if (context.Principal is not null)
                        await services.GetRequiredService<SessionAccessRefresher>().ValidateAsync(context, force: refreshed);
                };
            })
            .AddOpenIdConnect(PortalAuthSchemes.Oidc, options =>
            {
                options.Authority = configuration["Identity:Authority"];
                options.ClientId = configuration["Identity:ClientId"];
                options.ClientSecret = configuration["Identity:ClientSecret"];
                options.RequireHttpsMetadata = !isLocal;
                options.ResponseType = "code";
                options.UsePkce = true;
                options.SaveTokens = true;
                options.GetClaimsFromUserInfoEndpoint = true;
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = PortalClaimTypes.Name;
                options.TokenValidationParameters.RoleClaimType = PortalClaimTypes.Role;

                options.Scope.Clear();
                foreach (var scope in new[] { "openid", "profile", "email", "roles", "offline_access", PortalScopes.HostPortalApi })
                    options.Scope.Add(scope);

                // Roles come from userinfo as a JSON array; keep each as its own role claim.
                options.ClaimActions.MapJsonKey(PortalClaimTypes.Role, PortalClaimTypes.Role);

                options.Events.OnRedirectToIdentityProvider = context =>
                {
                    // API and hub calls from the shell get a 401 instead of an HTML redirect they cannot follow.
                    if (IsApiRequest(context.Request))
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.HandleResponse();
                    }
                    return Task.CompletedTask;
                };
                options.Events.OnRemoteFailure = context =>
                {
                    // An expired or replayed sign-in (for example the back button after signing in) is not a
                    // server error. Log it and offer a fresh sign-in, without redirecting in a loop.
                    context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("HostPortal.Host.SignIn")
                        .LogWarning(context.Failure, "Sign-in callback failed");
                    context.HandleResponse();
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    context.Response.ContentType = "text/html; charset=utf-8";
                    return context.Response.WriteAsync(
                        "<!DOCTYPE html><p>Sign-in could not be completed. <a href=\"/account/login?returnUrl=%2F\">Try again</a>.</p>");
                };
                options.Events.OnTokenValidated = async context =>
                {
                    var principal = context.Principal!;
                    var audit = context.HttpContext.RequestServices.GetRequiredService<IAuditLogger>();
                    var userId = principal.FindFirst(PortalClaimTypes.Subject)?.Value ?? "unknown";
                    await audit.WriteAsync("portal.sign_in", "session", userId,
                        actor: new AuditActor(userId, principal.FindFirst(PortalClaimTypes.Name)?.Value),
                        cancellationToken: context.HttpContext.RequestAborted);
                };
            })
            .AddPortalJwtBearer(configuration, environment, PortalScopes.HostPortalResource);

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(PortalAuthSchemes.InternalPolicy, policy => policy
                .AddAuthenticationSchemes(PortalAuthSchemes.Internal)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.FindAll(PortalClaimTypes.Scope)
                    .SelectMany(c => c.Value.Split(' '))
                    .Contains(PortalScopes.PortalInternal)))
            .AddPolicy(PortalAuthSchemes.AdminPolicy, policy => policy.RequireRole(PortalRoles.Admin));

        return builder;
    }

    public static bool IsApiRequest(HttpRequest request) =>
        request.Path.StartsWithSegments("/api") || request.Path.StartsWithSegments("/hubs")
        || request.Headers.XRequestedWith == "XMLHttpRequest"
        // Script calls from systems inside the shell send X-CSRF; they need a 401, not a sign-in page.
        || request.Headers.ContainsKey(PortalHeaders.Csrf);
}
