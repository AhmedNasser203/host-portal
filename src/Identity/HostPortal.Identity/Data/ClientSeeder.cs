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

    /// <summary>Resources the host portal may exchange a user's token for (one per system that accepts OIDC tokens).</summary>
    public List<string> ExchangeAudiences { get; set; } = [PortalScopes.SystemAResource];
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
/// Creates the database and registers scopes and clients from configuration on start-up.
/// Existing clients are updated, so changing a redirect URI in configuration takes effect on restart.
/// </summary>
public sealed class ClientSeeder(IServiceScopeFactory scopeFactory, IOptions<ClientsOptions> options) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var services = scope.ServiceProvider;
        await services.GetRequiredService<IdentityDbContext>().Database.EnsureCreatedAsync(cancellationToken);

        await SeedScopesAsync(services.GetRequiredService<IOpenIddictScopeManager>(), cancellationToken);
        await SeedClientsAsync(services.GetRequiredService<IOpenIddictApplicationManager>(), options.Value, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task SeedScopesAsync(IOpenIddictScopeManager manager, CancellationToken cancellationToken)
    {
        var scopes = new[]
        {
            (Name: PortalScopes.HostPortalApi, Display: "Host portal", Resource: PortalScopes.HostPortalResource),
            (Name: PortalScopes.PortalInternal, Display: "Portal internal services", Resource: PortalScopes.HostPortalResource),
            (Name: PortalScopes.SystemAApi, Display: "System A", Resource: PortalScopes.SystemAResource),
        };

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
                Permissions.Prefixes.Scope + PortalScopes.SystemAApi,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        foreach (var audience in options.ExchangeAudiences)
            portal.Permissions.Add(Permissions.Prefixes.Audience + audience);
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
