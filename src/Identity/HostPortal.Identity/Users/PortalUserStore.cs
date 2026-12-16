using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HostPortal.Identity.Users;

public sealed class PortalUser
{
    public required string Id { get; init; }
    public required string UserName { get; init; }
    public required string DisplayName { get; init; }
    public string? Email { get; init; }
    public IReadOnlyList<string> Roles { get; init; } = [];
    public bool IsActive { get; init; } = true;
    public string PasswordHash { get; init; } = string.Empty;
}

/// <summary>A user from configuration. Demo only: replace the store with your user directory (database, LDAP, AD).</summary>
public sealed class ConfiguredUser
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public List<string> Roles { get; set; } = [];
    public bool IsActive { get; set; } = true;

    /// <summary>Plain text for the demo users only. It is hashed when the store loads.</summary>
    public string Password { get; set; } = string.Empty;
}

public sealed class UserStoreOptions
{
    public const string SectionName = "Users";
    public List<ConfiguredUser> Users { get; set; } = [];
}

/// <summary>Where the identity server finds users. The only part to swap when connecting a real user directory.</summary>
public interface IPortalUserStore
{
    Task<PortalUser?> FindByIdAsync(string id, CancellationToken cancellationToken);
    Task<PortalUser?> ValidateCredentialsAsync(string userName, string password, CancellationToken cancellationToken);
}

/// <summary>Users loaded from configuration, with passwords hashed in memory using ASP.NET Core Identity's hasher.</summary>
public sealed class ConfiguredUserStore : IPortalUserStore
{
    private readonly IPasswordHasher<PortalUser> _hasher = new PasswordHasher<PortalUser>();
    private readonly Dictionary<string, PortalUser> _byId;
    private readonly Dictionary<string, PortalUser> _byName;

    public ConfiguredUserStore(IOptions<UserStoreOptions> options)
    {
        var users = options.Value.Users.Select(u =>
        {
            var user = new PortalUser
            {
                Id = u.Id,
                UserName = u.UserName,
                DisplayName = string.IsNullOrEmpty(u.DisplayName) ? u.UserName : u.DisplayName,
                Email = u.Email,
                Roles = u.Roles,
                IsActive = u.IsActive,
            };
            return new PortalUser
            {
                Id = user.Id, UserName = user.UserName, DisplayName = user.DisplayName, Email = user.Email,
                Roles = user.Roles, IsActive = user.IsActive, PasswordHash = _hasher.HashPassword(user, u.Password),
            };
        }).ToList();

        _byId = users.ToDictionary(u => u.Id, StringComparer.Ordinal);
        _byName = users.ToDictionary(u => u.UserName, StringComparer.OrdinalIgnoreCase);
    }

    public Task<PortalUser?> FindByIdAsync(string id, CancellationToken cancellationToken) =>
        Task.FromResult(_byId.TryGetValue(id, out var user) && user.IsActive ? user : null);

    public Task<PortalUser?> ValidateCredentialsAsync(string userName, string password, CancellationToken cancellationToken)
    {
        if (!_byName.TryGetValue(userName, out var user) || !user.IsActive)
            return Task.FromResult<PortalUser?>(null);

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        return Task.FromResult(result == PasswordVerificationResult.Failed ? null : user);
    }
}
