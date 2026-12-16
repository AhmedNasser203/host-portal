using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace HostPortal.IntegrationTests;

/// <summary>
/// The demo "Leave requests" system with the real identity server: each user signs in, the token is exchanged for
/// one meant only for this system (as the gateway does), and the system's rules are checked through its API.
/// </summary>
[Collection(PortalCollection.Name)]
public sealed class LeaveRequestsTests(PortalFixture portal)
{
    private async Task<HttpClient> SignedIn(string user)
    {
        var portalToken = (await portal.SignInAsync(user)).GetProperty("access_token").GetString()!;
        var systemToken = (await portal.ExchangeAsync(portalToken, "leave-requests", "leave-requests.api")).GetProperty("access_token").GetString()!;
        var client = portal.LeaveRequests.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", systemToken);
        return client;
    }

    /// <summary>A Sunday at least a few weeks ahead, so Sunday to Thursday is five working days.</summary>
    private static DateOnly FutureSunday(int weeksAhead)
    {
        var day = DateOnly.FromDateTime(DateTime.Today).AddDays(7 * weeksAhead);
        while (day.DayOfWeek != DayOfWeek.Sunday) day = day.AddDays(1);
        return day;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static Task<HttpResponseMessage> Submit(HttpClient client, string type, DateOnly from, DateOnly to, string reason) =>
        client.PostAsJsonAsync("/api/requests", new { type, from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd"), reason });

    [Fact]
    public async Task A_request_is_submitted_approved_and_the_employee_is_notified()
    {
        var bob = await SignedIn("bob");
        var alice = await SignedIn("alice");
        var from = FutureSunday(6);

        var me = await Json(await bob.GetAsync("/api/me"));
        Assert.False(me.GetProperty("isApprover").GetBoolean());
        Assert.Equal("Bob Builder", me.GetProperty("userName").GetString());

        var created = await Submit(bob, "Annual", from, from.AddDays(4), "Family trip");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var request = await Json(created);
        Assert.Equal(5, request.GetProperty("days").GetInt32());
        var id = request.GetProperty("id").GetString();

        var pending = await Json(await alice.GetAsync("/api/approvals/pending"));
        Assert.Contains(pending.GetProperty("items").EnumerateArray(), r => r.GetProperty("id").GetString() == id);

        var approved = await alice.PostAsJsonAsync($"/api/approvals/{id}/approve", new { note = "Enjoy" });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal("Approved", (await Json(approved)).GetProperty("status").GetString());

        var history = await Json(await bob.GetAsync("/api/requests/mine"));
        var decided = history.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);
        Assert.Equal("Approved", decided.GetProperty("status").GetString());
        Assert.Equal("Alice Admin", decided.GetProperty("decidedBy").GetString());
        Assert.Contains(portal.LeaveNotifications, n => n.UserId == "user-bob" && n.Title == "Leave request approved");

        var cancel = await bob.PostAsync($"/api/requests/{id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
        Assert.Equal("LEAVE.NOT_PENDING", (await Json(cancel)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Invalid_and_overlapping_requests_are_refused_with_clear_errors()
    {
        var bob = await SignedIn("bob");
        var from = FutureSunday(12);

        var invalid = await bob.PostAsJsonAsync("/api/requests", new { type = "Annual", reason = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var problem = await Json(invalid);
        Assert.Equal("LEAVE.INVALID", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("from", out _));

        Assert.Equal(HttpStatusCode.Created, (await Submit(bob, "Annual", from, from.AddDays(1), "Short break")).StatusCode);
        var overlap = await Submit(bob, "Annual", from.AddDays(1), from.AddDays(2), "Again");
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal("LEAVE.OVERLAPS", (await Json(overlap)).GetProperty("code").GetString());

        var tooLong = await Submit(bob, "Annual", FutureSunday(20), FutureSunday(20).AddDays(29), "Long trip");
        Assert.Equal(HttpStatusCode.Conflict, tooLong.StatusCode);
        Assert.Equal("LEAVE.NOT_ENOUGH_BALANCE", (await Json(tooLong)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Only_approvers_decide_and_never_on_their_own_requests()
    {
        var bob = await SignedIn("bob");
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/approvals/pending")).StatusCode);

        var alice = await SignedIn("alice");
        var own = await Json(await Submit(alice, "Sick", FutureSunday(30), FutureSunday(30), "Flu"));
        var self = await alice.PostAsJsonAsync($"/api/approvals/{own.GetProperty("id").GetString()}/approve", new { });
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        Assert.Equal("LEAVE.SELF_APPROVAL", (await Json(self)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_system_refuses_the_portal_token_and_users_without_the_role()
    {
        var portalToken = (await portal.SignInAsync("bob")).GetProperty("access_token").GetString()!;
        var withPortalToken = portal.LeaveRequests.CreateClient();
        withPortalToken.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", portalToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await withPortalToken.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await portal.LeaveRequests.CreateClient().GetAsync("/api/me")).StatusCode);

        var carol = await SignedIn("carol");
        Assert.Equal(HttpStatusCode.Forbidden, (await carol.GetAsync("/api/me")).StatusCode);
    }
}
