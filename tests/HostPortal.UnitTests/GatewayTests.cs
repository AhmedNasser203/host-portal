using HostPortal.Common.Contracts;
using HostPortal.Host.Configuration;
using HostPortal.Host.Endpoints;
using HostPortal.Host.Gateway;

namespace HostPortal.UnitTests;

public class GatewayTests
{
    [Fact]
    public void Portal_session_and_sign_in_cookies_never_reach_a_system()
    {
        var kept = PortalIdentityTransformProvider.FilterCookieHeader(
            "hp.portal=abc; hp.portalC1=def; .AspNetCore.Correlation.xyz=1; .AspNetCore.OpenIdConnect.Nonce.n=2; hp.system-b=legacy; theme=dark");

        Assert.Equal("hp.system-b=legacy; theme=dark", kept);
    }

    [Theory]
    [InlineData("X-Portal-User-Id", true)]
    [InlineData("x-portal-signature", true)]
    [InlineData("X-Api-Key", true)]
    [InlineData("X-Correlation-Id", false)]
    [InlineData("Accept", false)]
    public void Identity_headers_sent_by_a_browser_are_recognised(string header, bool isIdentity) =>
        Assert.Equal(isIdentity, PortalIdentityTransformProvider.IsIdentityHeader(header));

    [Fact]
    public void The_menu_only_lists_systems_the_user_has_a_role_for()
    {
        var options = new PortalOptions
        {
            Systems =
            {
                ["system-a"] = new PortalSystemOptions { Name = "Orders", RequiredRole = "system-a-user", AuthMode = SystemAuthMode.BearerToken },
                ["system-c"] = new PortalSystemOptions { Name = "Reports", RequiredRole = "system-c-user", EntryPath = "home", AuthMode = SystemAuthMode.ApiKey },
                ["help"] = new PortalSystemOptions { Name = "Help" },
            },
        };

        var menu = PortalEndpoints.BuildMenu(options, ["system-c-user"]);

        Assert.Equal(["help", "system-c"], menu.Select(m => m.Id));
        Assert.Equal("/systems/system-c/home", menu.Single(m => m.Id == "system-c").EntryUrl);
    }

    [Theory]
    [InlineData("/systems/system-a/", "/systems/system-a/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example/", "/")]
    [InlineData("/\\evil.example/", "/")]
    [InlineData(null, "/")]
    public void Return_urls_stay_on_the_portal(string? input, string expected) =>
        Assert.Equal(expected, PortalEndpoints.SafeReturnUrl(input));
}
