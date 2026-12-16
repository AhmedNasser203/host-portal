using System.Collections.Immutable;
using System.Security.Claims;
using HostPortal.Common.Security;
using HostPortal.Identity.Users;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HostPortal.Identity.Endpoints;

/// <summary>Builds the claims for a user and decides which token each claim goes into.</summary>
internal static class ClaimsFactory
{
    public static ClaimsIdentity CreateUserIdentity(PortalUser user, string authenticationType)
    {
        var identity = new ClaimsIdentity(authenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id)
            .SetClaim(Claims.Name, user.DisplayName)
            .SetClaim(Claims.PreferredUsername, user.UserName)
            .SetClaim(Claims.Email, user.Email)
            .SetClaims(Claims.Role, [.. user.Roles]);
        return identity;
    }

    /// <summary>
    /// The subject always goes everywhere. Profile, email and role claims go into the access token so systems can use
    /// them, and into the identity token only when the matching scope was granted.
    /// </summary>
    public static void SetDestinations(ClaimsIdentity identity)
    {
        identity.SetDestinations(claim => claim.Type switch
        {
            Claims.Subject => [Destinations.AccessToken, Destinations.IdentityToken],
            Claims.Name or Claims.PreferredUsername when identity.HasScope(Scopes.Profile)
                => [Destinations.AccessToken, Destinations.IdentityToken],
            Claims.Email when identity.HasScope(Scopes.Email) => [Destinations.AccessToken, Destinations.IdentityToken],
            Claims.Role when identity.HasScope(Scopes.Roles) => [Destinations.AccessToken, Destinations.IdentityToken],
            Claims.Name or Claims.PreferredUsername or Claims.Email or Claims.Role => [Destinations.AccessToken],
            _ => [Destinations.AccessToken],
        });
    }

    /// <summary>Resources (audiences) that match the granted scopes, read from the scope registrations.</summary>
    public static async Task<ImmutableArray<string>> ResourcesForAsync(
        IOpenIddictScopeManager scopes, ImmutableArray<string> grantedScopes, CancellationToken cancellationToken)
    {
        var resources = new List<string>();
        await foreach (var resource in scopes.ListResourcesAsync(grantedScopes, cancellationToken))
            resources.Add(resource);
        return [.. resources.Distinct(StringComparer.Ordinal)];
    }

    public static IEnumerable<string> PortalRolesOf(ClaimsPrincipal principal) =>
        principal.FindAll(PortalClaimTypes.Role).Select(c => c.Value);
}
