using System.Security.Claims;
using System.Text.Encodings.Web;
using HostPortal.Common.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HostPortal.IntegrationTests;

/// <summary>
/// Stands in for the host portal's cookie in tests: the request carries a real portal access token, and the user is
/// who that token says, with the token kept in the ticket as the cookie keeps it (so token exchange works as in production).
/// </summary>
public sealed class TestSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string Header = "X-Test-Access-Token";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = Request.Headers[Header].ToString();
        if (string.IsNullOrEmpty(token))
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = PortalFixture.Claims(token);
        var identity = new ClaimsIdentity(SchemeName, PortalClaimTypes.Name, PortalClaimTypes.Role);
        identity.AddClaim(new Claim(PortalClaimTypes.Subject, claims.GetProperty("sub").GetString()!));
        identity.AddClaim(new Claim(PortalClaimTypes.Name, claims.GetProperty("name").GetString()!));
        if (claims.TryGetProperty("role", out var roles))
        {
            foreach (var role in roles.ValueKind == System.Text.Json.JsonValueKind.Array ? roles.EnumerateArray().Select(r => r.GetString()!) : [roles.GetString()!])
                identity.AddClaim(new Claim(PortalClaimTypes.Role, role));
        }

        var properties = new AuthenticationProperties();
        properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = token }]);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), properties, SchemeName)));
    }
}
