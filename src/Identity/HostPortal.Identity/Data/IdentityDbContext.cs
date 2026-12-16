using HostPortal.Audit.Outbox;
using Microsoft.EntityFrameworkCore;

namespace HostPortal.Identity.Data;

/// <summary>OpenIddict's applications, scopes, authorizations and tokens, plus this service's audit outbox.</summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.AddPortalAuditOutbox();
    }
}
