namespace HostPortal.Common.Security;

/// <summary>
/// Who is calling, whichever way the request was authenticated (OIDC token, gateway headers or API key).
/// Every system reads the user through this interface so business code never depends on the sign-in method.
/// </summary>
public interface IUserContext
{
    bool IsAuthenticated { get; }

    /// <summary>The stable subject id issued by the identity server (the <c>sub</c> claim).</summary>
    string? UserId { get; }

    string? UserName { get; }
    string? Email { get; }
    IReadOnlyCollection<string> Roles { get; }

    /// <summary>The system or service client acting for the user, when known (the <c>client_id</c>/<c>azp</c> claim).</summary>
    string? ClientId { get; }

    bool IsInRole(string role);
}
