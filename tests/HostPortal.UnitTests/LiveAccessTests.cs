using System.Security.Claims;
using System.Text.Json;
using HostPortal.Common.Security;
using HostPortal.Host.Auth;
using HostPortal.Host.Endpoints;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace HostPortal.UnitTests;

public class LiveAccessTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static (AccessChanges Changes, Clock Clock) NewChanges()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        var clock = new Clock(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));
        return (new AccessChanges(services.BuildServiceProvider().GetRequiredService<HybridCache>(), clock), clock);
    }

    [Fact]
    public async Task An_access_change_is_remembered_per_user()
    {
        var (changes, clock) = NewChanges();
        Assert.Null(await changes.ChangedAtAsync("user-gina"));

        await changes.MarkAsync("user-gina");
        Assert.Equal(clock.Now, await changes.ChangedAtAsync("user-gina"));
        Assert.Null(await changes.ChangedAtAsync("user-bob"));

        clock.Now = clock.Now.AddMinutes(3);
        await changes.MarkAsync("user-gina");
        Assert.Equal(clock.Now, await changes.ChangedAtAsync("user-gina"));
    }

    [Fact]
    public void Userinfo_replaces_name_email_and_roles_and_keeps_the_rest()
    {
        var identity = new ClaimsIdentity("AuthenticationTypes.Federation", PortalClaimTypes.Name, PortalClaimTypes.Role);
        identity.AddClaims([
            new Claim(PortalClaimTypes.Subject, "user-gina"),
            new Claim(PortalClaimTypes.Name, "Gina Old"),
            new Claim(PortalClaimTypes.Role, "system-a-user"),
            new Claim(PortalClaimTypes.Role, "portal-admin"),
            new Claim("sid", "session-1"),
        ]);
        using var userInfo = JsonDocument.Parse("""
            { "sub": "user-gina", "name": "Gina Grant", "preferred_username": "gina", "email": "gina@host-portal.local",
              "role": ["system-a-user", "auditor"] }
            """);

        var updated = SessionAccessRefresher.WithUserInfo(new ClaimsPrincipal(identity), userInfo.RootElement);

        Assert.Equal("Gina Grant", updated.Identity!.Name);
        Assert.Equal("AuthenticationTypes.Federation", updated.Identity.AuthenticationType);
        Assert.True(updated.IsInRole("auditor"));
        Assert.False(updated.IsInRole("portal-admin"));
        Assert.Equal("gina@host-portal.local", updated.FindFirst(PortalClaimTypes.Email)?.Value);
        Assert.Equal("session-1", updated.FindFirst("sid")?.Value);
        Assert.Equal("user-gina", updated.FindFirst(PortalClaimTypes.Subject)?.Value);
    }

    [Fact]
    public void A_single_role_or_none_comes_through_as_userinfo_sends_it()
    {
        var identity = new ClaimsIdentity("Cookies", PortalClaimTypes.Name, PortalClaimTypes.Role);
        identity.AddClaims([new Claim(PortalClaimTypes.Subject, "user-gina"), new Claim(PortalClaimTypes.Role, "auditor")]);

        using var one = JsonDocument.Parse("""{ "sub": "user-gina", "role": "system-c-user" }""");
        Assert.Equal(["system-c-user"], SessionAccessRefresher.WithUserInfo(new ClaimsPrincipal(identity), one.RootElement)
            .FindAll(PortalClaimTypes.Role).Select(c => c.Value));

        using var none = JsonDocument.Parse("""{ "sub": "user-gina" }""");
        Assert.Empty(SessionAccessRefresher.WithUserInfo(new ClaimsPrincipal(identity), none.RootElement).FindAll(PortalClaimTypes.Role));
    }

    [Fact]
    public void The_menu_cache_key_changes_with_the_roles_and_not_with_their_order()
    {
        Assert.Equal(PortalEndpoints.RolesKey(["b", "a"]), PortalEndpoints.RolesKey(["a", "b", "a"]));
        Assert.NotEqual(PortalEndpoints.RolesKey(["a"]), PortalEndpoints.RolesKey(["a", "b"]));
        Assert.NotEqual(PortalEndpoints.RolesKey(["ab"]), PortalEndpoints.RolesKey(["a", "b"]));
        Assert.Equal(16, PortalEndpoints.RolesKey([]).Length);
    }
}
