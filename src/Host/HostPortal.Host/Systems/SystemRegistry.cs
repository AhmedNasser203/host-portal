using HostPortal.Caching;
using HostPortal.Host.AuditStore;
using HostPortal.Host.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace HostPortal.Host.Systems;

/// <summary>
/// What a portal admin changed about a system, kept in the portal's database. Only the parts people see and who may
/// open the system live here. How the gateway reaches the system (its address, sign-in mode and secrets) stays in
/// configuration, so a stolen admin session cannot point a system somewhere else or read its secrets.
/// A <c>null</c> field means "as configured".
/// </summary>
public sealed class SystemSettings
{
    public required string SystemId { get; init; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? Icon { get; set; }

    /// <summary><c>null</c>: the configured role. Empty: anyone signed in. Anything else: that role.</summary>
    public string? RequiredRole { get; set; }

    /// <summary>A switched-off system is hidden from the menu and the gateway refuses it.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Where the system comes in the menu, lowest first. Systems without one follow, by name.</summary>
    public int? SortOrder { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
    public string? UpdatedByName { get; set; }

    public bool ChangesNothing => Name is null && Description is null && Icon is null && RequiredRole is null && Enabled
        && SortOrder is null;
}

/// <summary>A system as the portal uses it right now: its configuration with the admin's changes on top.</summary>
public sealed record PortalSystem(
    string Id,
    PortalSystemOptions Options,
    string Name,
    string Description,
    string Icon,
    string? RequiredRole,
    bool Enabled,
    int? SortOrder,
    SystemSettings? Settings)
{
    public bool Allows(System.Security.Claims.ClaimsPrincipal user) =>
        Enabled && user.Identity?.IsAuthenticated == true && (string.IsNullOrEmpty(RequiredRole) || user.IsInRole(RequiredRole));

    public bool Allows(IReadOnlyCollection<string> roles) =>
        Enabled && (string.IsNullOrEmpty(RequiredRole) || roles.Contains(RequiredRole));
}

/// <summary>
/// The systems the portal hosts: configuration merged with the admin's changes. The changes are cached (tag
/// <see cref="CacheTag"/>) and the cache is cleared on every change, so the menu and the gateway follow at once on
/// this instance and within <see cref="LocalCacheTime"/> on the others.
/// </summary>
public sealed class SystemRegistry(IOptionsMonitor<PortalOptions> options, IServiceScopeFactory scopes, HybridCache cache)
{
    public const string CacheTag = "portal-systems";
    public static readonly TimeSpan LocalCacheTime = TimeSpan.FromSeconds(30);

    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(10),
        LocalCacheExpiration = LocalCacheTime,
    };

    public async ValueTask<IReadOnlyList<PortalSystem>> GetAllAsync(CancellationToken cancellationToken)
    {
        var settings = await cache.GetOrCreateAsync(
            CacheKeys.For("host-portal", "system-settings"),
            scopes,
            static async (scopes, ct) =>
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
                return await db.SystemSettings.AsNoTracking().ToListAsync(ct);
            },
            CacheOptions,
            tags: [CacheTag],
            cancellationToken: cancellationToken);
        return Merge(options.CurrentValue, settings);
    }

    public async ValueTask<PortalSystem?> FindAsync(string systemId, CancellationToken cancellationToken) =>
        (await GetAllAsync(cancellationToken)).FirstOrDefault(s => string.Equals(s.Id, systemId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Clears the cached changes and every user's cached menu.</summary>
    public ValueTask InvalidateAsync(CancellationToken cancellationToken) => cache.RemoveByTagAsync(CacheTag, cancellationToken);

    /// <summary>Configured systems only: a change for a system that is no longer configured is ignored.</summary>
    public static IReadOnlyList<PortalSystem> Merge(PortalOptions options, IEnumerable<SystemSettings> settings)
    {
        var byId = settings.ToDictionary(s => s.SystemId, StringComparer.OrdinalIgnoreCase);
        return [.. options.Systems.Select(entry =>
        {
            var (id, system) = entry;
            var changes = byId.GetValueOrDefault(id);
            return new PortalSystem(
                id,
                system,
                changes?.Name ?? system.Name,
                changes?.Description ?? system.Description,
                changes?.Icon ?? system.Icon,
                changes?.RequiredRole is { } role ? (role.Length == 0 ? null : role) : NullIfEmpty(system.RequiredRole),
                changes?.Enabled ?? true,
                changes?.SortOrder,
                changes);
        })];
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
