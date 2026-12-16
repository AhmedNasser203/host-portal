using HostPortal.Common.Security;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HostPortal.Identity.Data;

public sealed class ClientsOptions
{
    public const string SectionName = "Clients";

    public HostPortalClient HostPortal { get; set; } = new();
    public List<ServiceClient> Services { get; set; } = [];

    /// <summary>
    /// Systems that accept the portal's OIDC tokens (auth mode <c>BearerToken</c>). Each gets an API scope, and the host
    /// portal may exchange a user's token for a token whose audience is that system. Adding a system is a config change.
    /// </summary>
    public List<ApiResource> ApiResources { get; set; } = [];
}

/// <summary>A system that accepts the portal's tokens: its audience (resource) and the scope that grants access to it.</summary>
public sealed class ApiResource
{
    public string Audience { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class HostPortalClient
{
    public string ClientId { get; set; } = "host-portal";
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Every address the host portal is reached at. Redirect URIs are built from these.</summary>
    public List<string> BaseUrls { get; set; } = [];
}

/// <summary>A system calling portal services as itself (client credentials).</summary>
public sealed class ServiceClient
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public List<string> Scopes { get; set; } = [PortalScopes.PortalInternal];
}

/// <summary>
/// Registers scopes and clients from configuration on start-up (the database is created or migrated just before).
/// Existing clients are updated, so changing a redirect URI in configuration takes effect on restart.
/// </summary>
public sealed class ClientSeeder(IServiceScopeFactory scopeFactory, IOptions<ClientsOptions> options) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var services = scope.ServiceProvider;
        await SeedScopesAsync(services.GetRequiredService<IOpenIddictScopeManager>(), options.Value, cancellationToken);
        await SeedClientsAsync(services.GetRequiredService<IOpenIddictApplicationManager>(), options.Value, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task SeedScopesAsync(IOpenIddictScopeManager manager, ClientsOptions options, CancellationToken cancellationToken)
    {
        var scopes = new List<(string Name, string Display, string Resource)>
        {
            (PortalScopes.HostPortalApi, "Host portal", PortalScopes.HostPortalResource),
            (PortalScopes.PortalInternal, "Portal internal services", PortalScopes.HostPortalResource),
            (PortalScopes.IdentityAdminApi, "Account administration", PortalScopes.IdentityAdminResource),
        };
        scopes.AddRange(options.ApiResources.Select(r => (r.Scope, r.DisplayName, r.Audience)));

        foreach (var (name, display, resource) in scopes)
        {
            var descriptor = new OpenIddictScopeDescriptor { Name = name, DisplayName = display, Resources = { resource } };
            var existing = await manager.FindByNameAsync(name, cancellationToken);
            if (existing is null)
                await manager.CreateAsync(descriptor, cancellationToken);
            else
                await manager.UpdateAsync(existing, descriptor, cancellationToken);
        }
    }

    private static async Task SeedClientsAsync(IOpenIddictApplicationManager manager, ClientsOptions options, CancellationToken cancellationToken)
    {
        var host = options.HostPortal;
        var portal = new OpenIddictApplicationDescriptor
        {
            ClientId = host.ClientId,
            ClientSecret = host.ClientSecret,
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = "Host portal",
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.EndSession,
                Permissions.Endpoints.Token,
                Permissions.Endpoints.Revocation,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.GrantTypes.TokenExchange,
                Permissions.ResponseTypes.Code,
                Permissions.Scopes.Email,
                Permissions.Scopes.Profile,
                Permissions.Scopes.Roles,
                Permissions.Prefixes.Scope + PortalScopes.HostPortalApi,
                // The admin pages trade the admin's token for one meant for this server's admin API.
                Permissions.Prefixes.Scope + PortalScopes.IdentityAdminApi,
                Permissions.Prefixes.Audience + PortalScopes.IdentityAdminResource,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        foreach (var resource in options.ApiResources)
        {
            portal.Permissions.Add(Permissions.Prefixes.Scope + resource.Scope);
            portal.Permissions.Add(Permissions.Prefixes.Audience + resource.Audience);
        }
        foreach (var baseUrl in host.BaseUrls.Select(u => u.TrimEnd('/')))
        {
            portal.RedirectUris.Add(new Uri($"{baseUrl}/signin-oidc"));
            portal.PostLogoutRedirectUris.Add(new Uri($"{baseUrl}/signout-callback-oidc"));
        }
        await UpsertAsync(manager, portal, cancellationToken);

        foreach (var service in options.Services)
        {
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = service.ClientId,
                ClientSecret = service.ClientSecret,
                ClientType = ClientTypes.Confidential,
                DisplayName = service.ClientId,
                Permissions = { Permissions.Endpoints.Token, Permissions.GrantTypes.ClientCredentials },
            };
            foreach (var scope in service.Scopes)
                descriptor.Permissions.Add(Permissions.Prefixes.Scope + scope);
            await UpsertAsync(manager, descriptor, cancellationToken);
        }
    }

    private static async Task UpsertAsync(IOpenIddictApplicationManager manager, OpenIddictApplicationDescriptor descriptor, CancellationToken cancellationToken)
    {
        var existing = await manager.FindByClientIdAsync(descriptor.ClientId!, cancellationToken);
        if (existing is null)
            await manager.CreateAsync(descriptor, cancellationToken);
        else
            await manager.UpdateAsync(existing, descriptor, cancellationToken);
    }
}
