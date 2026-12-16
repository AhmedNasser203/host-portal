using HostPortal.Caching;
using HostPortal.Exceptions;
using HostPortal.Logging;
using HostPortal.Security;
using HostPortal.Tracing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace HostPortal.ServiceDefaults;

public static class ServiceDefaultsExtensions
{
    /// <summary>
    /// Adds what every system in the portal needs: Serilog logging with correlation ids, OpenTelemetry,
    /// ProblemDetails errors, HybridCache, the current user, health checks, service discovery and resilient HttpClients.
    /// Audit and notifications are added separately because they need a system's database and settings.
    /// </summary>
    public static IHostApplicationBuilder AddPortalServiceDefaults(this IHostApplicationBuilder builder, string systemName)
    {
        builder.AddPortalLogging(systemName);
        builder.AddPortalTracing(systemName);
        builder.AddPortalCaching();
        builder.Services.AddPortalExceptions();
        builder.Services.AddPortalUserContext();
        builder.Services.AddSingleton(TimeProvider.System);

        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddServiceDiscovery();
            http.AddHttpMessageHandler<CorrelationIdDelegatingHandler>();
            http.AddStandardResilienceHandler();
        });

        return builder;
    }

    /// <summary>The start of every system's pipeline: correlation id, request logging and error handling.</summary>
    public static WebApplication UsePortalDefaults(this WebApplication app)
    {
        app.UsePortalCorrelation();
        app.UsePortalRequestLogging();
        app.UsePortalExceptions();
        return app;
    }

    /// <summary>
    /// For systems behind the portal gateway: reads <c>X-Forwarded-Prefix</c>, <c>-Proto</c>, <c>-Host</c> and <c>-For</c>
    /// so the system builds links under <c>/systems/{id}/</c> on the portal's address. Only proxies on loopback, those
    /// listed in <c>Gateway:KnownProxies</c> (addresses) and those inside <c>Gateway:KnownNetworks</c> (CIDR ranges, for
    /// containers whose addresses change) are trusted, so nobody else can set these headers.
    /// The host and the identity server call it too, for a load balancer that terminates TLS in front of them.
    /// </summary>
    public static WebApplication UsePortalForwardedHeaders(this WebApplication app)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedPrefix,
        };
        foreach (var proxy in app.Configuration.GetSection("Gateway:KnownProxies").Get<string[]>() ?? [])
            options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
        foreach (var network in app.Configuration.GetSection("Gateway:KnownNetworks").Get<string[]>() ?? [])
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        app.UseForwardedHeaders(options);
        return app;
    }

    /// <summary>
    /// Outside Development, tells browsers to use HTTPS only (HSTS). Kestrel's certificate and the HTTPS address come
    /// from configuration (<c>Kestrel:Certificates:Default</c>, <c>ASPNETCORE_URLS</c>), so no code changes per environment.
    /// </summary>
    public static WebApplication UsePortalHsts(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
            app.UseHsts();
        return app;
    }

    /// <summary>Liveness at <c>/alive</c> and readiness at <c>/health</c>.</summary>
    public static IEndpointRouteBuilder MapPortalHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health");
        endpoints.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
        return endpoints;
    }
}
