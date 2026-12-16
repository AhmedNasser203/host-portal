namespace HostPortal.Identity.Users.Ldap;

public enum LdapSecurity
{
    /// <summary>TLS from the first byte (port 636). The default.</summary>
    Ldaps,

    /// <summary>Plain connection upgraded with StartTLS before anything is sent (port 389).</summary>
    StartTls,

    /// <summary>No encryption: passwords cross the network in clear text. Allowed in Development only.</summary>
    None,
}

/// <summary>Members of <see cref="Group"/> get <see cref="Roles"/> in the portal.</summary>
public sealed class LdapGroupRole
{
    /// <summary>The group's full DN, or just its CN (for example <c>Portal Admins</c>). Compared without case.</summary>
    public string Group { get; set; } = string.Empty;
    public List<string> Roles { get; set; } = [];
}

/// <summary>
/// The company directory (Active Directory or any LDAP server) that staff sign in with. The defaults suit Active
/// Directory; the README shows the settings for OpenLDAP.
/// </summary>
public sealed class LdapOptions
{
    public const string SectionName = "Ldap";
    public const string ProviderName = "ldap";

    public bool Enabled { get; set; }

    /// <summary>What the login page calls the user name and password, for example "Company account".</summary>
    public string DisplayName { get; set; } = "Company account";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 636;
    public LdapSecurity Security { get; set; } = LdapSecurity.Ldaps;

    /// <summary>A service account that may search for users. Leave empty only if the directory allows anonymous search.</summary>
    public string? BindDn { get; set; }
    public string? BindPassword { get; set; }

    /// <summary>Where users are searched, for example <c>OU=Staff,DC=example,DC=org</c>.</summary>
    public string BaseDn { get; set; } = string.Empty;

    /// <summary>Finds one user by what they type; <c>{0}</c> is replaced by the escaped user name.</summary>
    public string UserFilter { get; set; } = "(&(objectClass=user)(sAMAccountName={0}))";

    /// <summary>An id that never changes, even if the user is renamed: <c>objectGUID</c> in AD, <c>entryUUID</c> in OpenLDAP.</summary>
    public string IdAttribute { get; set; } = "objectGUID";
    public string UserNameAttribute { get; set; } = "sAMAccountName";
    public string DisplayNameAttribute { get; set; } = "displayName";
    public string EmailAttribute { get; set; } = "mail";

    /// <summary>The user's groups as an attribute (<c>memberOf</c> in AD). Used when <see cref="GroupSearchBase"/> is empty.</summary>
    public string GroupsAttribute { get; set; } = "memberOf";

    /// <summary>Search for groups here instead of reading <see cref="GroupsAttribute"/>, for directories without memberOf.</summary>
    public string? GroupSearchBase { get; set; }

    /// <summary>Finds the user's groups under <see cref="GroupSearchBase"/>; <c>{0}</c> is the user's escaped DN.
    /// In AD, <c>(member:1.2.840.113556.1.4.1941:={0})</c> also finds nested groups.</summary>
    public string GroupFilter { get; set; } = "(member={0})";

    public List<LdapGroupRole> GroupRoles { get; set; } = [];

    /// <summary>Roles every directory user gets, whatever their groups.</summary>
    public List<string> DefaultRoles { get; set; } = [];

    /// <summary>Create a portal account the first time a directory user signs in. Staff are in the directory, so on by default.</summary>
    public bool CreateAccounts { get; set; } = true;

    public int TimeoutSeconds { get; set; } = 10;
}
