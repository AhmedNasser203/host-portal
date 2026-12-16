namespace HostPortal.Common.Security;

/// <summary>Claim names used across the portal. They follow the OIDC standard claim names.</summary>
public static class PortalClaimTypes
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string PreferredUserName = "preferred_username";
    public const string Email = "email";
    public const string Role = "role";
    public const string ClientId = "client_id";
    public const string AuthorizedParty = "azp";
    public const string Scope = "scope";
}

/// <summary>Roles known to the portal.</summary>
public static class PortalRoles
{
    public const string Admin = "portal-admin";
    public const string SystemAUser = "system-a-user";
    public const string SystemBUser = "system-b-user";
    public const string SystemCUser = "system-c-user";

    /// <summary>
    /// Role names are short, lower-case and safe in a URL, a header and a log line: letters, digits, dots, dashes and
    /// underscores, starting with a letter or digit, at most 64 characters.
    /// </summary>
    public static bool IsValidName(string? role) =>
        !string.IsNullOrEmpty(role) && role.Length <= 64 && (char.IsAsciiLetterLower(role[0]) || char.IsAsciiDigit(role[0]))
        && role.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_' or '.');
}

/// <summary>Scopes and resources registered in the identity server.</summary>
public static class PortalScopes
{
    /// <summary>Scope for the host portal's own API. Its access token audience is <see cref="HostPortalResource"/>.</summary>
    public const string HostPortalApi = "host-portal.api";
    public const string HostPortalResource = "host-portal";

    /// <summary>Service to service scope systems use to send audit events and notifications to the host.</summary>
    public const string PortalInternal = "portal.internal";

    /// <summary>
    /// The identity server's own admin API (accounts and their access). The host portal reaches it with an exchanged
    /// token whose audience is <see cref="IdentityAdminResource"/>, and only for users with <see cref="PortalRoles.Admin"/>.
    /// </summary>
    public const string IdentityAdminApi = "identity-admin.api";
    public const string IdentityAdminResource = "identity-admin";

    public const string SystemAApi = "system-a.api";
    public const string SystemAResource = "system-a";
}
