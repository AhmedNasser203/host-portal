using HostPortal.Audit.Outbox;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HostPortal.Identity.Data;

/// <summary>
/// OpenIddict's applications, scopes, authorizations and tokens, this service's audit outbox, and the keys that protect its
/// sign-in cookie (on PostgreSQL).
/// </summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.AddPortalAuditOutbox();
    }
}
