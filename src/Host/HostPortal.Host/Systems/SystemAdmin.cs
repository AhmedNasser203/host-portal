using System.Text.RegularExpressions;
using HostPortal.Audit;
using HostPortal.Common.Contracts;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Host.AuditStore;
using HostPortal.Host.Configuration;

namespace HostPortal.Host.Systems;

/// <summary>What an admin sends to change a system: the whole visible state, as the admin page shows it.</summary>
public sealed record SystemSettingsUpdate(
    string Name,
    string? Description,
    string Icon,

    /// <summary>Empty or <c>null</c>: anyone signed in may open the system.</summary>
    string? RequiredRole,
    bool Enabled,
    int? SortOrder);

/// <summary>A system as the admin page shows it: what people see, who may open it, and (read only) how it is reached.</summary>
public sealed record AdminSystemView(
    string Id,
    string Name,
    string Description,
    string Icon,
    string? RequiredRole,
    bool Enabled,
    int? SortOrder,
    AdminSystemDefaults Configured,
    AdminSystemConnection Connection,
    bool Customized,
    DateTimeOffset? UpdatedAtUtc,
    string? UpdatedByName);

/// <summary>The values from configuration, which <c>Reset</c> goes back to.</summary>
public sealed record AdminSystemDefaults(string Name, string Description, string Icon, string? RequiredRole);

/// <summary>How the gateway reaches the system. Changed in configuration only; secrets are never sent, only whether one is set.</summary>
public sealed record AdminSystemConnection(
    SystemAuthMode AuthMode,
    string Destination,
    string EntryPath,
    SystemFrontendType FrontendType,
    bool RequireCsrfHeader,
    string? Audience,
    string? Scope,
    bool SecretConfigured);

public static partial class SystemSettingsRules
{
    public const int MaxNameLength = 80;
    public const int MaxDescriptionLength = 300;
    public const int MaxSortOrder = 1000;

    public static Dictionary<string, string[]> Validate(SystemSettingsUpdate update)
    {
        var errors = new Dictionary<string, string[]>();
        var name = update.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > MaxNameLength)
            errors[nameof(update.Name)] = [$"Give the system a name of 1 to {MaxNameLength} characters."];
        if ((update.Description?.Trim().Length ?? 0) > MaxDescriptionLength)
            errors[nameof(update.Description)] = [$"Keep the description to {MaxDescriptionLength} characters."];
        if (update.Icon is null || !IconName().IsMatch(update.Icon))
            errors[nameof(update.Icon)] = ["Use an icon name: lower-case letters, digits and dashes."];
        if (!string.IsNullOrEmpty(update.RequiredRole) && !PortalRoles.IsValidName(update.RequiredRole))
            errors[nameof(update.RequiredRole)] = ["Use a role name: lower-case letters, digits, dots, dashes and underscores."];
        if (update.SortOrder is < -MaxSortOrder or > MaxSortOrder)
            errors[nameof(update.SortOrder)] = [$"Use a position between -{MaxSortOrder} and {MaxSortOrder}."];
        return errors;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,31}$")]
    private static partial Regex IconName();
}

/// <summary>Reads and changes what admins may change about systems. Every change is audited in the same save.</summary>
public sealed class SystemAdminService(PortalDbContext db, SystemRegistry registry, IAuditLogger audit, IUserContext user,
    TimeProvider time)
{
    public async Task<IReadOnlyList<AdminSystemView>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await registry.GetAllAsync(cancellationToken)).OrderBy(s => s.SortOrder ?? int.MaxValue)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(View)];

    public async Task<AdminSystemView> UpdateAsync(string systemId, SystemSettingsUpdate update, CancellationToken cancellationToken)
    {
        var system = await FindAsync(systemId, cancellationToken);
        var errors = SystemSettingsRules.Validate(update);
        if (errors.Count > 0)
            throw new ValidationException(errors);

        var configured = system.Options;
        var settings = await db.SystemSettings.FindAsync([system.Id], cancellationToken);
        var isNew = settings is null;
        settings ??= new SystemSettings { SystemId = system.Id };

        // Only what differs from configuration is kept, so a later configuration change still reaches the other fields.
        var name = update.Name.Trim();
        var description = update.Description?.Trim() ?? string.Empty;
        var role = string.IsNullOrEmpty(update.RequiredRole) ? string.Empty : update.RequiredRole;
        settings.Name = name == configured.Name ? null : name;
        settings.Description = description == configured.Description ? null : description;
        settings.Icon = update.Icon == configured.Icon ? null : update.Icon;
        settings.RequiredRole = role == (configured.RequiredRole ?? string.Empty) ? null : role;
        settings.Enabled = update.Enabled;
        settings.SortOrder = update.SortOrder;

        var changed = Changes(system, name, description, update.Icon, NullIfEmpty(role), update.Enabled, update.SortOrder);
        if (changed.Count == 0)
            return View(system);

        settings.UpdatedAtUtc = time.GetUtcNow();
        settings.UpdatedBy = user.UserId;
        settings.UpdatedByName = user.UserName;
        if (settings.ChangesNothing)
        {
            if (!isNew)
                db.SystemSettings.Remove(settings);
        }
        else if (isNew)
        {
            db.SystemSettings.Add(settings);
        }

        audit.Record("system.settings_changed", "system", system.Id, data: changed, actor: Actor());
        await db.SaveChangesAsync(cancellationToken);
        await registry.InvalidateAsync(cancellationToken);
        return View((await registry.FindAsync(system.Id, cancellationToken))!);
    }

    /// <summary>Drops every change, so the system is exactly as configured again.</summary>
    public async Task<AdminSystemView> ResetAsync(string systemId, CancellationToken cancellationToken)
    {
        var system = await FindAsync(systemId, cancellationToken);
        var settings = await db.SystemSettings.FindAsync([system.Id], cancellationToken);
        if (settings is null)
            return View(system);

        db.SystemSettings.Remove(settings);
        audit.Record("system.settings_reset", "system", system.Id, actor: Actor());
        await db.SaveChangesAsync(cancellationToken);
        await registry.InvalidateAsync(cancellationToken);
        return View((await registry.FindAsync(system.Id, cancellationToken))!);
    }

    /// <summary>The roles an admin can pick from: those systems require, the admin role, and any listed in <c>Portal:Roles</c>.</summary>
    public async Task<IReadOnlyList<string>> KnownRolesAsync(IEnumerable<string> configuredRoles, CancellationToken cancellationToken)
    {
        var systems = await registry.GetAllAsync(cancellationToken);
        return [.. systems.SelectMany(s => new[] { s.RequiredRole, s.Options.RequiredRole })
            .Append(PortalRoles.Admin)
            .Concat(configuredRoles)
            .Where(PortalRoles.IsValidName)
            .Select(r => r!)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    private async Task<PortalSystem> FindAsync(string systemId, CancellationToken cancellationToken) =>
        await registry.FindAsync(systemId, cancellationToken) ?? throw new NotFoundException("There is no system with this id.");

    private AuditActor? Actor() => user.UserId is { } id ? new AuditActor(id, user.UserName) : null;

    private static Dictionary<string, string?> Changes(PortalSystem before, string name, string description, string icon,
        string? role, bool enabled, int? sortOrder)
    {
        var changes = new Dictionary<string, string?>();
        if (before.Name != name) changes["name"] = name;
        if (before.Description != description) changes["description"] = description;
        if (before.Icon != icon) changes["icon"] = icon;
        if (before.RequiredRole != role) changes["requiredRole"] = role ?? "(anyone signed in)";
        if (before.Enabled != enabled) changes["enabled"] = enabled ? "true" : "false";
        if (before.SortOrder != sortOrder) changes["sortOrder"] = sortOrder?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return changes;
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    public static AdminSystemView View(PortalSystem system)
    {
        var options = system.Options;
        var secret = options.AuthMode switch
        {
            SystemAuthMode.TrustedHeaders => !string.IsNullOrEmpty(options.SharedSecret),
            SystemAuthMode.ApiKey => !string.IsNullOrEmpty(options.ApiKey),
            _ => false,
        };
        return new AdminSystemView(
            system.Id, system.Name, system.Description, system.Icon, system.RequiredRole, system.Enabled, system.SortOrder,
            new AdminSystemDefaults(options.Name, options.Description, options.Icon, NullIfEmpty(options.RequiredRole ?? string.Empty)),
            new AdminSystemConnection(options.AuthMode, options.Destination, options.EntryPath, options.Frontend.Type,
                options.RequireCsrfHeader, options.Audience, options.Scope, secret),
            system.Settings is not null,
            system.Settings?.UpdatedAtUtc,
            system.Settings?.UpdatedByName);
    }
}
