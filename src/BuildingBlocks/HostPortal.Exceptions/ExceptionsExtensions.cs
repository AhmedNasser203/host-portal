using HostPortal.Common.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace HostPortal.Exceptions;

public static class ExceptionsExtensions
{
    /// <summary>Registers ProblemDetails with the portal's shared extensions and the portal exception handler.</summary>
    public static IServiceCollection AddPortalExceptions(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
            options.CustomizeProblemDetails = ctx => PortalProblemDetails.Enrich(ctx.ProblemDetails, ctx.HttpContext));
        services.AddExceptionHandler<PortalExceptionHandler>();
        return services;
    }

    /// <summary>Adds the exception handler and turns empty 4xx/5xx responses into ProblemDetails.</summary>
    public static IApplicationBuilder UsePortalExceptions(this IApplicationBuilder app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        return app;
    }

    /// <summary>Maps a <see cref="Result{T}"/> to 200 with the value, or to a ProblemDetails response with the error's code.</summary>
    public static IResult ToHttpResult<T>(this Result<T> result, HttpContext httpContext) =>
        result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToProblem(httpContext);

    /// <summary>Maps a <see cref="Result"/> to 204, or to a ProblemDetails response with the error's code.</summary>
    public static IResult ToHttpResult(this Result result, HttpContext httpContext) =>
        result.IsSuccess ? Results.NoContent() : result.Error.ToProblem(httpContext);

    public static IResult ToProblem(this Error error, HttpContext httpContext)
    {
        var status = (int)error.Type.ToStatusCode();
        var problem = PortalProblemDetails.Create(httpContext, status, error.Code, error.Message, errors: error.Details);
        return Results.Problem(problem);
    }
}
