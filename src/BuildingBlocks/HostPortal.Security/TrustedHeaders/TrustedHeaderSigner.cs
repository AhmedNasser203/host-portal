using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace HostPortal.Security.TrustedHeaders;

/// <summary>The user identity the gateway passes to a legacy system in signed headers.</summary>
public sealed record GatewayIdentity(string SystemId, string UserId, string UserName, string? Email, IReadOnlyCollection<string> Roles);

/// <summary>
/// Signs and checks the identity headers the gateway sends to systems that cannot read OIDC tokens.
/// The signature is HMAC-SHA256 over the system id, the identity and a timestamp, with a secret shared only by
/// the gateway and that system. The system id stops a signature for one system being replayed at another, and
/// the timestamp limits replay to a short window.
/// </summary>
public static class TrustedHeaderSigner
{
    public static string Sign(GatewayIdentity identity, DateTimeOffset timestamp, string secret)
    {
        var payload = Canonicalize(identity, timestamp.ToUnixTimeSeconds());
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
    }

    public static bool Verify(
        GatewayIdentity identity,
        long unixTimestamp,
        string signature,
        string secret,
        DateTimeOffset now,
        TimeSpan allowedClockSkew)
    {
        var age = now - DateTimeOffset.FromUnixTimeSeconds(unixTimestamp);
        if (age.Duration() > allowedClockSkew)
            return false;

        byte[] provided;
        try
        {
            provided = Convert.FromBase64String(signature);
        }
        catch (FormatException)
        {
            return false;
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = hmac.ComputeHash(Encoding.UTF8.GetBytes(Canonicalize(identity, unixTimestamp)));
        return CryptographicOperations.FixedTimeEquals(expected, provided);
    }

    /// <summary>One value per line, roles sorted, so the gateway and the system always build the same bytes.</summary>
    private static string Canonicalize(GatewayIdentity identity, long unixTimestamp) => string.Join('\n',
        identity.SystemId,
        identity.UserId,
        identity.UserName,
        identity.Email ?? string.Empty,
        string.Join(',', identity.Roles.Order(StringComparer.Ordinal)),
        unixTimestamp.ToString(CultureInfo.InvariantCulture));
}
