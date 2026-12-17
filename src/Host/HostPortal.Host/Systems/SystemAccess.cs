using Microsoft.AspNetCore.Authorization;

namespace HostPortal.Host.Systems;

/// <summary>The signed-in user may open the system: it is switched on and the user has the role it needs right now.</summary>
public sealed record SystemAccessRequirement(string SystemId) : IAuthorizationRequirement;

/// <summary>
/// Checks <see cref="SystemAccessRequirement"/> against the <see cref="SystemRegistry"/> on every request, so an admin's
/// change to a system's role or a switched-off system takes effect without restarting the host.
/// </summary>
public sealed class SystemAccessHandler(SystemRegistry registry) : AuthorizationHandler<SystemAccessRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SystemAccessRequirement requirement)
    {
        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        var system = await registry.FindAsync(requirement.SystemId, cancellationToken);
        if (system?.Allows(context.User) == true)
            context.Succeed(requirement);
    }
}
