using System.Net;
using System.Net.Http.Json;
using HostPortal.Common.Security;
using HostPortal.Security;
using HostPortal.Security.ApiKeys;
using HostPortal.Security.TrustedHeaders;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace HostPortal.UnitTests;

public class AuthenticationSchemeTests
{
    private const string Secret = "unit-test-secret-0123456789-abcdefghij";

    private static void MapWhoAmI(WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/whoami", (HttpContext http) => new
        {
            sub = http.User.FindFirst(PortalClaimTypes.Subject)?.Value,
            client = http.User.FindFirst(PortalClaimTypes.ClientId)?.Value,
            roles = http.User.FindAll(PortalClaimTypes.Role).Select(c => c.Value).ToArray(),
        }).RequireAuthorization();
    }

    private sealed record WhoAmI(string? Sub, string? Client, string[] Roles);

    // ---- API keys (System C) ----

    private static Task<HttpClient> StartApiKeyAppAsync() => TestApp.StartAsync(
        builder =>
        {
            builder.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName).AddPortalApiKeys(options =>
            {
                options.Clients.Add(new ApiKeyClient { ClientId = "gateway", KeySha256 = ApiKeyAuthenticationHandler.HashKey("gateway-key"), MayActForUsers = true });
                options.Clients.Add(new ApiKeyClient { ClientId = "batch-job", KeySha256 = ApiKeyAuthenticationHandler.HashKey("batch-key") });
            });
            builder.Services.AddAuthorization();
        },
        MapWhoAmI);

    private static HttpRequestMessage ApiKeyRequest(string key, string? actingUser = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/whoami");
        request.Headers.Add(PortalHeaders.ApiKey, key);
        if (actingUser is not null)
        {
            request.Headers.Add(PortalHeaders.UserId, actingUser);
            request.Headers.Add(PortalHeaders.UserRoles, "system-c-user,portal-admin");
        }
        return request;
    }

    [Fact]
    public async Task The_gateway_key_may_act_for_a_user()
    {
        var client = await StartApiKeyAppAsync();

        var who = await (await client.SendAsync(ApiKeyRequest("gateway-key", "user-1"))).Content.ReadFromJsonAsync<WhoAmI>();

        Assert.Equal("user-1", who!.Sub);
        Assert.Equal("gateway", who.Client);
        Assert.Contains("system-c-user", who.Roles);
    }

    [Fact]
    public async Task Other_keys_cannot_claim_to_be_a_user()
    {
        var client = await StartApiKeyAppAsync();

        var who = await (await client.SendAsync(ApiKeyRequest("batch-key", "user-1"))).Content.ReadFromJsonAsync<WhoAmI>();

        Assert.Null(who!.Sub);
        Assert.Empty(who.Roles);
        Assert.Equal("batch-job", who.Client);
    }

    [Fact]
    public async Task Unknown_or_missing_keys_are_refused()
    {
        var client = await StartApiKeyAppAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(ApiKeyRequest("guess", "user-1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/whoami")).StatusCode);
    }

    // ---- Signed headers (System B) ----

    private static Task<HttpClient> StartTrustedHeadersAppAsync() => TestApp.StartAsync(
        builder =>
        {
            builder.Services.AddAuthentication(TrustedHeadersAuthenticationHandler.SchemeName).AddPortalTrustedHeaders(options =>
            {
                options.SystemId = "system-b";
                options.SharedSecret = Secret;
            });
            builder.Services.AddAuthorization();
        },
        MapWhoAmI);

    private static HttpRequestMessage SignedRequest(GatewayIdentity identity, DateTimeOffset timestamp, string? signature = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/whoami");
        request.Headers.Add(PortalHeaders.UserId, identity.UserId);
        request.Headers.Add(PortalHeaders.UserName, TrustedHeadersAuthenticationHandler.Encode(identity.UserName));
        request.Headers.Add(PortalHeaders.UserRoles, string.Join(',', identity.Roles));
        request.Headers.Add(PortalHeaders.Timestamp, timestamp.ToUnixTimeSeconds().ToString());
        request.Headers.Add(PortalHeaders.Signature, signature ?? TrustedHeaderSigner.Sign(identity, timestamp, Secret));
        return request;
    }

    [Fact]
    public async Task Correctly_signed_headers_sign_the_user_in()
    {
        var client = await StartTrustedHeadersAppAsync();
        var identity = new GatewayIdentity("system-b", "user-1", "Ahmed Ali", null, ["system-b-user"]);

        var response = await client.SendAsync(SignedRequest(identity, DateTimeOffset.UtcNow));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("user-1", (await response.Content.ReadFromJsonAsync<WhoAmI>())!.Sub);
    }

    [Fact]
    public async Task Headers_signed_for_another_system_or_role_set_are_refused()
    {
        var client = await StartTrustedHeadersAppAsync();
        var now = DateTimeOffset.UtcNow;
        var forSystemA = new GatewayIdentity("system-a", "user-1", "Ahmed Ali", null, ["system-b-user"]);
        var original = forSystemA with { SystemId = "system-b" };
        var signatureWithFewerRoles = TrustedHeaderSigner.Sign(original, now, Secret);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.SendAsync(SignedRequest(original, now, TrustedHeaderSigner.Sign(forSystemA, now, Secret)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.SendAsync(SignedRequest(original with { Roles = ["system-b-user", "portal-admin"] }, now, signatureWithFewerRoles))).StatusCode);
    }

    [Fact]
    public async Task Replayed_old_headers_are_refused()
    {
        var client = await StartTrustedHeadersAppAsync();
        var identity = new GatewayIdentity("system-b", "user-1", "Ahmed Ali", null, ["system-b-user"]);

        var response = await client.SendAsync(SignedRequest(identity, DateTimeOffset.UtcNow.AddMinutes(-10)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
