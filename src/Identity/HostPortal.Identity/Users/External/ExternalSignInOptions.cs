using System.Security.Claims;
using System.Text.RegularExpressions;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HostPortal.Identity.Users.External;

/// <summary>People who have a value in the provider's role claim get these portal roles.</summary>
public sealed class ClaimRole
{
    public string Value { get; set; } = string.Empty;
    public List<string> Roles { get; set; } = [];
}

/// <summary>An outside OpenID Connect provider, for people who are not in the company directory (partners, contractors).</summary>
public sealed partial class ExternalProviderOptions
{
    /// <summary>Short name used in addresses and in the database, for example <c>partners</c>. Lower-case letters, digits and dashes.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The button text on the login page, for example "Partner sign-in".</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The provider's issuer; its discovery document is read from here.</summary>
    public string Issuer { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;
    public string? ClientSecret { get; set; }
    public List<string> Scopes { get; set; } = [OpenIddictConstants.Scopes.Profile, OpenIddictConstants.Scopes.Email];

    /// <summary>Let a person seen for the first time continue as a new portal user. Otherwise they must link an existing account.</summary>
    public bool CreateAccounts { get; set; }

    /// <summary>
    /// Link a first sign-in to the one existing account with the same email, when the provider says it verified the
    /// address. Turn on only for a provider you trust to verify addresses in your own domain.
    /// </summary>
    public bool AutoLinkByVerifiedEmail { get; set; }

    /// <summary>Roles everyone from this provider gets.</summary>
    public List<string> DefaultRoles { get; set; } = [];

    /// <summary>The claim the provider puts roles or groups in.</summary>
    public string RoleClaim { get; set; } = "roles";

    public List<ClaimRole> ClaimRoles { get; set; } = [];

    public static bool IsValidName(string name) => NamePattern().IsMatch(name);

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,40}$")]
    private static partial Regex NamePattern();

    /// <summary>
    /// Who the provider says signed in. The claims come from its validated identity token and its user info answer, so
    /// the same claim can appear twice; the first one is used.
    /// </summary>
    public ExternalIdentity? ToIdentity(ClaimsPrincipal principal)
    {
        var subject = principal.FindFirstValue(Claims.Subject);
        if (string.IsNullOrEmpty(subject))
            return null;

        var email = principal.FindFirstValue(Claims.Email);
        var userName = principal.FindFirstValue(Claims.PreferredUsername) ?? email ?? subject;
        var values = principal.GetClaims(RoleClaim);
        return new ExternalIdentity
        {
            Provider = Name,
            ProviderKey = subject,
            UserName = userName,
            DisplayName = principal.FindFirstValue(Claims.Name) ?? userName,
            Email = email,
            EmailVerified = string.Equals(principal.FindFirstValue(Claims.EmailVerified), "true", StringComparison.OrdinalIgnoreCase),
            Roles = [.. ClaimRoles.Where(m => values.Contains(m.Value, StringComparer.Ordinal)).SelectMany(m => m.Roles)
                .Concat(DefaultRoles).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
        };
    }
}

public sealed class ExternalSignInOptions
{
    public const string SectionName = "ExternalSignIn";
    public List<ExternalProviderOptions> Providers { get; set; } = [];

    public ExternalProviderOptions? Find(string? name) =>
        Providers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));
}
