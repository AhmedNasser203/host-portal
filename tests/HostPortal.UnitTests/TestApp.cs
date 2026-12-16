using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;

namespace HostPortal.UnitTests;

/// <summary>Builds a tiny in-memory web app to test one piece of middleware or one auth scheme.</summary>
internal static class TestApp
{
    public static async Task<HttpClient> StartAsync(Action<WebApplicationBuilder> configure, Action<WebApplication> map, string environment = "Production")
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        configure(builder);
        var app = builder.Build();
        map(app);
        await app.StartAsync();
        return app.GetTestClient();
    }
}
