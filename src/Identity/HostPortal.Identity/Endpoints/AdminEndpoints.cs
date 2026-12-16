using System.Security.Claims;
using HostPortal.Audit;
using HostPortal.Common.Paging;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Identity.Users;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;

namespace HostPortal.Identity.Endpoints;

/// <summary>
/// The admin API for accounts. Only the host portal calls it, with a token it exchanged for the signed-in admin: the
/// audience is <c>identity-admin</c>, the scope <c>identity-admin.api</c>, and the user must have the portal admin role.
/// The token's roles come from the database at the moment of the exchange, so a removed admin loses access at once.
/// </summary>
public static class AdminEndpoints
{
    public const string Policy = "identity-admin";

    public static IServiceCollection AddIdentityAdmin(this IServiceCollection services)
    {
        services.AddScoped<AccountAdminService>();
        services.AddAuthorizationBuilder().AddPolicy(Policy, policy => policy
            .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireClaim(PortalClaimTypes.Role, PortalRoles.Admin)
            .RequireAssertion(context => context.User.HasScope(PortalScopes.IdentityAdminApi)));
        return services;
    }

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints.MapGroup("/api/admin/accounts").RequireAuthorization(Policy);

        admin.MapGet("/", (string? q, int? page, int? pageSize, AccountAdminService service, CancellationToken ct) =>
            service.ListAsync(q, new PageRequest(page ?? 1, pageSize ?? PageRequest.DefaultPageSize), ct));

        admin.MapGet("/{id}", async (string id, AccountAdminService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) ?? throw new NotFoundException("There is no account with this id."));

        admin.MapPut("/{id}/access", async (string id, AccountAccessChange change, ClaimsPrincipal user,
            AccountAdminService service, CancellationToken ct) =>
        {
            var result = await service.SetAccessAsync(id, change, Actor(user), ct);
            return result.Outcome switch
            {
                AccessChangeOutcome.Changed or AccessChangeOutcome.Unchanged => Results.Ok(result.Account),
                AccessChangeOutcome.NotFound => throw new NotFoundException("There is no account with this id."),
                AccessChangeOutcome.InvalidRole => throw new ValidationException(nameof(change.GrantedRoles), result.Detail!),
                _ => throw new ConflictException(result.Detail!),
            };
        });

        // The provider's key is in the query string, because a directory's key can hold a slash.
        admin.MapDelete("/{id}/logins", async (string id, string provider, string key,
            ClaimsPrincipal user, AccountAdminService service, CancellationToken ct) =>
        {
            return await service.UnlinkAsync(id, provider, key, Actor(user), ct) switch
            {
                UnlinkOutcome.Unlinked => Results.Ok(await service.GetAsync(id, ct)),
                UnlinkOutcome.LastSignIn => throw new ConflictException(
                    "This is the account's only way to sign in. Link another one first, or switch the account off instead."),
                _ => throw new NotFoundException("This sign-in is not linked to the account."),
            };
        });

        return endpoints;
    }

    private static AuditActor Actor(ClaimsPrincipal user) =>
        new(user.FindFirstValue(PortalClaimTypes.Subject) ?? "unknown", user.FindFirstValue(PortalClaimTypes.Name));
}
