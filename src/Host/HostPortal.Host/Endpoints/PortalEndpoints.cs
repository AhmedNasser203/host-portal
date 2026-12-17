using HostPortal.Audit;
using HostPortal.Caching;
using HostPortal.Common.Contracts;
using HostPortal.Common.Security;
using HostPortal.Host.Auth;
using HostPortal.Host.Configuration;
using HostPortal.Host.Systems;
using HostPortal.Notifications;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Hybrid;

namespace HostPortal.Host.Endpoints;

/// <summary>What the shell calls: sign-in, sign-out, the manifest and the current user.</summary>
public static class PortalEndpoints
{
    public static IEndpointRouteBuilder MapPortalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/account/login", (string? returnUrl, HttpContext context) =>
            Results.Challenge(new AuthenticationProperties { RedirectUri = SafeReturnUrl(returnUrl) }, [PortalAuthSchemes.Oidc]));

        // POST only, and the session cookie is SameSite=Lax, so another site cannot sign the user out.
        endpoints.MapPost("/account/logout", async (HttpContext context, HybridCache cache, IAuditLogger audit) =>
        {
            var userId = context.User.FindFirst(PortalClaimTypes.Subject)?.Value;
            if (userId is not null)
            {
                await audit.WriteAsync("portal.sign_out", "session", userId, cancellationToken: context.RequestAborted);
                await cache.RemoveByTagAsync(CacheTags.User(userId), context.RequestAborted);
            }
            return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [PortalAuthSchemes.Cookie, PortalAuthSchemes.Oidc]);
        }).RequireAuthorization();

        // The identity server's page where people see, link and remove the ways they sign in.
        endpoints.MapGet("/account/sign-ins", (IConfiguration configuration) =>
            Uri.TryCreate(configuration["Identity:Authority"], UriKind.Absolute, out var authority)
                ? Results.Redirect(new Uri(authority, "account/links").ToString())
                : Results.NotFound()).RequireAuthorization();

        // Lets the shell find out whether to send the user to sign in, without a failing request in the console.
        endpoints.MapGet("/api/session", (HttpContext context) => new { signedIn = context.User.Identity?.IsAuthenticated == true })
            .AllowAnonymous();

        var api = endpoints.MapGroup("/api").RequireAuthorization();

        api.MapGet("/me", (IUserContext user) =>
            new ManifestUser(user.UserId!, user.UserName ?? user.UserId!, user.Email, user.Roles));

        api.MapGet("/manifest", async (IUserContext user, SystemRegistry registry, HybridCache cache, CancellationToken ct) =>
        {
            // The menu changes rarely, so it is cached per user; signing out or an admin's change to a system clears it.
            var userId = user.UserId!;
            var systems = await cache.GetOrCreateAsync(
                CacheKeys.For("host-portal", "manifest", userId),
                (Registry: registry, Roles: user.Roles),
                static async (state, ct) => BuildMenu(await state.Registry.GetAllAsync(ct), state.Roles),
                tags: [CacheTags.User(userId), SystemRegistry.CacheTag],
                cancellationToken: ct);

            return new PortalManifest(new ManifestUser(userId, user.UserName ?? userId, user.Email, user.Roles), systems);
        });

        api.MapPost("/notifications/test", async (IUserContext user, INotificationService notifications, CancellationToken ct) =>
        {
            await notifications.SendAsync(new NotificationRecipient(user.UserId!, user.Email),
                "Test notification", "Notifications reach this shell live over SignalR.",
                NotificationChannels.InApp | NotificationChannels.Email, NotificationSeverity.Success, cancellationToken: ct);
            return Results.Accepted();
        });

        return endpoints;
    }

    public static List<SystemManifestEntry> BuildMenu(PortalOptions options, IReadOnlyCollection<string> roles) =>
        BuildMenu(SystemRegistry.Merge(options, []), roles);

    /// <summary>The systems the user may open, in the admin's order and then by name.</summary>
    public static List<SystemManifestEntry> BuildMenu(IEnumerable<PortalSystem> systems, IReadOnlyCollection<string> roles) =>
        systems
            .Where(s => s.Allows(roles))
            .OrderBy(s => s.SortOrder ?? int.MaxValue)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Select(s => new SystemManifestEntry(
                s.Id, s.Name, s.Description, s.Icon,
                $"/systems/{s.Id}{(s.Options.EntryPath.StartsWith('/') ? s.Options.EntryPath : "/" + s.Options.EntryPath)}",
                s.Options.AuthMode,
                $"/systems/{s.Id}",
                Frontend(s.Id, s.Options.Frontend)))
            .ToList();

    private static SystemFrontend Frontend(string id, PortalFrontendOptions frontend) =>
        frontend.Type == SystemFrontendType.Federated
            ? new SystemFrontend(SystemFrontendType.Federated, $"/systems/{id}{frontend.RemoteEntry}", frontend.RemoteName, frontend.ExposedModule)
            : SystemFrontend.Iframe;

    internal static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\")
            ? returnUrl
            : "/";
}
