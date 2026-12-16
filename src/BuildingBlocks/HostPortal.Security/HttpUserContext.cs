using System.Security.Claims;
using HostPortal.Common.Security;
using Microsoft.AspNetCore.Http;

namespace HostPortal.Security;

/// <summary>Reads the current user from the request's claims, whichever authentication scheme produced them.</summary>
public sealed class HttpUserContext(IHttpContextAccessor httpContextAccessor) : IUserContext
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public string? UserId => Find(PortalClaimTypes.Subject) ?? Find(ClaimTypes.NameIdentifier);

    public string? UserName =>
        Find(PortalClaimTypes.Name) ?? Find(PortalClaimTypes.PreferredUserName) ?? Find(ClaimTypes.Name);

    public string? Email => Find(PortalClaimTypes.Email) ?? Find(ClaimTypes.Email);

    public IReadOnlyCollection<string> Roles =>
        Principal?.Claims
            .Where(c => c.Type is PortalClaimTypes.Role or ClaimTypes.Role)
            .Select(c => c.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray() ?? [];

    public string? ClientId => Find(PortalClaimTypes.ClientId) ?? Find(PortalClaimTypes.AuthorizedParty);

    public bool IsInRole(string role) => Roles.Contains(role, StringComparer.Ordinal);

    private string? Find(string type) => Principal?.FindFirst(type)?.Value;
}
