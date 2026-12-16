using System.Net;
using System.Text.Json;
using HostPortal.Audit.Outbox;
using HostPortal.Identity.Data;
using HostPortal.Identity.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPortal.IntegrationTests;

/// <summary>
/// Signing in with the company directory and with outside OpenID Connect providers, and linking them to one portal
/// account. The outside providers are real OIDC servers (tools/HostPortal.MockOidc) running in memory.
/// </summary>
[Collection(PortalCollection.Name)]
public sealed class CompanySignInTests(PortalFixture portal)
{
    private static string[] Roles(JsonElement claims) => claims.TryGetProperty("role", out var roles)
        ? roles.ValueKind == JsonValueKind.Array ? [.. roles.EnumerateArray().Select(r => r.GetString()!)] : [roles.GetString()!]
        : [];

    private static JsonElement AccessClaims(JsonElement tokens) => PortalFixture.Claims(tokens.GetProperty("access_token").GetString()!);

    [Fact]
    public async Task Staff_sign_in_with_the_directory_and_get_roles_from_their_groups()
    {
        var first = AccessClaims(await portal.SignInAsync("dave", "Directory1!"));
        var again = AccessClaims(await portal.SignInAsync("dave", "Directory1!"));

        Assert.Equal(first.GetProperty("sub").GetString(), again.GetProperty("sub").GetString());
        Assert.Equal("Dave Director", first.GetProperty("name").GetString());
        Assert.Equal(["leave-requests-user", "portal-admin", "system-a-user"], Roles(first).Order());
    }

    [Fact]
    public async Task A_wrong_directory_password_or_a_directory_outage_does_not_sign_in()
    {
        var client = portal.IdentityClient();
        var loginUrl = "/account/login";
        var page = await client.GetStringAsync(loginUrl);

        var wrong = await client.PostAsync(loginUrl, PortalFixture.Form(page, new() { ["UserName"] = "dave", ["Password"] = "nope" }));
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("is not right", await wrong.Content.ReadAsStringAsync());

        var down = await client.PostAsync(loginUrl, PortalFixture.Form(page, new() { ["UserName"] = "offline", ["Password"] = "x" }));
        Assert.Contains("can&#x27;t be reached", await down.Content.ReadAsStringAsync());

        // An empty password would be an anonymous LDAP bind; it never reaches the directory.
        var empty = await client.PostAsync(loginUrl, PortalFixture.Form(page, new() { ["UserName"] = "dave", ["Password"] = "" }));
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
    }

    [Fact]
    public async Task A_partner_continues_as_a_new_user_and_keeps_the_same_account_next_time()
    {
        var first = AccessClaims(await PartnerSignInAsync("pat-1", onLinkPage: "Create"));
        var second = AccessClaims(await PartnerSignInAsync("pat-1", onLinkPage: null));

        var subject = first.GetProperty("sub").GetString();
        Assert.True(Guid.TryParse(subject, out _));
        Assert.Equal(subject, second.GetProperty("sub").GetString());
        Assert.Equal("Pat Partner", first.GetProperty("name").GetString());
        Assert.Equal(["system-a-user"], Roles(first)); // from the provider's "partner" role
    }

    [Fact]
    public async Task A_partner_links_an_existing_account_by_signing_in_to_it()
    {
        await portal.SignInAsync("bob"); // bob's account exists

        var tokens = await PartnerSignInAsync("sam-1", onLinkPage: "Link", userName: "bob");
        var claims = AccessClaims(tokens);
        Assert.Equal("user-bob", claims.GetProperty("sub").GetString());
        Assert.Contains("leave-requests-user", Roles(claims)); // bob's own roles stay

        // Next time the outside sign-in goes straight to bob's account.
        Assert.Equal("user-bob", AccessClaims(await PartnerSignInAsync("sam-1", onLinkPage: null)).GetProperty("sub").GetString());
    }

    [Fact]
    public async Task A_provider_trusted_for_verified_emails_links_automatically()
    {
        await portal.SignInAsync("carol");

        var browser = portal.IdentityBrowser();
        var tokens = await portal.SignInAsync(browser, async (client, loginUrl, page) =>
        {
            var toProvider = await client.PostAsync(PortalFixture.Handler(loginUrl, "External"), PortalFixture.Form(page, new() { ["provider"] = "staff-sso" }));
            return await PortalFixture.AtOutsideProviderAsync(client, portal.StaffSso, toProvider, "carol-sso");
        });
        Assert.Equal("user-carol", AccessClaims(tokens).GetProperty("sub").GetString());
    }

    [Fact]
    public async Task People_link_and_remove_sign_ins_on_their_account_page_but_keep_at_least_one()
    {
        var browser = portal.IdentityBrowser();
        await portal.SignInAsync(browser, (client, loginUrl, page) =>
            client.PostAsync(loginUrl, PortalFixture.Form(page, new() { ["UserName"] = "erin", ["Password"] = "Directory1!" })));
        var erin = await AccountAsync("erin");

        var links = await browser.GetStringAsync("/account/links");
        Assert.Contains("Erin Engineer", links);
        Assert.Contains("Company account", links);
        Assert.DoesNotContain(">Remove<", links); // the only way in cannot be removed

        // Link an outside provider from the account page.
        var toProvider = await browser.PostAsync("/account/links?handler=LinkExternal", PortalFixture.Form(links, new() { ["provider"] = "partners" }));
        var back = await PortalFixture.AtOutsideProviderAsync(browser, portal.Partners, toProvider, "lee-1");
        Assert.Equal("/account/links?result=Linked", back.Headers.Location!.OriginalString);
        links = await browser.GetStringAsync(back.Headers.Location);
        Assert.Contains("Linked. You can now sign in either way.", links);
        Assert.Contains("Partner sign-in", links);

        // Lee's outside sign-in now opens Erin's account.
        Assert.Equal(erin.Id, AccessClaims(await PartnerSignInAsync("lee-1", onLinkPage: null)).GetProperty("sub").GetString());

        // Remove the directory sign-in; the outside one is then the last and stays.
        var removed = await browser.PostAsync("/account/links?handler=Unlink",
            PortalFixture.Form(links, new() { ["provider"] = "ldap", ["providerKey"] = erin.Logins.Single(l => l.Provider == "ldap").ProviderKey }));
        Assert.EndsWith("result=Unlinked", removed.Headers.Location!.OriginalString);
        var last = await browser.PostAsync("/account/links?handler=Unlink",
            PortalFixture.Form(links, new() { ["provider"] = "partners", ["providerKey"] = "lee-1" }));
        Assert.EndsWith("result=LastSignIn", last.Headers.Location!.OriginalString);
        Assert.Contains("This is your only way to sign in, so it stays.", await browser.GetStringAsync(last.Headers.Location));

        var actions = await AuditActionsAsync(erin.Id);
        Assert.Contains("account.created", actions);
        Assert.Contains("account.linked", actions);
        Assert.Contains("account.unlinked", actions);
    }

    [Fact]
    public async Task The_account_page_needs_a_signed_in_person()
    {
        var response = await portal.IdentityBrowser().GetAsync("/account/links");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/account/login", response.Headers.Location!.OriginalString);
    }

    private async Task<PortalAccount> AccountAsync(string userName)
    {
        using var scope = portal.Identity.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        return await db.Accounts.Include(a => a.Logins).SingleAsync(a => a.UserName == userName);
    }

    private async Task<List<string>> AuditActionsAsync(string accountId)
    {
        using var scope = portal.Identity.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var payloads = await db.Set<AuditOutboxMessage>().Select(m => m.Payload).ToListAsync();
        return [.. payloads.Select(p => JsonDocument.Parse(p).RootElement)
            .Where(e => e.TryGetProperty("resourceId", out var id) && id.GetString() == accountId)
            .Select(e => e.GetProperty("action").GetString()!)];
    }

    private Task<JsonElement> PartnerSignInAsync(string mockUser, string? onLinkPage, string userName = "")
    {
        var browser = portal.IdentityBrowser();
        return portal.SignInAsync(browser, async (client, loginUrl, page) =>
        {
            var toProvider = await client.PostAsync(PortalFixture.Handler(loginUrl, "External"), PortalFixture.Form(page, new() { ["provider"] = "partners" }));
            Assert.True(toProvider.StatusCode == HttpStatusCode.Redirect, await toProvider.Content.ReadAsStringAsync());
            var back = await PortalFixture.AtOutsideProviderAsync(client, portal.Partners, toProvider, mockUser);
            if (onLinkPage is null)
                return back;

            Assert.Equal("/account/link", back.Headers.Location!.OriginalString);
            var linkPage = await client.GetStringAsync("/account/link");
            Assert.Contains("First time here?", linkPage);
            return await client.PostAsync($"/account/link?handler={onLinkPage}", PortalFixture.Form(linkPage, onLinkPage == "Link"
                ? new() { ["UserName"] = userName, ["Password"] = "Passw0rd!" }
                : new()));
        });
    }
}
