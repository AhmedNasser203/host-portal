namespace HostPortal.Common.Security;

/// <summary>HTTP headers shared by the gateway and the systems behind it.</summary>
public static class PortalHeaders
{
    public const string CorrelationId = "X-Correlation-Id";

    /// <summary>Prefix of every identity header the gateway adds. The gateway removes any incoming header with this prefix.</summary>
    public const string IdentityPrefix = "X-Portal-";
    public const string UserId = "X-Portal-User-Id";
    public const string UserName = "X-Portal-User-Name";
    public const string UserEmail = "X-Portal-User-Email";
    public const string UserRoles = "X-Portal-User-Roles";
    public const string Timestamp = "X-Portal-Timestamp";
    public const string Signature = "X-Portal-Signature";
    public const string SystemId = "X-Portal-System";

    public const string ApiKey = "X-Api-Key";

    /// <summary>Anti forgery header the shell sends with every state changing call to the BFF.</summary>
    public const string Csrf = "X-CSRF";
}
