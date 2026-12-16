using System.Net.Http.Headers;
using System.Text.Json;
using HostPortal.Caching;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Tracing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace HostPortal.Host.Gateway;

/// <summary>
/// Gets a token for one system on behalf of the signed in user by token exchange (RFC 8693). The system receives a
/// short lived token whose audience is only that system, never the user's portal token. Tokens are cached in this
/// process's memory only (never in Redis) until shortly before they expire.
/// </summary>
public sealed partial class SystemTokenService(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    HybridCache cache,
    ILogger<SystemTokenService> logger)
{
    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(4),
        LocalCacheExpiration = TimeSpan.FromMinutes(4),
        Flags = HybridCacheEntryFlags.DisableDistributedCache,
    };

    public async Task<string> GetTokenAsync(HttpContext httpContext, string systemId, string audience, string? scope)
    {
        var userId = httpContext.User.FindFirst(PortalClaimTypes.Subject)?.Value
            ?? throw new ForbiddenException("Sign in to open this system.");
        var userToken = await httpContext.GetTokenAsync("access_token")
            ?? throw new PortalException(ErrorCodes.Unauthorized, "Your session has no access token. Sign in again.", System.Net.HttpStatusCode.Unauthorized);

        // The key includes a hash of the user's token, so a refreshed portal token gets a fresh exchanged token.
        var key = CacheKeys.For("host-portal", "exchanged-token", systemId, userId, TokenFingerprint(userToken));
        return await cache.GetOrCreateAsync(
            key,
            (userToken, audience, scope),
            async (state, cancellationToken) => await ExchangeAsync(state.userToken, state.audience, state.scope, cancellationToken),
            CacheOptions,
            tags: [CacheTags.User(userId), CacheTags.System(systemId)],
            cancellationToken: httpContext.RequestAborted);
    }

    private async Task<string> ExchangeAsync(string subjectToken, string audience, string? scope, CancellationToken cancellationToken)
    {
        using var activity = PortalTelemetry.StartActivity("gateway.token_exchange");
        activity?.SetTag("portal.audience", audience);

        var options = oidcOptions.Get(PortalAuthSchemesForGateway.Oidc);
        var metadata = await options.ConfigurationManager!.GetConfigurationAsync(cancellationToken);

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
            ["subject_token"] = subjectToken,
            ["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["requested_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["audience"] = audience,
        };
        if (!string.IsNullOrEmpty(scope))
            form["scope"] = scope;

        using var client = httpClientFactory.CreateClient("portal-token-exchange");
        using var request = new HttpRequestMessage(HttpMethod.Post, metadata.TokenEndpoint) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(
            System.Text.Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(options.ClientId!)}:{Uri.EscapeDataString(options.ClientSecret!)}")));

        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            LogExchangeFailed(logger, audience, (int)response.StatusCode, body);
            throw new PortalException(ErrorCodes.DownstreamUnavailable, "The portal could not sign you in to this system.",
                System.Net.HttpStatusCode.BadGateway);
        }

        PortalTelemetry.GatewayTokenExchanges.Add(1, new KeyValuePair<string, object?>("audience", audience));
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("access_token").GetString()!;
    }

    private static string TokenFingerprint(string token) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)))[..16];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Token exchange for audience {Audience} failed with {StatusCode}: {Body}")]
    private static partial void LogExchangeFailed(ILogger logger, string audience, int statusCode, string body);
}

internal static class PortalAuthSchemesForGateway
{
    public const string Oidc = OpenIdConnectDefaults.AuthenticationScheme;
}
