using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HostPortal.Audit.Outbox;
using HostPortal.Host.AuditStore;
using HostPortal.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPortal.IntegrationTests;

/// <summary>
/// The admin pages: the identity server's account admin API, and the host portal's admin API in front of it, which
/// reaches the identity server with the admin's own exchanged token. Dave is a portal admin through the directory;
/// Erin is not. Dan is a demo user the tests switch off, so no other test uses him.
/// </summary>
[Collection(PortalCollection.Name)]
public sealed class AdminTests(PortalFixture portal)
{
    private async Task<HttpClient> IdentityAdminAsync(string userName, string password)
    {
        var tokens = await portal.SignInAsync(userName, password);
        var exchanged = await portal.ExchangeAsync(tokens.GetProperty("access_token").GetString()!, "identity-admin", "identity-admin.api");
        var client = portal.IdentityClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", exchanged.GetProperty("access_token").GetString());
        return client;
    }

    private async Task<string> AccountIdAsync(string userName)
    {
        using var scope = portal.Identity.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Accounts
            .Where(a => a.UserName == userName).Select(a => a.Id).SingleAsync();
    }

    [Fact]
    public async Task Only_portal_admins_with_a_token_for_it_reach_the_account_admin_API()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await portal.IdentityClient().GetAsync("/api/admin/accounts")).StatusCode);

        // The portal's own token is meant for the host portal, not for this API.
        var dave = await portal.SignInAsync("dave", "Directory1!");
        var portalToken = portal.IdentityClient();
        portalToken.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", dave.GetProperty("access_token").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await portalToken.GetAsync("/api/admin/accounts")).StatusCode);

        var erin = await IdentityAdminAsync("erin", "Directory1!");
        Assert.Equal(HttpStatusCode.Forbidden, (await erin.GetAsync("/api/admin/accounts")).StatusCode);

        var admin = await IdentityAdminAsync("dave", "Directory1!");
        var page = await admin.GetFromJsonAsync<JsonElement>("/api/admin/accounts?q=director");
        var found = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("dave", found.GetProperty("userName").GetString());
        Assert.Contains("portal-admin", found.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task An_admin_gives_roles_and_switches_an_account_off()
    {
        var dan = await portal.SignInAsync("dan");
        var danId = await AccountIdAsync("dan");
        var admin = await IdentityAdminAsync("dave", "Directory1!");

        var changed = await admin.PutAsJsonAsync($"/api/admin/accounts/{danId}/access", new { isActive = true, grantedRoles = new[] { "system-b-user" } });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(["system-a-user", "system-b-user"],
            (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("roles").EnumerateArray().Select(r => r.GetString()));

        // Dan's next token carries the given role.
        var refreshed = await portal.TokenRequestAsync(new()
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = dan.GetProperty("refresh_token").GetString()!,
        }, "host-portal", PortalFixture.PortalClientSecret);
        var claims = PortalFixture.Claims(refreshed.GetProperty("access_token").GetString()!);
        Assert.Contains("system-b-user", claims.GetProperty("role").EnumerateArray().Select(r => r.GetString()));

        var invalid = await admin.PutAsJsonAsync($"/api/admin/accounts/{danId}/access", new { isActive = true, grantedRoles = new[] { "Root" } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        // Switched off: the refresh token stops working and the password no longer signs in.
        var off = await admin.PutAsJsonAsync($"/api/admin/accounts/{danId}/access", new { isActive = false, grantedRoles = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var refused = await portal.TokenRequestAsync(new()
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshed.GetProperty("refresh_token").GetString()!,
        }, "host-portal", PortalFixture.PortalClientSecret, expectSuccess: false);
        Assert.Equal("invalid_grant", refused.GetProperty("error").GetString());

        var client = portal.IdentityClient();
        var page = await client.GetStringAsync("/account/login");
        var login = await client.PostAsync("/account/login", PortalFixture.Form(page, new() { ["UserName"] = "dan", ["Password"] = "Passw0rd!" }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode); // the login page again, not a redirect onwards

        // The audit records name Dave as the one who made each change.
        using var scope = portal.Identity.Services.CreateScope();
        var payloads = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<AuditOutboxMessage>()
            .Select(m => m.Payload).ToListAsync();
        var changes = payloads.Select(p => JsonDocument.Parse(p).RootElement)
            .Where(e => e.GetProperty("action").GetString() == "account.access_changed" && e.GetProperty("resourceId").GetString() == danId)
            .ToList();
        Assert.Equal(2, changes.Count);
        Assert.All(changes, e => Assert.Equal("Dave Director", e.GetProperty("actorName").GetString()));
    }

    [Fact]
    public async Task An_admin_cannot_switch_off_their_own_account()
    {
        var admin = await IdentityAdminAsync("dave", "Directory1!");
        var self = await admin.PutAsJsonAsync($"/api/admin/accounts/{await AccountIdAsync("dave")}/access",
            new { isActive = false, grantedRoles = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
    }

    [Fact]
    public async Task Through_the_host_an_admin_changes_a_system_and_the_menu_and_gateway_follow()
    {
        var dave = portal.HostClient(await portal.SignInAsync("dave", "Directory1!"));
        var erin = portal.HostClient(await portal.SignInAsync("erin", "Directory1!"));

        Assert.Equal(HttpStatusCode.Forbidden, (await erin.GetAsync("/api/admin/systems")).StatusCode);
        var systems = await dave.GetFromJsonAsync<JsonElement>("/api/admin/systems");
        var systemC = systems.EnumerateArray().Single(s => s.GetProperty("id").GetString() == "system-c");
        Assert.True(systemC.GetProperty("connection").GetProperty("secretConfigured").GetBoolean());
        Assert.DoesNotContain("integration-api-key", systems.ToString(), StringComparison.Ordinal);

        Assert.Contains(await Menu(dave), id => id == "system-a");
        var update = new { name = "Orders", description = "Orders and deliveries", icon = "orders", requiredRole = "system-a-user", enabled = false, sortOrder = 1 };

        // A change needs the X-CSRF header the shell sends.
        var withoutCsrf = portal.HostClient(await portal.SignInAsync("dave", "Directory1!"), csrf: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await withoutCsrf.PutAsJsonAsync("/api/admin/systems/system-a", update)).StatusCode);

        var off = await dave.PutAsJsonAsync("/api/admin/systems/system-a", update);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.DoesNotContain(await Menu(dave), id => id == "system-a");
        Assert.Equal(HttpStatusCode.Forbidden, (await dave.GetAsync("/systems/system-a/api/orders")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await dave.DeleteAsync("/api/admin/systems/system-a/settings")).StatusCode);
        Assert.Contains(await Menu(dave), id => id == "system-a");

        // Open to anyone signed in: Erin has no system-c role but now sees it, first in the menu.
        Assert.DoesNotContain(await Menu(erin), id => id == "system-c");
        var open = new { name = "System C", description = "Keys", icon = "key", requiredRole = (string?)null, enabled = true, sortOrder = -1 };
        Assert.Equal(HttpStatusCode.OK, (await dave.PutAsJsonAsync("/api/admin/systems/system-c", open)).StatusCode);
        Assert.Equal("system-c", (await Menu(erin))[0]);

        var reset = await dave.DeleteAsync("/api/admin/systems/system-c/settings");
        Assert.False((await reset.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("customized").GetBoolean());
        Assert.DoesNotContain(await Menu(erin), id => id == "system-c");

        var invalid = await dave.PutAsJsonAsync("/api/admin/systems/system-a", update with { icon = "<img>" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var scope = portal.Host.Services.CreateScope();
        var actions = (await scope.ServiceProvider.GetRequiredService<PortalDbContext>().Set<AuditOutboxMessage>().Select(m => m.Payload).ToListAsync())
            .Select(p => JsonDocument.Parse(p).RootElement)
            .Where(e => e.GetProperty("resourceType").GetString() == "system")
            .Select(e => $"{e.GetProperty("action").GetString()} {e.GetProperty("resourceId").GetString()}").ToList();
        Assert.Equal(["system.settings_changed system-a", "system.settings_reset system-a",
            "system.settings_changed system-c", "system.settings_reset system-c"], actions);

        var roles = await dave.GetFromJsonAsync<string[]>("/api/admin/roles");
        Assert.Contains("auditor", roles!);
        Assert.Contains("portal-admin", roles!);
    }

    [Fact]
    public async Task Through_the_host_an_admin_manages_accounts_with_their_own_token()
    {
        var dave = portal.HostClient(await portal.SignInAsync("dave", "Directory1!"));
        var erin = portal.HostClient(await portal.SignInAsync("erin", "Directory1!"));
        Assert.Equal(HttpStatusCode.Forbidden, (await erin.GetAsync("/api/admin/accounts")).StatusCode);

        var page = await dave.GetFromJsonAsync<JsonElement>("/api/admin/accounts?q=erin");
        // Erin's directory sign-in (another test may have moved an older one to a partner-only account).
        var erinId = page.GetProperty("items").EnumerateArray()
            .Single(a => a.GetProperty("providers").EnumerateArray().Any(p => p.GetString() == "ldap"))
            .GetProperty("id").GetString()!;

        var given = await dave.PutAsJsonAsync($"/api/admin/accounts/{erinId}/access", new { isActive = true, grantedRoles = new[] { "auditor" } });
        Assert.Equal(HttpStatusCode.OK, given.StatusCode);
        Assert.Equal(["auditor"], (await given.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("grantedRoles").EnumerateArray().Select(r => r.GetString()));

        // Problems from the identity server reach the admin page as they are.
        var self = await dave.PutAsJsonAsync($"/api/admin/accounts/{await AccountIdAsync("dave")}/access", new { isActive = false });
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
        var missing = await dave.DeleteAsync($"/api/admin/accounts/{erinId}/logins?provider=nope&key=a%2Fb");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var back = await dave.PutAsJsonAsync($"/api/admin/accounts/{erinId}/access", new { isActive = true, grantedRoles = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
    }

    private static async Task<List<string>> Menu(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<JsonElement>("/api/manifest")).GetProperty("systems").EnumerateArray().Select(s => s.GetProperty("id").GetString()!)];
}
