using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using HostPortal.Identity.Data;

namespace HostPortal.Identity.Users;

/// <summary>The user as tokens describe them.</summary>
public sealed class PortalUser
{
    public required string Id { get; init; }
    public required string UserName { get; init; }
    public required string DisplayName { get; init; }
    public string? Email { get; init; }
    public IReadOnlyList<string> Roles { get; init; } = [];
    public bool IsActive { get; init; } = true;
}

/// <summary>Looks up a signed-in user for each token the identity server issues.</summary>
public interface IPortalUserStore
{
    Task<PortalUser?> FindByIdAsync(string id, CancellationToken cancellationToken);
}

/// <summary>Users are portal accounts in the identity database; a switched-off account gets no new tokens.</summary>
public sealed class AccountUserStore(IdentityDbContext db) : IPortalUserStore
{
    public async Task<PortalUser?> FindByIdAsync(string id, CancellationToken cancellationToken)
    {
        var account = await db.Accounts.AsNoTracking().Include(a => a.Logins).Include(a => a.RoleGrants).AsSplitQuery()
            .SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        return account is { IsActive: true } ? account.ToUser() : null;
    }
}

/// <summary>The answer from a source that checks a user name and password.</summary>
public sealed record PasswordCheckResult
{
    public ExternalIdentity? Identity { get; init; }
    public SignInPolicy Policy { get; init; } = new();

    /// <summary>The source could not be asked (for example the directory is down), so a failure is not the user's fault.</summary>
    public bool Unavailable { get; init; }

    public static PasswordCheckResult NoMatch { get; } = new();
}

/// <summary>Something that can check a user name and password: the company directory, or the demo users.</summary>
public interface IPasswordSignInSource
{
    string Provider { get; }
    Task<PasswordCheckResult> CheckAsync(string userName, string password, CancellationToken cancellationToken);
}

/// <summary>Asks each password source in turn (the directory first) and returns the first that knows the user.</summary>
public sealed class PasswordSignIn(IEnumerable<IPasswordSignInSource> sources)
{
    public bool HasSources => sources.Any();

    public async Task<PasswordCheckResult> CheckAsync(string userName, string password, CancellationToken cancellationToken)
    {
        // An empty password would be an anonymous bind in LDAP, which "succeeds" without checking anything.
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return PasswordCheckResult.NoMatch;

        var unavailable = false;
        foreach (var source in sources)
        {
            var result = await source.CheckAsync(userName.Trim(), password, cancellationToken);
            if (result.Identity is not null)
                return result;
            unavailable |= result.Unavailable;
        }
        return unavailable ? new PasswordCheckResult { Unavailable = true } : PasswordCheckResult.NoMatch;
    }
}

/// <summary>A user from configuration. Demo only: real people come from the company directory or an outside provider.</summary>
public sealed class ConfiguredUser
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public List<string> Roles { get; set; } = [];
    public bool IsActive { get; set; } = true;

    /// <summary>Plain text for the demo users only. It is hashed when the source loads.</summary>
    public string Password { get; set; } = string.Empty;
}

public sealed class UserStoreOptions
{
    public const string SectionName = "Users";
    public List<ConfiguredUser> Users { get; set; } = [];
}

/// <summary>
/// The demo users from configuration (provider <c>local</c>). Their portal accounts keep the ids from configuration,
/// so the demo data in the systems still matches them.
/// </summary>
public sealed class ConfiguredUserSource : IPasswordSignInSource
{
    public const string ProviderName = "local";

    private readonly PasswordHasher<ConfiguredUser> _hasher = new();
    private readonly Dictionary<string, (ConfiguredUser User, string Hash)> _byName;

    public ConfiguredUserSource(IOptions<UserStoreOptions> options) =>
        _byName = options.Value.Users.ToDictionary(u => u.UserName, u => (u, _hasher.HashPassword(u, u.Password)),
            StringComparer.OrdinalIgnoreCase);

    public string Provider => ProviderName;

    public Task<PasswordCheckResult> CheckAsync(string userName, string password, CancellationToken cancellationToken)
    {
        if (!_byName.TryGetValue(userName, out var entry) || !entry.User.IsActive
            || _hasher.VerifyHashedPassword(entry.User, entry.Hash, password) == PasswordVerificationResult.Failed)
            return Task.FromResult(PasswordCheckResult.NoMatch);

        var user = entry.User;
        return Task.FromResult(new PasswordCheckResult
        {
            Identity = new ExternalIdentity
            {
                Provider = ProviderName,
                ProviderKey = user.Id,
                UserName = user.UserName,
                DisplayName = string.IsNullOrEmpty(user.DisplayName) ? user.UserName : user.DisplayName,
                Email = user.Email,
                EmailVerified = true,
                Roles = user.Roles,
            },
            Policy = new SignInPolicy { CreateAccounts = true, AccountId = user.Id },
        });
    }
}
