using HostPortal.Common.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace HostPortal.Logging;

public static class LoggingExtensions
{
    private const string DevelopmentTemplate =
        "[{Timestamp:HH:mm:ss} {Level:u3}] {System} {CorrelationId} {SourceContext}: {Message:lj}{NewLine}{Exception}";

    /// <summary>
    /// Sets up Serilog for a portal system. Levels and overrides come from the <c>Serilog</c> config section.
    /// Logs go to the console (plain text in Development, compact JSON elsewhere) and are also handed to the
    /// other logging providers, so the OpenTelemetry provider from the Tracing package exports them too.
    /// </summary>
    public static IHostApplicationBuilder AddPortalLogging(this IHostApplicationBuilder builder, string systemName)
    {
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddSingleton<ICorrelationIdAccessor, HttpCorrelationIdAccessor>();
        builder.Services.TryAddTransient<CorrelationIdDelegatingHandler>();

        // Serilog owns the console. Without this every line would be printed twice, once by each.
        foreach (var console in builder.Services.Where(d => d.ServiceType == typeof(ILoggerProvider) && d.ImplementationType == typeof(ConsoleLoggerProvider)).ToList())
            builder.Services.Remove(console);

        builder.Services.AddSerilog(
            (services, configuration) =>
            {
                configuration
                    .MinimumLevel.Information()
                    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                    .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
                    .MinimumLevel.Override("Yarp", LogEventLevel.Warning)
                    .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
                    .MinimumLevel.Override("Polly", LogEventLevel.Warning)
                    .ReadFrom.Configuration(builder.Configuration)
                    .ReadFrom.Services(services)
                    .Enrich.FromLogContext()
                    .Enrich.WithProperty("System", systemName)
                    .Enrich.WithProperty("Environment", builder.Environment.EnvironmentName);

                if (builder.Environment.IsDevelopment())
                    configuration.WriteTo.Console(outputTemplate: DevelopmentTemplate);
                else
                    configuration.WriteTo.Console(new RenderedCompactJsonFormatter());
            },
            writeToProviders: true);

        return builder;
    }

    /// <summary>Adds correlation ids. Put it first in the pipeline so every later log line carries the id.</summary>
    public static IApplicationBuilder UsePortalCorrelation(this IApplicationBuilder app) =>
        app.UseMiddleware<CorrelationIdMiddleware>();

    /// <summary>
    /// Adds one summary log line per request, with the user id and client id once the request is done.
    /// Put it right after <see cref="UsePortalCorrelation"/> so it times the whole request.
    /// </summary>
    public static IApplicationBuilder UsePortalRequestLogging(this IApplicationBuilder app) =>
        app.UseSerilogRequestLogging(options =>
        {
            options.EnrichDiagnosticContext = (diagnostics, httpContext) =>
            {
                diagnostics.Set("UserId", httpContext.User.FindFirst("sub")?.Value ?? "-");
                diagnostics.Set("ClientId", httpContext.User.FindFirst("client_id")?.Value ?? "-");
            };
            // Health probes are noisy and tell us nothing.
            options.GetLevel = (httpContext, _, exception) =>
                exception is not null || httpContext.Response.StatusCode >= 500 ? LogEventLevel.Error
                : httpContext.Request.Path.StartsWithSegments("/health") || httpContext.Request.Path.StartsWithSegments("/alive")
                    ? LogEventLevel.Verbose
                    : LogEventLevel.Information;
        });

    /// <summary>Adds the signed in user's id to every log line written while handling the request. Put it after authentication.</summary>
    public static IApplicationBuilder UsePortalUserLogContext(this IApplicationBuilder app) =>
        app.UseMiddleware<UserLogContextMiddleware>();
}
