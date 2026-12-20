using System.Net;
using System.Text.Json;
using HostPortal.Audit.Outbox;
using HostPortal.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPortal.IntegrationTests;

/// <summary>Too many wrong passwords lock the user name, on the real sign-in page of the identity server.</summary>
[Collection(PortalCollection.Name)]
public sealed class SignInLimitTests(PortalFixture portal)
{
    private const string LoginUrl = "/account/login";

    [Fact]
    public async Task Five_wrong_passwords_lock_the_user_name_even_for_the_right_password_but_not_other_people()
    {
        var client = portal.IdentityClient();
        var page = await client.GetStringAsync(LoginUrl);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var wrong = await PostAsync(client, page, "frank", $"guess-{attempt}");
            Assert.Contains("The user name or password is not right.", wrong);
            Assert.DoesNotContain("locked", wrong);
        }

        var fifth = await PostAsync(client, page, "frank", "guess-5");
        Assert.Contains("this user name is locked for 15 minutes", fifth);

        // Locked: the right password is refused too, whatever the case or spaces around the name.
        foreach (var name in new[] { "frank", "  FRANK " })
        {
            var right = await client.PostAsync(LoginUrl, PortalFixture.Form(page, new() { ["UserName"] = name, ["Password"] = "Passw0rd!" }));
            Assert.Equal(HttpStatusCode.OK, right.StatusCode); // the page again, not a redirect into the portal
            Assert.Contains("Too many wrong passwords for this user name. Please try again in 15 minutes.",
                await right.Content.ReadAsStringAsync());
        }

        // Someone else is not affected.
        await portal.SignInAsync("bob", "Passw0rd!");

        var audit = await AuditAsync();
        Assert.Contains(audit, e => e.Action == "user.locked_out" && e.UserName == "frank");
        Assert.Contains(audit, e => e.Action == "user.sign_in" && e.UserName == "frank" && e.Reason == "locked after too many wrong passwords");
    }

    [Fact]
    public async Task The_right_password_clears_earlier_wrong_ones()
    {
        var client = portal.IdentityClient();
        var page = await client.GetStringAsync(LoginUrl);

        // Four wrong, then right, then four wrong again: never five in a row, so carol is never locked.
        for (var round = 0; round < 2; round++)
        {
            for (var attempt = 1; attempt <= 4; attempt++)
                Assert.DoesNotContain("locked", await PostAsync(client, page, "carol", $"guess-{round}-{attempt}"));
            await portal.SignInAsync("carol", "Passw0rd!");
        }
    }

    private static async Task<string> PostAsync(HttpClient client, string page, string userName, string password)
    {
        var response = await client.PostAsync(LoginUrl, PortalFixture.Form(page, new() { ["UserName"] = userName, ["Password"] = password }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private async Task<List<(string Action, string? UserName, string? Reason)>> AuditAsync()
    {
        using var scope = portal.Identity.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var payloads = await db.Set<AuditOutboxMessage>().Select(m => m.Payload).ToListAsync();
        return [.. payloads.Select(p => JsonDocument.Parse(p).RootElement).Select(e => (
            e.GetProperty("action").GetString()!,
            Data(e, "userName"),
            Data(e, "reason")))];
    }

    private static string? Data(JsonElement e, string name) =>
        e.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var value)
            ? value.GetString()
            : null;
}
