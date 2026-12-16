using HostPortal.Audit.Outbox;
using Microsoft.EntityFrameworkCore;

namespace SystemB.Legacy.Data;

public sealed class ArchiveRecord
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string OwnerAccount { get; set; } = string.Empty;
    public bool IsArchived { get; set; }
}

public sealed class LegacyDbContext(DbContextOptions<LegacyDbContext> options) : DbContext(options)
{
    public DbSet<ArchiveRecord> Records => Set<ArchiveRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ArchiveRecord>(entity =>
        {
            entity.ToTable("records");
            entity.HasData(Enumerable.Range(1, 8).Select(i => new ArchiveRecord
            {
                Id = i,
                Title = $"Case file {1000 + i}",
                OwnerAccount = i % 2 == 0 ? "B-1001" : "B-1002",
            }));
        });
        modelBuilder.AddPortalAuditOutbox();
    }
}
