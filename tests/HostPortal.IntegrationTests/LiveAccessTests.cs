using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using HostPortal.Common.Security;
using HostPortal.Host.Auth;
using HostPortal.Identity.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HostPortal.IntegrationTests;

/// <summary>
/// An admin's change to someone's access reaches their open portal session: new roles apply on their next request
/// without signing in again, and switching the account off signs them out at once. Gina is a demo user only these
/// tests use, because they change her roles and switch her account off.
/// </summary>
[Collection(PortalCollection.Name)]
public sealed class LiveAccessTests(PortalFixture portal)
{
    [Fact]
    public async Task An_admins_change_reaches_an_open_session_without_signing_in_again()
    {
        var ginaTokens = await portal.SignInAsync("gina");
        var gina = new Browser(portal, SessionCookie(ginaTokens), ginaTokens);
        Assert.Equal(["system-a-user"], await gina.RolesAsync());

        var dave = portal.HostClient(await portal.SignInAsync("dave", "Directory1!"));
        var ginaId = await AccountIdAsync("gina");

        // A new role applies on Gina's next request, and her renewed cookie keeps it.
        var given = await dave.PutAsJsonAsync($"/api/admin/accounts/{ginaId}/access", new { isActive = true, grantedRoles = new[] { "auditor" } });
        Assert.Equal(HttpStatusCode.OK, given.StatusCode);
        Assert.Equal(["auditor", "system-a-user"], await gina.RolesAsync());
        Assert.True(gina.CookieRenewed);
        Assert.Equal(["auditor", "system-a-user"], await gina.RolesAsync());

        // When the shell is told of a change, it asks the session to read its roles right away.
        var more = await dave.PutAsJsonAsync($"/api/admin/accounts/{ginaId}/access", new { isActive = true, grantedRoles = new[] { "auditor", "system-c-user" } });
        Assert.Equal(HttpStatusCode.OK, more.StatusCode);
        var refreshed = await gina.SendAsync(HttpMethod.Post, "/api/session/refresh", csrf: true);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var user = await refreshed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["auditor", "system-a-user", "system-c-user"], user.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).Order());
        Assert.Equal(["auditor", "system-a-user", "system-c-user"], await gina.RolesAsync());

        // The refresh is a change, so it needs the shell's X-CSRF header.
        Assert.Equal(HttpStatusCode.Forbidden, (await gina.SendAsync(HttpMethod.Post, "/api/session/refresh", csrf: false)).StatusCode);

        // Switching the account off ends the session on its next request, and the cookie is removed.
        var off = await dave.PutAsJsonAsync($"/api/admin/accounts/{ginaId}/access", new { isActive = false, grantedRoles = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await gina.SendAsync(HttpMethod.Get, CookieSessionProbe.Path, csrf: false)).StatusCode);
        Assert.False(gina.HasSession);
    }

    [Fact]
    public async Task Refreshing_the_tokens_reads_the_account_again_even_when_this_host_heard_of_no_change()
    {
        var tokens = await portal.SignInAsync("hana");
        var hana = new Browser(portal, SessionCookie(tokens, refreshNow: true), tokens);

        // An admin changes Hana's roles straight in the identity server, so the host is not told.
        var admin = await portal.SignInAsync("dave", "Directory1!");
        var exchanged = await portal.ExchangeAsync(admin.GetProperty("access_token").GetString()!, "identity-admin", "identity-admin.api");
        var identity = portal.IdentityClient();
        identity.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", exchanged.GetProperty("access_token").GetString());
        var given = await identity.PutAsJsonAsync($"/api/admin/accounts/{await AccountIdAsync("hana")}/access",
            new { isActive = true, grantedRoles = new[] { "auditor" } });
        Assert.Equal(HttpStatusCode.OK, given.StatusCode);

        // The access token is about to run out, so the host refreshes it, and with it reads the roles again.
        Assert.Equal(["auditor", "system-a-user"], await hana.RolesAsync());
        Assert.True(hana.CookieRenewed);
    }

    [Fact]
    public async Task A_session_with_no_change_is_not_read_again()
    {
        var bobTokens = await portal.SignInAsync("bob");
        var bob = new Browser(portal, SessionCookie(bobTokens), bobTokens);
        Assert.Equal(["leave-requests-user"], await bob.RolesAsync());
        Assert.False(bob.CookieRenewed);
    }

    private async Task<string> AccountIdAsync(string userName)
    {
        using var scope = portal.Identity.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Accounts
            .Where(a => a.UserName == userName).Select(a => a.Id).SingleAsync();
    }

    /// <summary>The portal cookie the host would write after this sign-in: the user's claims and the access token.</summary>
    private string SessionCookie(JsonElement tokens, bool refreshNow = false)
    {
        var accessToken = tokens.GetProperty("access_token").GetString()!;
        var claims = PortalFixture.Claims(accessToken);
        var identity = new ClaimsIdentity("AuthenticationTypes.Federation", PortalClaimTypes.Name, PortalClaimTypes.Role);
        identity.AddClaim(new Claim(PortalClaimTypes.Subject, claims.GetProperty("sub").GetString()!));
        identity.AddClaim(new Claim(PortalClaimTypes.Name, claims.GetProperty("name").GetString()!));
        if (claims.TryGetProperty("role", out var roles))
            foreach (var role in roles.ValueKind == JsonValueKind.Array ? roles.EnumerateArray().Select(r => r.GetString()!) : [roles.GetString()!])
                identity.AddClaim(new Claim(PortalClaimTypes.Role, role));

        var now = DateTimeOffset.UtcNow;
        var properties = new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = now.AddHours(8) };
        // With a refresh token and an access token about to run out, the host refreshes on the next request.
        properties.StoreTokens(refreshNow
            ? [
                new AuthenticationToken { Name = "access_token", Value = accessToken },
                new AuthenticationToken { Name = "refresh_token", Value = tokens.GetProperty("refresh_token").GetString()! },
                new AuthenticationToken { Name = "expires_at", Value = now.AddSeconds(30).ToString("o") },
            ]
            : [
                new AuthenticationToken { Name = "access_token", Value = accessToken },
                new AuthenticationToken { Name = "expires_at", Value = now.AddHours(1).ToString("o") },
            ]);
        portal.Host.Services.GetRequiredService<SessionAccessRefresher>().Stamp(properties);

        var format = portal.Host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat;
        return format.Protect(new AuthenticationTicket(new ClaimsPrincipal(identity), properties, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>
    /// Keeps the session cookie as a browser would, following what the host sets and removes. In these tests the
    /// host's API is reached with <see cref="TestSignIn"/>, so requests carry that too; the cookie session is what the
    /// refresh endpoint and the probe page read.
    /// </summary>
    private sealed class Browser(PortalFixture portal, string cookie, JsonElement tokens)
    {
        private readonly Dictionary<string, string> _cookies = new() { ["hp.portal"] = cookie };

        public bool CookieRenewed { get; private set; }
        public bool HasSession => _cookies.ContainsKey("hp.portal");

        public async Task<string[]> RolesAsync()
        {
            var response = await SendAsync(HttpMethod.Get, CookieSessionProbe.Path, csrf: false);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray();
        }

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, bool csrf)
        {
            using var client = portal.Host.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = false,
            });
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
            request.Headers.Add(TestSignIn.Header, tokens.GetProperty("access_token").GetString());
            if (csrf)
                request.Headers.Add("X-CSRF", "1");
            var response = await client.SendAsync(request);

            CookieRenewed = false;
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var header in setCookies)
                {
                    var pair = header.Split(';')[0];
                    var name = pair[..pair.IndexOf('=')];
                    var value = pair[(pair.IndexOf('=') + 1)..];
                    if (!name.StartsWith("hp.portal", StringComparison.Ordinal))
                        continue;
                    if (value.Length == 0 || header.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase))
                        _cookies.Remove(name);
                    else
                    {
                        _cookies[name] = value;
                        CookieRenewed = true;
                    }
                }
            }
            return response;
        }
    }
}
