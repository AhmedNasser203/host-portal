using HostPortal.Caching;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Host.Auth;
using HostPortal.Host.Systems;
using Microsoft.Extensions.Caching.Hybrid;

namespace HostPortal.Host.Endpoints;

/// <summary>
/// The admin pages' API: the systems in the menu, people's accounts and access, and the roles to choose from. Only for
/// users with the portal admin role. Changes also need the <c>X-CSRF</c> header that the shell sends.
/// </summary>
public static class AdminEndpoints
{
    public static IHostApplicationBuilder AddPortalAdmin(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<SystemAdminService>();
        builder.Services.AddScoped<IdentityAdminClient>();
        builder.Services.AddHttpClient(IdentityAdminClient.HttpClientName);
        return builder;
    }

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints.MapGroup("/api/admin")
            .RequireAuthorization(PortalAuthSchemes.AdminPolicy)
            .AddEndpointFilter(async (context, next) =>
            {
                var request = context.HttpContext.Request;
                if (!HttpMethods.IsGet(request.Method) && !request.Headers.ContainsKey(PortalHeaders.Csrf))
                    throw new ForbiddenException("The request is missing the X-CSRF header.");
                return await next(context);
            });

        // Systems: what people see in the menu and who may open each one.
        admin.MapGet("/systems", (SystemAdminService systems, CancellationToken ct) => systems.ListAsync(ct));
        admin.MapPut("/systems/{id}", (string id, SystemSettingsUpdate update, SystemAdminService systems, CancellationToken ct) =>
            systems.UpdateAsync(id, update, ct));
        admin.MapDelete("/systems/{id}/settings", (string id, SystemAdminService systems, CancellationToken ct) =>
            systems.ResetAsync(id, ct));

        admin.MapGet("/roles", (SystemAdminService systems, IConfiguration configuration, CancellationToken ct) =>
            systems.KnownRolesAsync(configuration.GetSection("Portal:Roles").Get<string[]>() ?? [], ct));

        // Accounts live in the identity server; these calls go there with the admin's own exchanged token.
        admin.MapGet("/accounts", (string? q, int? page, int? pageSize, HttpContext context, IdentityAdminClient identity) =>
        {
            var query = QueryString.Create(new Dictionary<string, string?>
            {
                ["q"] = q,
                ["page"] = page?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["pageSize"] = pageSize?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }.Where(p => p.Value is not null));
            return identity.SendAsync(context, HttpMethod.Get, "api/admin/accounts" + query);
        });

        admin.MapGet("/accounts/{id}", (string id, HttpContext context, IdentityAdminClient identity) =>
            identity.SendAsync(context, HttpMethod.Get, $"api/admin/accounts/{IdentityAdminClient.Segment(id)}"));

        admin.MapPut("/accounts/{id}/access", async (string id, AccountAccessUpdate change, HttpContext context,
            IdentityAdminClient identity, HybridCache cache) =>
        {
            var result = await identity.SendAsync(context, HttpMethod.Put, $"api/admin/accounts/{IdentityAdminClient.Segment(id)}/access", change);
            // The person's cached menu and system tokens were built from their old access.
            await cache.RemoveByTagAsync(CacheTags.User(id), context.RequestAborted);
            return result;
        });

        // The provider's key goes in the query string: a directory's key can hold a slash, which a path segment cannot.
        admin.MapDelete("/accounts/{id}/logins", async (string id, string provider, string key,
            HttpContext context, IdentityAdminClient identity, HybridCache cache) =>
        {
            var query = QueryString.Create(new Dictionary<string, string?> { ["provider"] = provider, ["key"] = key });
            var result = await identity.SendAsync(context, HttpMethod.Delete,
                $"api/admin/accounts/{IdentityAdminClient.Segment(id)}/logins{query}");
            await cache.RemoveByTagAsync(CacheTags.User(id), context.RequestAborted);
            return result;
        });

        return endpoints;
    }
}

/// <summary>Whether the account may sign in, and the roles an admin gives it on top of its sign-ins.</summary>
public sealed record AccountAccessUpdate(bool IsActive, IReadOnlyList<string>? GrantedRoles);
