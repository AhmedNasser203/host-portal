using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using HostPortal.Common.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HostPortal.Security.TrustedHeaders;

public sealed class TrustedHeadersOptions : AuthenticationSchemeOptions
{
    /// <summary>This system's id, as configured in the gateway. Part of the signature.</summary>
    public string SystemId { get; set; } = string.Empty;

    /// <summary>The secret shared with the gateway. Keep it in a secret store, never in source control.</summary>
    public string SharedSecret { get; set; } = string.Empty;

    public TimeSpan AllowedClockSkew { get; set; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// Authenticates a request from the gateway's signed <c>X-Portal-*</c> headers. A request without the headers
/// gets no result (so another scheme, such as the system's own login, can handle it); a request with a bad or
/// expired signature fails.
/// </summary>
public sealed class TrustedHeadersAuthenticationHandler(
    IOptionsMonitor<TrustedHeadersOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    TimeProvider timeProvider) : AuthenticationHandler<TrustedHeadersOptions>(options, logger, encoder)
{
    public const string SchemeName = "PortalGatewayHeaders";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var headers = Request.Headers;
        var signature = headers[PortalHeaders.Signature].ToString();
        if (string.IsNullOrEmpty(signature))
            return Task.FromResult(AuthenticateResult.NoResult());

        var userId = headers[PortalHeaders.UserId].ToString();
        var timestampText = headers[PortalHeaders.Timestamp].ToString();
        if (string.IsNullOrEmpty(userId) || !long.TryParse(timestampText, NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp))
            return Task.FromResult(AuthenticateResult.Fail("Gateway identity headers are incomplete."));

        var identity = new GatewayIdentity(
            Options.SystemId,
            userId,
            Decode(headers[PortalHeaders.UserName].ToString()),
            NullIfEmpty(Decode(headers[PortalHeaders.UserEmail].ToString())),
            headers[PortalHeaders.UserRoles].ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        if (!TrustedHeaderSigner.Verify(identity, timestamp, signature, Options.SharedSecret, timeProvider.GetUtcNow(), Options.AllowedClockSkew))
            return Task.FromResult(AuthenticateResult.Fail("Gateway identity signature is not valid or has expired."));

        var claims = new List<Claim>
        {
            new(PortalClaimTypes.Subject, identity.UserId),
            new(PortalClaimTypes.Name, identity.UserName),
            new(PortalClaimTypes.ClientId, "host-portal-gateway"),
        };
        if (identity.Email is not null)
            claims.Add(new Claim(PortalClaimTypes.Email, identity.Email));
        claims.AddRange(identity.Roles.Select(role => new Claim(PortalClaimTypes.Role, role)));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, PortalClaimTypes.Name, PortalClaimTypes.Role));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }

    /// <summary>Names and emails are URL encoded by the gateway so non ASCII text survives HTTP headers.</summary>
    public static string Encode(string value) => Uri.EscapeDataString(value);

    private static string Decode(string value) => Uri.UnescapeDataString(value);

    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;
}
