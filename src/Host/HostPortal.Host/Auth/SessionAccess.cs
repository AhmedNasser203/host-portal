using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using HostPortal.Caching;
using HostPortal.Common.Security;
using HostPortal.Notifications.Hub;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace HostPortal.Host.Auth;

/// <summary>
/// Remembers when an admin last changed a person's access (their roles, or whether they may sign in). Kept in the
/// shared cache, so every copy of the host sees it; each copy keeps it in memory for a few seconds at most.
/// </summary>
public sealed class AccessChanges(HybridCache cache, TimeProvider timeProvider)
{
    /// <summary>Longer than a session lives (eight hours), so no session misses a change.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(9);

    /// <summary>How long a copy of the host may go on using what it read; another copy sees a change this late at most.</summary>
    public static readonly TimeSpan LocalFor = TimeSpan.FromSeconds(5);

    private static readonly HybridCacheEntryOptions WriteOptions = new() { Expiration = KeepFor, LocalCacheExpiration = LocalFor };

    // Reading a user with no change must not write "no change" to the shared cache: that could overwrite a change
    // another copy of the host has just written.
    private static readonly HybridCacheEntryOptions ReadOptions = new()
    {
        Expiration = KeepFor,
        LocalCacheExpiration = LocalFor,
        Flags = HybridCacheEntryFlags.DisableDistributedCacheWrite,
    };

    public static string Key(string userId) => CacheKeys.For("host-portal", "access-changed", userId);

    public ValueTask MarkAsync(string userId, CancellationToken cancellationToken = default) =>
        cache.SetAsync(Key(userId), timeProvider.GetUtcNow().ToUnixTimeMilliseconds(), WriteOptions, cancellationToken: cancellationToken);

    /// <summary>When the person's access last changed, or null when it has not changed lately.</summary>
    public async ValueTask<DateTimeOffset?> ChangedAtAsync(string userId, CancellationToken cancellationToken = default)
    {
        var milliseconds = await cache.GetOrCreateAsync(Key(userId),
            static _ => ValueTask.FromResult(0L), ReadOptions, cancellationToken: cancellationToken);
        return milliseconds == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
    }
}

public enum SessionAccessResult
{
    /// <summary>The session now holds the person's current name, email and roles.</summary>
    Updated,

    /// <summary>The identity server no longer accepts the session (the account was switched off): it must end.</summary>
    Ended,

    /// <summary>The identity server could not be asked; the session keeps what it had and is asked again later.</summary>
    Unavailable,
}

/// <summary>
/// Brings a signed-in session up to date when an admin changes the person's access, so new roles apply without
/// signing in again and a switched-off account is signed out on its next request. The session cookie notes when its
/// roles were read; on each request it is compared with <see cref="AccessChanges"/>, and when an admin changed the
/// access after that, the roles are read again from the identity server's userinfo endpoint.
/// </summary>
public sealed partial class SessionAccessRefresher(
    AccessChanges changes,
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    TimeProvider timeProvider,
    ILogger<SessionAccessRefresher> logger)
{
    /// <summary>The cookie's note of when its roles were read from the identity server.</summary>
    public const string ReadAtItem = "hp.access_read_at";

    /// <summary>The claims userinfo owns; everything else in the session stays as it was at sign-in.</summary>
    private static readonly string[] UserInfoClaims =
        [PortalClaimTypes.Name, PortalClaimTypes.PreferredUserName, PortalClaimTypes.Email, PortalClaimTypes.Role];

    /// <summary>Called when a session cookie is first written, at sign-in.</summary>
    public void Stamp(AuthenticationProperties properties) =>
        properties.Items[ReadAtItem] = timeProvider.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Runs on every request with a session cookie, after the access token was kept fresh. With
    /// <paramref name="force"/> the account is read again whether or not a change was noted.
    /// </summary>
    public async Task ValidateAsync(CookieValidatePrincipalContext context, bool force = false)
    {
        var principal = context.Principal;
        var userId = principal?.FindFirst(PortalClaimTypes.Subject)?.Value;
        if (principal is null || userId is null)
            return;

        if (!force)
        {
            var changedAt = await changes.ChangedAtAsync(userId, context.HttpContext.RequestAborted);
            if (changedAt is null || ReadAt(context.Properties) is { } readAt && readAt > changedAt)
                return;
        }

        var (result, updated) = await ReloadAsync(context.HttpContext, principal, context.Properties);
        switch (result)
        {
            case SessionAccessResult.Updated:
                context.ReplacePrincipal(updated!);
                context.ShouldRenew = true;
                break;
            case SessionAccessResult.Ended:
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                break;
        }
    }

    /// <summary>
    /// Reads the person's name, email and roles again and returns the session's principal with them. The cookie's
    /// note of when the roles were read is set in <paramref name="properties"/>; the caller writes the cookie.
    /// </summary>
    public async Task<(SessionAccessResult Result, ClaimsPrincipal? Principal)> ReloadAsync(
        HttpContext httpContext, ClaimsPrincipal principal, AuthenticationProperties properties)
    {
        var accessToken = properties.GetTokenValue("access_token");
        var userId = principal.FindFirst(PortalClaimTypes.Subject)?.Value;
        if (accessToken is null || userId is null)
            return (SessionAccessResult.Ended, null);

        // Noted before asking: a change made while the answer is on its way is newer than this and is read next time.
        var readAt = timeProvider.GetUtcNow();
        JsonDocument json;
        try
        {
            var options = oidcOptions.Get(PortalAuthSchemes.Oidc);
            var metadata = await options.ConfigurationManager!.GetConfigurationAsync(httpContext.RequestAborted);
            using var client = httpClientFactory.CreateClient("portal-oidc-userinfo");
            using var request = new HttpRequestMessage(HttpMethod.Get, metadata.UserInfoEndpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await client.SendAsync(request, httpContext.RequestAborted);

            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            {
                LogSessionEnded(logger, userId);
                return (SessionAccessResult.Ended, null);
            }
            if (!response.IsSuccessStatusCode)
            {
                LogUnavailable(logger, (int)response.StatusCode, null);
                return (SessionAccessResult.Unavailable, null);
            }
            json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(httpContext.RequestAborted),
                cancellationToken: httpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException
                                       || ex is TaskCanceledException && !httpContext.RequestAborted.IsCancellationRequested)
        {
            LogUnavailable(logger, null, ex);
            return (SessionAccessResult.Unavailable, null);
        }

        using (json)
        {
            if (!json.RootElement.TryGetProperty(PortalClaimTypes.Subject, out var sub) || sub.GetString() != userId)
            {
                LogSessionEnded(logger, userId);
                return (SessionAccessResult.Ended, null);
            }

            properties.Items[ReadAtItem] = readAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            return (SessionAccessResult.Updated, WithUserInfo(principal, json.RootElement));
        }
    }

    /// <summary>The same session, with name, user name, email and roles taken from a userinfo answer.</summary>
    public static ClaimsPrincipal WithUserInfo(ClaimsPrincipal principal, JsonElement userInfo)
    {
        var old = (ClaimsIdentity)principal.Identity!;
        var identity = new ClaimsIdentity(old.AuthenticationType, old.NameClaimType, old.RoleClaimType);
        identity.AddClaims(old.Claims.Where(c => !UserInfoClaims.Contains(c.Type)).Select(c => c.Clone(identity)));

        foreach (var type in UserInfoClaims)
        {
            if (!userInfo.TryGetProperty(type, out var value))
                continue;
            var values = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToArray() : [value];
            foreach (var item in values)
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } text)
                    identity.AddClaim(new Claim(type, text, ClaimValueTypes.String, old.Claims.FirstOrDefault()?.Issuer ?? ClaimsIdentity.DefaultIssuer));
        }
        return new ClaimsPrincipal(identity);
    }

    private static DateTimeOffset? ReadAt(AuthenticationProperties properties) =>
        properties.Items.TryGetValue(ReadAtItem, out var value)
        && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds)
            ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
            : null;

    [LoggerMessage(Level = LogLevel.Information, Message = "The identity server no longer accepts the session of {UserId}; it is ended")]
    private static partial void LogSessionEnded(ILogger logger, string userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading changed access from userinfo failed ({StatusCode}); the session keeps its roles for now")]
    private static partial void LogUnavailable(ILogger logger, int? statusCode, Exception? exception);
}

/// <summary>What happens when an admin changes someone's access: it is noted, and their open shell is told.</summary>
public static class AccessChangeNotice
{
    /// <summary>The shell's hub method: the person's access changed, so their menu is read again.</summary>
    public const string ClientMethod = "access-changed";

    public static async Task SendAsync(string userId, AccessChanges changes, IHubContext<NotificationHub> hub, CancellationToken cancellationToken)
    {
        await changes.MarkAsync(userId, cancellationToken);
        await hub.Clients.User(userId).SendAsync(ClientMethod, cancellationToken);
    }
}
