using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using HostPortal.Common.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HostPortal.Security.ApiKeys;

public sealed class ApiKeyClient
{
    /// <summary>Who holds the key, for example <c>host-portal-gateway</c>. Becomes the <c>client_id</c> claim.</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>SHA-256 of the key, hex encoded. Store the hash, not the key.</summary>
    public string KeySha256 { get; set; } = string.Empty;

    /// <summary>
    /// When true, this client may say which user it acts for with <c>X-Portal-User-Id</c>. Only give this to the gateway,
    /// which has already signed the user in.
    /// </summary>
    public bool MayActForUsers { get; set; }
}

public sealed class ApiKeyOptions : AuthenticationSchemeOptions
{
    public List<ApiKeyClient> Clients { get; set; } = [];
}

/// <summary>
/// Authenticates a caller by its <c>X-Api-Key</c>. Keys are compared by hash in constant time. If the client may act
/// for users, the user id it passes is added as the <c>sub</c> claim so audit events name the real person.
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<ApiKeyOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<ApiKeyOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var key = Request.Headers[PortalHeaders.ApiKey].ToString();
        if (string.IsNullOrEmpty(key))
            return Task.FromResult(AuthenticateResult.NoResult());

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var client = Options.Clients.FirstOrDefault(c => Matches(c.KeySha256, hash));
        if (client is null)
            return Task.FromResult(AuthenticateResult.Fail("The API key is not valid."));

        var claims = new List<Claim> { new(PortalClaimTypes.ClientId, client.ClientId) };

        var actingUser = Request.Headers[PortalHeaders.UserId].ToString();
        if (client.MayActForUsers && !string.IsNullOrEmpty(actingUser))
        {
            claims.Add(new Claim(PortalClaimTypes.Subject, actingUser));
            var name = Request.Headers[PortalHeaders.UserName].ToString();
            if (!string.IsNullOrEmpty(name))
                claims.Add(new Claim(PortalClaimTypes.Name, Uri.UnescapeDataString(name)));
            var email = Request.Headers[PortalHeaders.UserEmail].ToString();
            if (!string.IsNullOrEmpty(email))
                claims.Add(new Claim(PortalClaimTypes.Email, Uri.UnescapeDataString(email)));
            claims.AddRange(Request.Headers[PortalHeaders.UserRoles].ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(role => new Claim(PortalClaimTypes.Role, role)));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, PortalClaimTypes.Name, PortalClaimTypes.Role));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }

    public static string HashKey(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static bool Matches(string expectedHex, byte[] actual)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expectedHex), actual);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
