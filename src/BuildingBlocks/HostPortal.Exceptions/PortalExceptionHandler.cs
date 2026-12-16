using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HostPortal.Exceptions;

/// <summary>
/// Turns any exception into a ProblemDetails response. Expected failures (<see cref="PortalException"/>) keep their
/// code and message; anything else is logged as an error and returned as a generic 500 without internals,
/// except in Development where the exception message is shown to help debugging.
/// </summary>
public sealed partial class PortalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment,
    ILogger<PortalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        int status;
        string code, title;
        string? detail;
        IReadOnlyDictionary<string, string[]>? errors = null;

        switch (exception)
        {
            case PortalException portal:
                status = (int)portal.StatusCode;
                code = portal.Code;
                title = portal.Message;
                detail = null;
                errors = portal.Details;
                LogExpectedFailure(logger, code, status, portal.Message);
                break;

            case OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested:
                // The caller went away; nothing useful to send back.
                status = 499;
                code = ErrorCodes.RequestCancelled;
                title = "The request was cancelled.";
                detail = null;
                break;

            case BadHttpRequestException badRequest:
                status = badRequest.StatusCode;
                code = ErrorCodes.BadRequest;
                title = "The request is not valid.";
                detail = badRequest.Message;
                break;

            default:
                status = StatusCodes.Status500InternalServerError;
                code = ErrorCodes.Unexpected;
                title = "Something went wrong on our side.";
                detail = environment.IsDevelopment() ? exception.Message : null;
                LogUnexpectedFailure(logger, exception, httpContext.Request.Method, httpContext.Request.Path);
                break;
        }

        httpContext.Response.StatusCode = status;
        var problem = PortalProblemDetails.Create(httpContext, status, code, title, detail, errors);

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request failed with {ErrorCode} ({StatusCode}): {ErrorMessage}")]
    private static partial void LogExpectedFailure(ILogger logger, string errorCode, int statusCode, string errorMessage);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception for {Method} {Path}")]
    private static partial void LogUnexpectedFailure(ILogger logger, Exception exception, string method, string path);
}
