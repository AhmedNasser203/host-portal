using HostPortal.Audit.Outbox;
using HostPortal.Identity.Users;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HostPortal.Identity.Data;

/// <summary>
/// OpenIddict's applications, scopes, authorizations and tokens, the portal accounts with their linked sign-ins and admin-given roles, this
/// service's audit outbox, and the keys that protect its sign-in cookie (on PostgreSQL).
/// </summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<PortalAccount> Accounts => Set<PortalAccount>();
    public DbSet<AccountLogin> AccountLogins => Set<AccountLogin>();
    public DbSet<AccountRoleGrant> AccountRoleGrants => Set<AccountRoleGrant>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.AddPortalAuditOutbox();
        modelBuilder.AddPortalAccounts();
    }
}
