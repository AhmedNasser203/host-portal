using HostPortal.Audit;
using HostPortal.Common.Paging;
using HostPortal.Common.Security;
using HostPortal.Identity.Data;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace HostPortal.Identity.Users;

/// <summary>One row in the admin's list of accounts.</summary>
public sealed record AccountSummary(
    string Id, string UserName, string DisplayName, string? Email, bool IsActive,
    IReadOnlyList<string> Roles, IReadOnlyList<string> Providers,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? LastSignInAtUtc);

/// <summary>A sign-in linked to an account, as the admin sees it.</summary>
public sealed record AccountLoginView(
    string Provider, string ProviderKey, string? ProviderUserName, IReadOnlyList<string> Roles,
    DateTimeOffset LinkedAtUtc, DateTimeOffset? LastUsedAtUtc);

/// <summary>An account with everything that decides what the person can reach.</summary>
public sealed record AccountDetails(
    string Id, string UserName, string DisplayName, string? Email, bool IsActive,
    IReadOnlyList<string> Roles, IReadOnlyList<string> GrantedRoles, IReadOnlyList<AccountLoginView> Logins,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? LastSignInAtUtc)
{
    public static AccountDetails From(PortalAccount account) => new(
        account.Id, account.UserName, account.DisplayName, account.Email, account.IsActive,
        account.Roles,
        [.. account.RoleGrants.Select(g => g.Role).Order(StringComparer.Ordinal)],
        [.. account.Logins.OrderBy(l => l.LinkedAtUtc).Select(l => new AccountLoginView(
            l.Provider, l.ProviderKey, l.ProviderUserName, l.Roles, l.LinkedAtUtc, l.LastUsedAtUtc))],
        account.CreatedAtUtc, account.LastSignInAtUtc);
}

/// <summary>What an admin sets on an account: whether it may sign in, and the roles given on top of its sign-ins.</summary>
public sealed record AccountAccessChange(bool IsActive, IReadOnlyList<string>? GrantedRoles);

public enum AccessChangeOutcome
{
    Changed,
    Unchanged,
    NotFound,
    InvalidRole,

    /// <summary>The admin tried to switch off their own account or take away their own admin role.</summary>
    WouldLockOutSelf,
}

public sealed record AccessChangeResult(AccessChangeOutcome Outcome, AccountDetails? Account = null, string? Detail = null);

/// <summary>
/// What a portal admin can do to accounts: look them up, switch them on or off, give or take away roles, and remove a
/// linked sign-in. Every change is audited with the admin as the actor. An admin can never lock themselves out, so the
/// portal always keeps at least one admin who can undo a mistake.
/// </summary>
public sealed class AccountAdminService(
    IdentityDbContext db,
    AccountService accounts,
    IAuditLogger audit,
    IOpenIddictTokenManager tokens,
    TimeProvider time)
{
    public async Task<PagedResult<AccountSummary>> ListAsync(string? search, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.Accounts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            query = query.Where(a => a.UserName.ToUpper().Contains(term) || a.DisplayName.ToUpper().Contains(term)
                || (a.NormalizedEmail != null && a.NormalizedEmail.Contains(term)));
        }

        var total = await query.LongCountAsync(cancellationToken);
        var items = await query
            .OrderBy(a => a.DisplayName).ThenBy(a => a.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .Include(a => a.Logins).Include(a => a.RoleGrants).AsSplitQuery()
            .ToListAsync(cancellationToken);

        return new PagedResult<AccountSummary>(
            [.. items.Select(a => new AccountSummary(a.Id, a.UserName, a.DisplayName, a.Email, a.IsActive, a.Roles,
                [.. a.Logins.Select(l => l.Provider).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                a.CreatedAtUtc, a.LastSignInAtUtc))],
            page.Page, page.PageSize, total);
    }

    public async Task<AccountDetails?> GetAsync(string accountId, CancellationToken cancellationToken) =>
        await accounts.FindAsync(accountId, cancellationToken) is { } account ? AccountDetails.From(account) : null;

    public async Task<AccessChangeResult> SetAccessAsync(string accountId, AccountAccessChange change, AuditActor admin,
        CancellationToken cancellationToken)
    {
        var requested = (change.GrantedRoles ?? []).Select(r => r?.Trim() ?? string.Empty)
            .Distinct(StringComparer.Ordinal).ToList();
        if (requested.FirstOrDefault(r => !PortalRoles.IsValidName(r)) is { } invalid)
            return new(AccessChangeOutcome.InvalidRole, Detail:
                $"'{invalid}' is not a valid role name: use lower-case letters, digits, dots, dashes and underscores.");

        var account = await accounts.FindAsync(accountId, cancellationToken);
        if (account is null)
            return new(AccessChangeOutcome.NotFound);

        if (account.Id == admin.Id)
        {
            var rolesAfter = account.Logins.SelectMany(l => l.Roles).Concat(requested);
            if (!change.IsActive)
                return new(AccessChangeOutcome.WouldLockOutSelf, Detail: "You cannot switch off your own account.");
            if (!rolesAfter.Contains(PortalRoles.Admin, StringComparer.Ordinal))
                return new(AccessChangeOutcome.WouldLockOutSelf, Detail: "You cannot take away your own admin role.");
        }

        var current = account.RoleGrants.Select(g => g.Role).ToHashSet(StringComparer.Ordinal);
        var added = requested.Where(r => !current.Contains(r)).Order(StringComparer.Ordinal).ToList();
        var removed = current.Where(r => !requested.Contains(r)).Order(StringComparer.Ordinal).ToList();
        var wasActive = account.IsActive;
        if (added.Count == 0 && removed.Count == 0 && wasActive == change.IsActive)
            return new(AccessChangeOutcome.Unchanged, AccountDetails.From(account));

        var now = time.GetUtcNow();
        foreach (var role in removed)
        {
            var grant = account.RoleGrants.Single(g => g.Role == role);
            account.RoleGrants.Remove(grant);
            db.AccountRoleGrants.Remove(grant);
        }
        foreach (var role in added)
            account.RoleGrants.Add(new AccountRoleGrant { AccountId = account.Id, Role = role, GrantedAtUtc = now, GrantedBy = admin.Id });
        account.IsActive = change.IsActive;

        audit.Record("account.access_changed", "account", account.Id, data: new Dictionary<string, string?>
        {
            ["active"] = change.IsActive ? "true" : "false",
            ["wasActive"] = wasActive ? "true" : "false",
            ["rolesAdded"] = added.Count > 0 ? string.Join(',', added) : null,
            ["rolesRemoved"] = removed.Count > 0 ? string.Join(',', removed) : null,
        }, actor: admin);
        await db.SaveChangesAsync(cancellationToken);

        if (wasActive && !change.IsActive)
        {
            // The account gets no new tokens from now on (the user store skips it). Revoking the refresh tokens it holds
            // ends its portal session at the next refresh, within the access token's lifetime.
            await tokens.RevokeBySubjectAsync(account.Id, cancellationToken);
        }

        return new(AccessChangeOutcome.Changed, AccountDetails.From(account));
    }

    public Task<UnlinkOutcome> UnlinkAsync(string accountId, string provider, string providerKey, AuditActor admin,
        CancellationToken cancellationToken) =>
        accounts.UnlinkAsync(accountId, provider, providerKey, cancellationToken, admin);
}
