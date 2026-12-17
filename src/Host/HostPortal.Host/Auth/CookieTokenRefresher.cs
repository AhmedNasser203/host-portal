using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace HostPortal.Host.Auth;

/// <summary>
/// Keeps the access token in the cookie fresh. On each request it checks the expiry, and a minute before the token
/// expires it uses the refresh token. If refreshing fails (for example the user was disabled), the session ends and
/// the user signs in again.
/// </summary>
public sealed partial class CookieTokenRefresher(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    TimeProvider timeProvider,
    ILogger<CookieTokenRefresher> logger)
{
    public static readonly TimeSpan RefreshBeforeExpiry = TimeSpan.FromMinutes(1);

    /// <summary>Returns true when it got new tokens, so the caller can read the account again too.</summary>
    public async Task<bool> ValidateAsync(CookieValidatePrincipalContext context)
    {
        var properties = context.Properties;
        var expiresAt = properties.GetTokenValue("expires_at");
        var refreshToken = properties.GetTokenValue("refresh_token");
        if (expiresAt is null || refreshToken is null)
            return false;

        var expiry = DateTimeOffset.Parse(expiresAt, CultureInfo.InvariantCulture);
        if (expiry - timeProvider.GetUtcNow() > RefreshBeforeExpiry)
            return false;

        var options = oidcOptions.Get(PortalAuthSchemes.Oidc);
        var metadata = await options.ConfigurationManager!.GetConfigurationAsync(context.HttpContext.RequestAborted);

        using var client = httpClientFactory.CreateClient("portal-oidc-refresh");
        using var response = await client.PostAsync(metadata.TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = options.ClientId!,
            ["client_secret"] = options.ClientSecret!,
        }), context.HttpContext.RequestAborted);

        if (!response.IsSuccessStatusCode)
        {
            LogRefreshFailed(logger, (int)response.StatusCode);
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return false;
        }

        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(context.HttpContext.RequestAborted));
        var root = json.RootElement;
        var expiresIn = root.GetProperty("expires_in").GetInt32();

        properties.UpdateTokenValue("access_token", root.GetProperty("access_token").GetString()!);
        if (root.TryGetProperty("refresh_token", out var newRefresh))
            properties.UpdateTokenValue("refresh_token", newRefresh.GetString()!);
        properties.UpdateTokenValue("expires_at",
            timeProvider.GetUtcNow().AddSeconds(expiresIn).ToString("o", CultureInfo.InvariantCulture));

        // Writes the updated cookie on this response.
        context.ShouldRenew = true;
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing the access token failed with {StatusCode}; the session is ended")]
    private static partial void LogRefreshFailed(ILogger logger, int statusCode);
}
