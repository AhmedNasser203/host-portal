using HostPortal.Common.Contracts;
using HostPortal.Host;
using HostPortal.Host.Configuration;
using HostPortal.Host.Endpoints;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace HostPortal.UnitTests;

public class ShellTests
{
    private static PortalSystemOptions Federated(string? remoteEntry = "/remoteEntry.js", string? remoteName = "leave_requests", string module = "./mount") =>
        new()
        {
            Name = "Leave requests",
            Frontend = new PortalFrontendOptions
            {
                Type = SystemFrontendType.Federated, RemoteEntry = remoteEntry, RemoteName = remoteName, ExposedModule = module,
            },
        };

    [Fact]
    public void The_manifest_tells_the_shell_where_each_system_lives_and_how_to_show_it()
    {
        var options = new PortalOptions
        {
            Systems = { ["leave-requests"] = Federated(), ["system-b"] = new PortalSystemOptions { Name = "System B" } },
        };

        var menu = PortalEndpoints.BuildMenu(options, []);

        var leave = menu.Single(m => m.Id == "leave-requests");
        Assert.Equal("/systems/leave-requests", leave.BasePath);
        Assert.Equal(new SystemFrontend(SystemFrontendType.Federated, "/systems/leave-requests/remoteEntry.js", "leave_requests", "./mount"), leave.Frontend);

        var legacy = menu.Single(m => m.Id == "system-b");
        Assert.Equal(SystemFrontend.Iframe, legacy.Frontend);
        Assert.Equal("/systems/system-b", legacy.BasePath);
    }

    [Fact]
    public void A_well_formed_federated_system_passes_validation()
    {
        var options = new PortalOptions { Systems = { ["leave-requests"] = Federated(), ["system-b"] = new() } };
        Assert.True(new PortalOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("https://cdn.example/remoteEntry.js", "leave_requests", "./mount")] // another origin
    [InlineData("//cdn.example/remoteEntry.js", "leave_requests", "./mount")]       // protocol relative
    [InlineData("/../identity/remoteEntry.js", "leave_requests", "./mount")]        // climbs out of the system
    [InlineData(null, "leave_requests", "./mount")]
    [InlineData("/remoteEntry.js", "leave-requests", "./mount")]                    // not a federation name
    [InlineData("/remoteEntry.js", null, "./mount")]
    [InlineData("/remoteEntry.js", "leave_requests", "mount")]
    public void A_federated_system_must_load_from_its_own_path_on_the_portal(string? entry, string? name, string module)
    {
        var options = new PortalOptions { Systems = { ["leave-requests"] = Federated(entry, name, module) } };
        Assert.False(new PortalOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("System-A")]
    [InlineData("system a")]
    [InlineData("../admin")]
    public void System_ids_must_be_url_segments(string id)
    {
        var options = new PortalOptions { Systems = { [id] = new PortalSystemOptions() } };
        Assert.False(new PortalOptionsValidator().Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("/assets/index-C3zA0iK7.js", "public, max-age=31536000, immutable")]
    [InlineData("/index.html", "no-cache")]
    [InlineData("/portal-bridge/v1.js", "no-cache")]
    public void Hashed_assets_are_cached_and_entry_files_are_revalidated(string path, string expected) =>
        Assert.Equal(expected, ShellHosting.CacheControlFor(new PathString(path)));

    [Fact]
    public void The_shell_only_runs_its_own_scripts_and_frames_its_own_origin()
    {
        var policy = ShellHosting.ContentSecurityPolicy("https://login.example.test/realm/");

        Assert.Contains("script-src 'self';", policy);
        Assert.Contains("frame-src 'self';", policy);
        Assert.Contains("frame-ancestors 'self';", policy);
        Assert.EndsWith("form-action 'self' https://login.example.test", policy);
        Assert.EndsWith("form-action 'self'", ShellHosting.ContentSecurityPolicy(null));
    }

    [Fact]
    public void The_shell_gets_enum_values_by_name()
    {
        // The shell compares these with strings, so a number here would silently show every system in an iframe.
        var json = JsonSerializer.Serialize(new { mode = SystemAuthMode.TrustedHeaders, frontend = new SystemFrontend(SystemFrontendType.Federated, "/x", "x", "./mount") },
            JsonSerializerOptions.Web);

        Assert.Contains("\"mode\":\"TrustedHeaders\"", json);
        Assert.Contains("\"type\":\"Federated\"", json);
        Assert.Equal(SystemFrontendType.Iframe, JsonSerializer.Deserialize<SystemFrontend>("{\"type\":\"Iframe\"}", JsonSerializerOptions.Web)!.Type);
    }
}
