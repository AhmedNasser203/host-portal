using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace HostPortal.IntegrationTests;

[Collection(PortalCollection.Name)]
public sealed class SingleSignOnTests(PortalFixture portal)
{
    private static string Audiences(JsonElement claims) => claims.GetProperty("aud").ValueKind == JsonValueKind.Array
        ? string.Join(' ', claims.GetProperty("aud").EnumerateArray().Select(a => a.GetString()))
        : claims.GetProperty("aud").GetString()!;

    [Fact]
    public async Task Discovery_advertises_code_flow_and_token_exchange()
    {
        var discovery = JsonDocument.Parse(await portal.IdentityClient().GetStringAsync("/.well-known/openid-configuration")).RootElement;

        var grants = discovery.GetProperty("grant_types_supported").EnumerateArray().Select(g => g.GetString()).ToList();
        Assert.Contains("authorization_code", grants);
        Assert.Contains("urn:ietf:params:oauth:grant-type:token-exchange", grants);
        Assert.Contains("S256", discovery.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(m => m.GetString()));
    }

    [Fact]
    public async Task A_user_signs_in_and_gets_a_portal_token_with_their_roles()
    {
        var tokens = await portal.SignInAsync("alice");

        var claims = PortalFixture.Claims(tokens.GetProperty("access_token").GetString()!);
        Assert.Equal("user-alice", claims.GetProperty("sub").GetString());
        Assert.Contains("host-portal", Audiences(claims));
        Assert.True(tokens.TryGetProperty("refresh_token", out _));
        Assert.True(tokens.TryGetProperty("id_token", out _));
    }

    [Fact]
    public async Task A_wrong_password_does_not_sign_in()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => portal.SignInAsync("alice", "wrong"));
    }

    [Fact]
    public async Task System_a_accepts_the_exchanged_token_and_rejects_the_portal_token()
    {
        var portalToken = (await portal.SignInAsync("alice")).GetProperty("access_token").GetString()!;
        var systemToken = (await portal.ExchangeForSystemAAsync(portalToken)).GetProperty("access_token").GetString()!;

        var claims = PortalFixture.Claims(systemToken);
        Assert.Equal("system-a", Audiences(claims));
        Assert.Equal("user-alice", claims.GetProperty("sub").GetString());

        var systemA = portal.SystemA.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await GetOrders(systemA, systemToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetOrders(systemA, portalToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetOrders(systemA, null));
    }

    [Fact]
    public async Task A_user_without_the_role_is_forbidden_in_system_a()
    {
        var portalToken = (await portal.SignInAsync("carol")).GetProperty("access_token").GetString()!;
        var systemToken = (await portal.ExchangeForSystemAAsync(portalToken)).GetProperty("access_token").GetString()!;

        Assert.Equal(HttpStatusCode.Forbidden, await GetOrders(portal.SystemA.CreateClient(), systemToken));
    }

    [Fact]
    public async Task Service_clients_get_an_internal_token_but_cannot_exchange_user_tokens()
    {
        var service = await portal.TokenRequestAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["scope"] = "portal.internal",
        }, "system-a-service", PortalFixture.ServiceSecret);
        var claims = PortalFixture.Claims(service.GetProperty("access_token").GetString()!);
        Assert.Contains("portal.internal", claims.GetProperty("scope").GetString());

        var portalToken = (await portal.SignInAsync("alice")).GetProperty("access_token").GetString()!;
        var refused = await portal.TokenRequestAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
            ["subject_token"] = portalToken,
            ["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["audience"] = "system-a",
        }, "system-a-service", PortalFixture.ServiceSecret, expectSuccess: false);
        Assert.True(refused.TryGetProperty("error", out _));
    }

    private static async Task<HttpStatusCode> GetOrders(HttpClient client, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/orders?page=1&pageSize=5");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await client.SendAsync(request)).StatusCode;
    }
}
