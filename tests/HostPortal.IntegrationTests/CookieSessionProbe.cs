using HostPortal.Common.Security;
using HostPortal.Host.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace HostPortal.IntegrationTests;

/// <summary>
/// The host's tests sign in with <see cref="TestSignIn"/>, not with the portal's cookie. This test-only page reads the
/// real session cookie, with all that the host does on each request (keeping the token fresh and applying access
/// changes), and answers with who the session is, so tests can follow a real cookie session.
/// </summary>
public sealed class CookieSessionProbe : IStartupFilter
{
    public const string Path = "/test/cookie-session";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Map(Path, probe => probe.Run(async context =>
        {
            var result = await context.AuthenticateAsync(PortalAuthSchemes.Cookie);
            if (!result.Succeeded)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            await context.Response.WriteAsJsonAsync(new
            {
                sub = result.Principal.FindFirst(PortalClaimTypes.Subject)?.Value,
                name = result.Principal.FindFirst(PortalClaimTypes.Name)?.Value,
                roles = result.Principal.FindAll(PortalClaimTypes.Role).Select(c => c.Value).Order().ToArray(),
            });
        }));
        next(app);
    };
}
