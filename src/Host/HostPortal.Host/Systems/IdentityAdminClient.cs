using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Host.Gateway;

namespace HostPortal.Host.Systems;

/// <summary>
/// Calls the identity server's admin API for the signed-in admin. The admin's portal token is exchanged for one whose
/// audience is only that API (like any system behind the gateway), so the identity server checks the admin role itself
/// and records the admin as the one who made each change.
/// </summary>
public sealed class IdentityAdminClient(IHttpClientFactory httpClientFactory, SystemTokenService tokens, IConfiguration configuration)
{
    public const string HttpClientName = "identity-admin";
    private const string TokenCacheId = "identity-admin";

    /// <summary>Sends the call and hands back the identity server's answer (status and JSON body) unchanged.</summary>
    public async Task<IResult> SendAsync(HttpContext context, HttpMethod method, string pathAndQuery, object? body = null)
    {
        var authority = configuration["Identity:Authority"];
        if (!Uri.TryCreate(authority?.TrimEnd('/') + "/", UriKind.Absolute, out var baseAddress))
            throw new PortalException(ErrorCodes.DownstreamUnavailable, "The identity server's address is not configured.",
                HttpStatusCode.ServiceUnavailable);

        var token = await tokens.GetTokenAsync(context, TokenCacheId, PortalScopes.IdentityAdminResource, PortalScopes.IdentityAdminApi);
        using var request = new HttpRequestMessage(method, new Uri(baseAddress, pathAndQuery.TrimStart('/')));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        using var client = httpClientFactory.CreateClient(HttpClientName);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, context.RequestAborted);
        }
        catch (HttpRequestException exception)
        {
            throw new PortalException(ErrorCodes.DownstreamUnavailable, "The identity server could not be reached.",
                HttpStatusCode.BadGateway, exception);
        }

        using (response)
        {
            if ((int)response.StatusCode >= 500)
                throw new PortalException(ErrorCodes.DownstreamUnavailable, "The identity server could not complete the change.",
                    HttpStatusCode.BadGateway);
            var content = await response.Content.ReadAsStringAsync(context.RequestAborted);
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
            return Results.Content(content, contentType, statusCode: (int)response.StatusCode);
        }
    }

    public static string Segment(string value) => Uri.EscapeDataString(value);
}
