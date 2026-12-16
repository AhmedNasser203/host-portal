using System.Security.Claims;
using HostPortal.Audit;
using HostPortal.Common.Security;
using HostPortal.Security.TrustedHeaders;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace SystemB.Legacy.Legacy;

/// <summary>
/// Translates the portal identity into System B's own session. When a request arrives from the gateway with valid
/// signed headers, the portal user is matched to a local account and System B's normal login cookie is issued for
/// that account. From then on the legacy code works exactly as if the user had used System B's login form.
/// </summary>
public sealed class GatewaySessionBridge(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, LegacyAccountDirectory accounts, IAuditLogger audit)
    {
        var gateway = await context.AuthenticateAsync(TrustedHeadersAuthenticationHandler.SchemeName);
        if (gateway.Failure is not null)
        {
            // Headers were present but the signature is wrong or too old: never fall back to anything else.
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("The portal identity could not be verified.");
            return;
        }

        if (gateway.Succeeded)
        {
            var portalUser = gateway.Principal!;
            var email = portalUser.FindFirst(PortalClaimTypes.Email)?.Value;
            var account = accounts.FindByEmail(email);
            if (account is null)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("Your portal account is not linked to a System B account. Ask an administrator.");
                return;
            }

            var current = context.User.FindFirst(LegacyClaimTypes.AccountNumber)?.Value;
            var principal = Program.CreateLegacyPrincipal(account, "portal", portalUser.FindFirst(PortalClaimTypes.Subject)!.Value);
            if (current != account.Number)
            {
                await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
                await audit.WriteAsync("legacy.session_bridged", "session", account.Number,
                    data: new Dictionary<string, string?> { ["portalUserId"] = portalUser.FindFirst(PortalClaimTypes.Subject)!.Value },
                    actor: new AuditActor(portalUser.FindFirst(PortalClaimTypes.Subject)!.Value, account.DisplayName),
                    cancellationToken: context.RequestAborted);
            }
            context.User = principal;
        }

        await next(context);
    }
}
