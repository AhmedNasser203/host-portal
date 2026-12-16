using System.Diagnostics;
using HostPortal.Common.Context;
using HostPortal.Common.Security;
using Microsoft.AspNetCore.Http;
using Serilog.Context;

namespace HostPortal.Logging;

/// <summary>
/// Reads the correlation id from <c>X-Correlation-Id</c> or creates one, writes it back on the request
/// (so the gateway forwards it to systems), on the response, on the current trace and on every log line.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    internal const string ItemKey = "HostPortal.CorrelationId";
    public const string LogProperty = "CorrelationId";
    public const string TraceTag = "portal.correlation_id";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[PortalHeaders.CorrelationId].ToString();
        if (!IsValid(correlationId))
        {
            correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
            context.Request.Headers[PortalHeaders.CorrelationId] = correlationId;
        }

        context.Items[ItemKey] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[PortalHeaders.CorrelationId] = correlationId;
            return Task.CompletedTask;
        });

        Activity.Current?.SetTag(TraceTag, correlationId);

        using (LogContext.PushProperty(LogProperty, correlationId))
        {
            await next(context);
        }
    }

    /// <summary>Accepts only short ids made of safe characters, so a caller cannot inject text into logs.</summary>
    public static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= 64
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}

/// <summary>Reads the correlation id that <see cref="CorrelationIdMiddleware"/> stored for the current request.</summary>
public sealed class HttpCorrelationIdAccessor(IHttpContextAccessor httpContextAccessor) : ICorrelationIdAccessor
{
    public string? CorrelationId =>
        httpContextAccessor.HttpContext?.Items.TryGetValue(CorrelationIdMiddleware.ItemKey, out var value) == true
            ? value as string
            : Activity.Current?.GetTagItem(CorrelationIdMiddleware.TraceTag) as string;
}

/// <summary>Copies the current correlation id onto every outgoing HTTP call made with HttpClient.</summary>
public sealed class CorrelationIdDelegatingHandler(ICorrelationIdAccessor accessor) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var correlationId = accessor.CorrelationId;
        if (!string.IsNullOrEmpty(correlationId) && !request.Headers.Contains(PortalHeaders.CorrelationId))
            request.Headers.TryAddWithoutValidation(PortalHeaders.CorrelationId, correlationId);
        return base.SendAsync(request, cancellationToken);
    }
}
