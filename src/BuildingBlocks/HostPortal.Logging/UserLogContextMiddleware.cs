using HostPortal.Common.Security;
using Microsoft.AspNetCore.Http;
using Serilog.Context;

namespace HostPortal.Logging;

/// <summary>Adds the signed in user's id (never their name or email) to every log line of the request. Runs after authentication.</summary>
public sealed class UserLogContextMiddleware(RequestDelegate next)
{
    public const string LogProperty = "UserId";

    public async Task InvokeAsync(HttpContext context)
    {
        var userId = context.User.FindFirst(PortalClaimTypes.Subject)?.Value;
        if (userId is null)
        {
            await next(context);
            return;
        }

        using (LogContext.PushProperty(LogProperty, userId))
        {
            await next(context);
        }
    }
}
