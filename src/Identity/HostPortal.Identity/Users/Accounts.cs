using Microsoft.EntityFrameworkCore;

namespace HostPortal.Identity.Users;

/// <summary>
/// A person in the portal. The id is the <c>sub</c> claim every system sees, so it never changes, whichever way the
/// person signs in. Each way in (the company directory, an outside identity provider, a demo user) is an
/// <see cref="AccountLogin"/> linked to the account.
/// </summary>
public sealed class PortalAccount
{
    public required string Id { get; init; }
    public required string UserName { get; set; }
    public required string DisplayName { get; set; }
    public string? Email { get; set; }

    /// <summary>Upper-case email, for matching an outside sign-in to an existing account.</summary>
    public string? NormalizedEmail { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset? LastSignInAtUtc { get; set; }
    public List<AccountLogin> Logins { get; init; } = [];

    /// <summary>Roles a portal admin gave the account directly, on top of what its sign-ins grant.</summary>
    public List<AccountRoleGrant> RoleGrants { get; init; } = [];

    /// <summary>The account's roles: everything its linked sign-ins grant, plus the roles an admin gave it.</summary>
    public IReadOnlyList<string> Roles =>
        [.. Logins.SelectMany(l => l.Roles).Concat(RoleGrants.Select(g => g.Role))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    public void SetEmail(string? email)
    {
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        NormalizedEmail = Email?.ToUpperInvariant();
    }

    public PortalUser ToUser() => new()
    {
        Id = Id, UserName = UserName, DisplayName = DisplayName, Email = Email, Roles = Roles, IsActive = IsActive,
    };
}

/// <summary>One way of signing in to an account: which provider, and the provider's stable id for the person.</summary>
public sealed class AccountLogin
{
    /// <summary><c>ldap</c>, <c>local</c>, or the name of an outside provider from <c>ExternalProviders</c>.</summary>
    public required string Provider { get; init; }

    /// <summary>The provider's id for the person: the directory's object id, or the outside provider's <c>sub</c>.</summary>
    public required string ProviderKey { get; init; }

    public required string AccountId { get; set; }
    public PortalAccount Account { get; set; } = null!;

    /// <summary>How the person is known at the provider (user name or email), for display.</summary>
    public string? ProviderUserName { get; set; }

    /// <summary>Roles this sign-in grants, refreshed from the provider each time it is used.</summary>
    public List<string> Roles { get; set; } = [];

    public DateTimeOffset LinkedAtUtc { get; init; }
    public DateTimeOffset? LastUsedAtUtc { get; set; }
}

/// <summary>A role a portal admin gave an account. It stays until an admin takes it away, whatever the sign-ins say.</summary>
public sealed class AccountRoleGrant
{
    public required string AccountId { get; init; }
    public required string Role { get; init; }
    public DateTimeOffset GrantedAtUtc { get; init; }

    /// <summary>The account id of the admin who gave it.</summary>
    public string? GrantedBy { get; init; }
}

/// <summary>Who a sign-in source says the person is. Nothing here is trusted until the source has verified it.</summary>
public sealed record ExternalIdentity
{
    public required string Provider { get; init; }
    public required string ProviderKey { get; init; }
    public required string UserName { get; init; }
    public required string DisplayName { get; init; }
    public string? Email { get; init; }

    /// <summary>True only when the provider says it checked the email address.</summary>
    public bool EmailVerified { get; init; }

    public IReadOnlyList<string> Roles { get; init; } = [];
}

/// <summary>What a sign-in source allows when the person has no account linked to it yet.</summary>
public sealed record SignInPolicy
{
    /// <summary>Create a new account for a person seen for the first time.</summary>
    public bool CreateAccounts { get; init; }

    /// <summary>
    /// Link to the one existing account with the same email, when the provider verified the email. Off by default:
    /// it is only safe when the provider is trusted to verify addresses in your domain.
    /// </summary>
    public bool AutoLinkByVerifiedEmail { get; init; }

    /// <summary>Fixed account id for a new account (the demo users keep the ids from configuration).</summary>
    public string? AccountId { get; init; }
}

internal static class AccountModel
{
    public static ModelBuilder AddPortalAccounts(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PortalAccount>(account =>
        {
            account.ToTable("portal_accounts");
            account.HasKey(a => a.Id);
            account.Property(a => a.Id).HasMaxLength(64);
            account.Property(a => a.UserName).HasMaxLength(256);
            account.Property(a => a.DisplayName).HasMaxLength(256);
            account.Property(a => a.Email).HasMaxLength(256);
            account.Property(a => a.NormalizedEmail).HasMaxLength(256);
            account.HasIndex(a => a.UserName);
            account.HasIndex(a => a.NormalizedEmail);
            account.Ignore(a => a.Roles);
            account.HasMany(a => a.Logins).WithOne(l => l.Account).HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Cascade);
            account.HasMany(a => a.RoleGrants).WithOne().HasForeignKey(g => g.AccountId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AccountRoleGrant>(grant =>
        {
            grant.ToTable("account_role_grants");
            grant.HasKey(g => new { g.AccountId, g.Role });
            grant.Property(g => g.AccountId).HasMaxLength(64);
            grant.Property(g => g.Role).HasMaxLength(64);
            grant.Property(g => g.GrantedBy).HasMaxLength(64);
        });
        modelBuilder.Entity<AccountLogin>(login =>
        {
            login.ToTable("account_logins");
            login.HasKey(l => new { l.Provider, l.ProviderKey });
            login.Property(l => l.Provider).HasMaxLength(64);
            login.Property(l => l.ProviderKey).HasMaxLength(256);
            login.Property(l => l.AccountId).HasMaxLength(64);
            login.Property(l => l.ProviderUserName).HasMaxLength(256);
            login.HasIndex(l => l.AccountId);
        });
        return modelBuilder;
    }
}
