using Microsoft.Extensions.Options;

namespace HostPortal.Identity.Users.Ldap;

/// <summary>Staff sign in with their directory user name and password; their groups decide their portal roles.</summary>
public sealed class LdapSignInSource(ILdapDirectory directory, IOptions<LdapOptions> options) : IPasswordSignInSource
{
    public string Provider => LdapOptions.ProviderName;

    public async Task<PasswordCheckResult> CheckAsync(string userName, string password, CancellationToken cancellationToken)
    {
        var result = await directory.AuthenticateAsync(userName, password, cancellationToken);
        if (result.Person is not { } person)
            return new PasswordCheckResult { Unavailable = result.Unavailable };

        var settings = options.Value;
        return new PasswordCheckResult
        {
            Identity = new ExternalIdentity
            {
                Provider = LdapOptions.ProviderName,
                ProviderKey = person.Id,
                UserName = person.UserName,
                DisplayName = person.DisplayName ?? person.UserName,
                Email = person.Email,
                // The directory is the company's own; its addresses are as good as verified.
                EmailVerified = person.Email is not null,
                Roles = RolesFor(person.Groups, settings),
            },
            Policy = new SignInPolicy { CreateAccounts = settings.CreateAccounts },
        };
    }

    /// <summary>Maps groups to roles. A mapping names a group by its full DN or by its CN.</summary>
    public static IReadOnlyList<string> RolesFor(IEnumerable<string> groups, LdapOptions settings)
    {
        var groupList = groups.ToList();
        return [.. settings.GroupRoles
            .Where(mapping => groupList.Any(group => Matches(group, mapping.Group)))
            .SelectMany(mapping => mapping.Roles)
            .Concat(settings.DefaultRoles)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    private static bool Matches(string groupDn, string configured)
    {
        if (string.Equals(groupDn.Trim(), configured.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        if (configured.Contains('='))
            return false;
        // "Portal Admins" matches "CN=Portal Admins,OU=Groups,DC=example,DC=org".
        var first = groupDn.Split(',', 2)[0];
        var equals = first.IndexOf('=');
        return equals > 0 && string.Equals(first[(equals + 1)..].Trim(), configured.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
