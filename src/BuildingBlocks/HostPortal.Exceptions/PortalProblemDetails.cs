using System.Diagnostics;
using HostPortal.Common.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace HostPortal.Exceptions;

/// <summary>Builds the one error shape every system returns: RFC 9457 ProblemDetails plus code, traceId and correlationId.</summary>
public static class PortalProblemDetails
{
    public const string CodeKey = "code";
    public const string TraceIdKey = "traceId";
    public const string CorrelationIdKey = "correlationId";
    public const string ErrorsKey = "errors";

    public static ProblemDetails Create(
        HttpContext httpContext,
        int status,
        string code,
        string title,
        string? detail = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
    {
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Type = $"https://httpstatuses.io/{status}",
            Instance = httpContext.Request.Path,
        };
        Enrich(problem, httpContext, code);
        if (errors is { Count: > 0 })
            problem.Extensions[ErrorsKey] = errors;
        return problem;
    }

    /// <summary>Adds the shared extensions to a ProblemDetails written by the framework (for example a 404 or 401).</summary>
    public static void Enrich(ProblemDetails problem, HttpContext httpContext, string? code = null)
    {
        problem.Extensions[CodeKey] = code
            ?? (problem.Extensions.TryGetValue(CodeKey, out var existing) ? existing : null)
            ?? CodeForStatus(problem.Status ?? StatusCodes.Status500InternalServerError);
        problem.Extensions[TraceIdKey] = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;

        var correlationId = httpContext.Response.Headers[PortalHeaders.CorrelationId].ToString();
        if (string.IsNullOrEmpty(correlationId))
            correlationId = httpContext.Request.Headers[PortalHeaders.CorrelationId].ToString();
        if (!string.IsNullOrEmpty(correlationId))
            problem.Extensions[CorrelationIdKey] = correlationId;
    }

    public static string CodeForStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => ErrorCodes.BadRequest,
        StatusCodes.Status401Unauthorized => ErrorCodes.Unauthorized,
        StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
        StatusCodes.Status404NotFound => ErrorCodes.NotFound,
        StatusCodes.Status409Conflict => ErrorCodes.Conflict,
        StatusCodes.Status502BadGateway or StatusCodes.Status503ServiceUnavailable or StatusCodes.Status504GatewayTimeout
            => ErrorCodes.DownstreamUnavailable,
        _ => ErrorCodes.Unexpected,
    };
}
