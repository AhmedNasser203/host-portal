using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HostPortal.Security.ServiceTokens;

/// <summary>How a system gets a token to call another portal service as itself (OAuth 2.0 client credentials).</summary>
public sealed class ServiceClientOptions
{
    public const string SectionName = "ServiceClient";

    /// <summary>Identity server base address, for example <c>https://localhost:5001</c>.</summary>
    public string Authority { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string Scope { get; set; } = "portal.internal";

    public string TokenEndpoint => Authority.TrimEnd('/') + "/connect/token";
}

/// <summary>Gets and caches a client credentials token, and renews it a minute before it expires.</summary>
public sealed partial class ServiceTokenProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<ServiceClientOptions> options,
    TimeProvider timeProvider,
    ILogger<ServiceTokenProvider> logger)
{
    public const string HttpClientName = "portal-service-token";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_token is not null && timeProvider.GetUtcNow() < _expiresAt)
            return _token;

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_token is not null && timeProvider.GetUtcNow() < _expiresAt)
                return _token;

            var settings = options.Value;
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.PostAsync(settings.TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.ClientId,
                ["client_secret"] = settings.ClientSecret,
                ["scope"] = settings.Scope,
            }), cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                LogTokenFailure(logger, settings.ClientId, (int)response.StatusCode, body);
                throw new HttpRequestException($"Could not get a service token for '{settings.ClientId}' ({(int)response.StatusCode}).");
            }

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
                ?? throw new HttpRequestException("The token endpoint returned an empty response.");

            _token = token.AccessToken;
            _expiresAt = timeProvider.GetUtcNow().AddSeconds(Math.Max(0, token.ExpiresIn - 60));
            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    [LoggerMessage(Level = LogLevel.Error, Message = "Service token request for {ClientId} failed with {StatusCode}: {Body}")]
    private static partial void LogTokenFailure(ILogger logger, string clientId, int statusCode, string body);
}

/// <summary>Adds the service's own bearer token to an outgoing call.</summary>
public sealed class ServiceTokenHandler(ServiceTokenProvider tokenProvider) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await tokenProvider.GetTokenAsync(cancellationToken);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(request, cancellationToken);
    }
}
