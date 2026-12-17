using HostPortal.Audit;
using HostPortal.Identity.Data;
using Microsoft.EntityFrameworkCore;

namespace HostPortal.Identity.Users;

public enum SignInOutcome
{
    /// <summary>The person has an account; sign them in.</summary>
    SignedIn,

    /// <summary>Nobody is linked to this sign-in yet, and the source may not create accounts: ask the person to link it.</summary>
    NeedsLink,

    /// <summary>The account exists but is switched off.</summary>
    Disabled,
}

public sealed record AccountSignInResult(SignInOutcome Outcome, PortalAccount? Account = null);

public enum LinkOutcome { Linked, AlreadyLinked, LinkedToAnotherAccount, AccountNotFound }

public enum UnlinkOutcome { Unlinked, NotLinked, LastSignIn }

/// <summary>
/// Finds, creates and links portal accounts. Every change is written to the audit outbox in the same save, so an
/// account is never created or linked without its audit record.
/// </summary>
public sealed class AccountService(IdentityDbContext db, IAuditLogger audit, TimeProvider time)
{
    public Task<PortalAccount?> FindAsync(string accountId, CancellationToken cancellationToken) =>
        db.Accounts.Include(a => a.Logins).Include(a => a.RoleGrants).AsSplitQuery()
            .SingleOrDefaultAsync(a => a.Id == accountId, cancellationToken);

    /// <summary>
    /// Called after a source has verified the person: signs them in to the linked account, links or creates one when
    /// <paramref name="policy"/> allows, or says that the person has to link it themselves.
    /// </summary>
    public async Task<AccountSignInResult> SignInAsync(ExternalIdentity identity, SignInPolicy policy, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var login = await db.AccountLogins.Include(l => l.Account).ThenInclude(a => a.Logins)
            .Include(l => l.Account).ThenInclude(a => a.RoleGrants).AsSplitQuery()
            .SingleOrDefaultAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.ProviderKey, cancellationToken);

        if (login is not null)
        {
            if (!login.Account.IsActive)
                return new(SignInOutcome.Disabled, login.Account);
            Refresh(login, identity, now);
            login.Account.LastSignInAtUtc = now;
            await db.SaveChangesAsync(cancellationToken);
            return new(SignInOutcome.SignedIn, login.Account);
        }

        if (policy.AccountId is not null && await FindAsync(policy.AccountId, cancellationToken) is { } fixedAccount)
            return await LinkAndSignInAsync(fixedAccount, identity, "same account id", now, cancellationToken);

        if (policy.AutoLinkByVerifiedEmail && identity.EmailVerified && !string.IsNullOrWhiteSpace(identity.Email))
        {
            var email = identity.Email.Trim().ToUpperInvariant();
            var matches = await db.Accounts.Include(a => a.Logins).Include(a => a.RoleGrants).AsSplitQuery()
                .Where(a => a.NormalizedEmail == email)
                .Take(2).ToListAsync(cancellationToken);
            // Only an unambiguous match: two accounts with one email means a person has to decide.
            if (matches is [{ IsActive: true } match])
                return await LinkAndSignInAsync(match, identity, "verified email", now, cancellationToken);
        }

        if (!policy.CreateAccounts)
            return new(SignInOutcome.NeedsLink);

        var account = await CreateAsync(identity, policy.AccountId, cancellationToken);
        return new(SignInOutcome.SignedIn, account);
    }

    /// <summary>Creates an account for a person the source has verified, with that sign-in linked.</summary>
    public async Task<PortalAccount> CreateAsync(ExternalIdentity identity, string? accountId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var account = new PortalAccount
        {
            Id = accountId ?? Guid.CreateVersion7().ToString(),
            UserName = identity.UserName,
            DisplayName = identity.DisplayName,
            CreatedAtUtc = now,
            LastSignInAtUtc = now,
        };
        account.SetEmail(identity.Email);
        account.Logins.Add(NewLogin(account, identity, now));
        db.Accounts.Add(account);
        audit.Record("account.created", "account", account.Id, data: Describe(identity),
            actor: new AuditActor(account.Id, account.DisplayName));
        await db.SaveChangesAsync(cancellationToken);
        return account;
    }

    /// <summary>Adds a sign-in to an account. The caller must already have proved the person owns the account.</summary>
    public async Task<LinkOutcome> LinkAsync(string accountId, ExternalIdentity identity, CancellationToken cancellationToken)
    {
        var existing = await db.AccountLogins
            .SingleOrDefaultAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.ProviderKey, cancellationToken);
        if (existing is not null)
        {
            if (existing.AccountId == accountId)
                return LinkOutcome.AlreadyLinked;
            audit.Record("account.linked", "account", accountId, AuditOutcome.Failure,
                new Dictionary<string, string?>(Describe(identity)) { ["reason"] = "linked to another account" });
            await db.SaveChangesAsync(cancellationToken);
            return LinkOutcome.LinkedToAnotherAccount;
        }

        var account = await FindAsync(accountId, cancellationToken);
        if (account is null)
            return LinkOutcome.AccountNotFound;
        account.Logins.Add(NewLogin(account, identity, time.GetUtcNow()));
        audit.Record("account.linked", "account", account.Id, data: Describe(identity));
        await db.SaveChangesAsync(cancellationToken);
        return LinkOutcome.Linked;
    }

    /// <summary>Removes a sign-in from an account. The last one stays, so nobody locks themselves out.</summary>
    public async Task<UnlinkOutcome> UnlinkAsync(string accountId, string provider, string providerKey, CancellationToken cancellationToken,
        AuditActor? actor = null)
    {
        var account = await FindAsync(accountId, cancellationToken);
        var login = account?.Logins.SingleOrDefault(l => l.Provider == provider && l.ProviderKey == providerKey);
        if (account is null || login is null)
            return UnlinkOutcome.NotLinked;
        if (account.Logins.Count == 1)
            return UnlinkOutcome.LastSignIn;

        account.Logins.Remove(login);
        db.AccountLogins.Remove(login);
        audit.Record("account.unlinked", "account", account.Id, data: new Dictionary<string, string?>
        {
            ["provider"] = login.Provider,
            ["providerUserName"] = login.ProviderUserName,
        }, actor: actor);
        await db.SaveChangesAsync(cancellationToken);
        return UnlinkOutcome.Unlinked;
    }

    private async Task<AccountSignInResult> LinkAndSignInAsync(PortalAccount account, ExternalIdentity identity, string reason,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!account.IsActive)
            return new(SignInOutcome.Disabled, account);
        account.Logins.Add(NewLogin(account, identity, now));
        account.LastSignInAtUtc = now;
        audit.Record("account.linked", "account", account.Id,
            data: new Dictionary<string, string?>(Describe(identity)) { ["reason"] = reason },
            actor: new AuditActor(account.Id, account.DisplayName));
        await db.SaveChangesAsync(cancellationToken);
        return new(SignInOutcome.SignedIn, account);
    }

    /// <summary>The directory or provider is the source of truth for the person's name, email and roles from it.</summary>
    private static void Refresh(AccountLogin login, ExternalIdentity identity, DateTimeOffset now)
    {
        login.Roles = [.. identity.Roles];
        login.ProviderUserName = identity.UserName;
        login.LastUsedAtUtc = now;
        var account = login.Account;
        if (account.Logins.Count == 1)
        {
            // With a single sign-in there is only one source, so the account follows it. With several, the first stays.
            account.DisplayName = identity.DisplayName;
            account.SetEmail(identity.Email ?? account.Email);
        }
    }

    private static AccountLogin NewLogin(PortalAccount account, ExternalIdentity identity, DateTimeOffset now) => new()
    {
        Provider = identity.Provider,
        ProviderKey = identity.ProviderKey,
        AccountId = account.Id,
        Account = account,
        ProviderUserName = identity.UserName,
        Roles = [.. identity.Roles],
        LinkedAtUtc = now,
        LastUsedAtUtc = now,
    };

    private static Dictionary<string, string?> Describe(ExternalIdentity identity) => new()
    {
        ["provider"] = identity.Provider,
        ["providerUserName"] = identity.UserName,
    };
}
