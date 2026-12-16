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
}

/// <summary>Scopes and resources registered in the identity server.</summary>
public static class PortalScopes
{
    /// <summary>Scope for the host portal's own API. Its access token audience is <see cref="HostPortalResource"/>.</summary>
    public const string HostPortalApi = "host-portal.api";
    public const string HostPortalResource = "host-portal";

    /// <summary>Service to service scope systems use to send audit events and notifications to the host.</summary>
    public const string PortalInternal = "portal.internal";

    public const string SystemAApi = "system-a.api";
    public const string SystemAResource = "system-a";
}
