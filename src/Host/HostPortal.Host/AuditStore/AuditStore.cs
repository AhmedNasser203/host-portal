using System.Text.Json;
using HostPortal.Audit;
using HostPortal.Audit.Outbox;
using HostPortal.Common.Paging;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HostPortal.Host.AuditStore;

/// <summary>One audit event as kept in the central store.</summary>
public sealed class AuditRecord
{
    public Guid Id { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public DateTime ReceivedAtUtc { get; set; }

    /// <summary>The service client that delivered the event. Checked against <see cref="SourceSystem"/>.</summary>
    public string ReceivedFrom { get; set; } = string.Empty;

    public string SourceSystem { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public string? ResourceId { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public string? ActorId { get; set; }
    public string? ActorName { get; set; }
    public string? ClientId { get; set; }
    public string? CorrelationId { get; set; }
    public string? TraceId { get; set; }
    public string DataJson { get; set; } = "{}";

    public static AuditRecord From(AuditEvent e, string receivedFrom, DateTime receivedAtUtc) => new()
    {
        Id = e.Id,
        OccurredAtUtc = e.OccurredAt.UtcDateTime,
        ReceivedAtUtc = receivedAtUtc,
        ReceivedFrom = receivedFrom,
        SourceSystem = e.SourceSystem,
        Action = e.Action,
        ResourceType = e.ResourceType,
        ResourceId = e.ResourceId,
        Outcome = e.Outcome,
        ActorId = e.ActorId,
        ActorName = e.ActorName,
        ClientId = e.ClientId,
        CorrelationId = e.CorrelationId,
        TraceId = e.TraceId,
        DataJson = JsonSerializer.Serialize(e.Data),
    };
}

/// <summary>The portal's database: the central audit store, the admin's system settings and the portal's own audit outbox.</summary>
public sealed class PortalDbContext(DbContextOptions<PortalDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();

    /// <summary>What portal admins changed about each system (see <see cref="Systems.SystemRegistry"/>).</summary>
    public DbSet<Systems.SystemSettings> SystemSettings => Set<Systems.SystemSettings>();

    /// <summary>The keys that protect the portal's session cookie, when the database is PostgreSQL.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditRecord>(entity =>
        {
            entity.ToTable("audit_records");
            entity.HasKey(r => r.Id);
            entity.HasIndex(r => r.OccurredAtUtc);
            entity.HasIndex(r => new { r.SourceSystem, r.OccurredAtUtc });
            entity.HasIndex(r => new { r.ActorId, r.OccurredAtUtc });
            entity.HasIndex(r => r.CorrelationId);
        });
        modelBuilder.Entity<Systems.SystemSettings>(entity =>
        {
            entity.ToTable("system_settings");
            entity.HasKey(s => s.SystemId);
            entity.Property(s => s.SystemId).HasMaxLength(64);
            entity.Property(s => s.Name).HasMaxLength(Systems.SystemSettingsRules.MaxNameLength);
            entity.Property(s => s.Description).HasMaxLength(Systems.SystemSettingsRules.MaxDescriptionLength);
            entity.Property(s => s.Icon).HasMaxLength(32);
            entity.Property(s => s.RequiredRole).HasMaxLength(64);
            entity.Property(s => s.UpdatedBy).HasMaxLength(64);
            entity.Property(s => s.UpdatedByName).HasMaxLength(256);
        });
        modelBuilder.AddPortalAuditOutbox();
    }
}

public sealed record AuditQuery(int Page = 1, int PageSize = PageRequest.DefaultPageSize, string? System = null,
    string? ActorId = null, string? Action = null, string? CorrelationId = null);

/// <summary>Writes and reads the central audit store.</summary>
public sealed class CentralAuditStore(PortalDbContext db, TimeProvider timeProvider)
{
    /// <summary>Stores events it has not seen before and ignores repeats, so outbox retries are safe. Returns how many were new.</summary>
    public async Task<int> IngestAsync(IReadOnlyCollection<AuditEvent> events, string receivedFrom, CancellationToken cancellationToken)
    {
        if (events.Count == 0)
            return 0;

        var ids = events.Select(e => e.Id).ToList();
        var known = await db.AuditRecords.Where(r => ids.Contains(r.Id)).Select(r => r.Id).ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var fresh = events.Where(e => !known.Contains(e.Id)).DistinctBy(e => e.Id).ToList();

        db.AuditRecords.AddRange(fresh.Select(e => AuditRecord.From(e, receivedFrom, now)));
        await db.SaveChangesAsync(cancellationToken);
        return fresh.Count;
    }

    public async Task<PagedResult<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken)
    {
        var page = new PageRequest(query.Page, query.PageSize);
        var records = db.AuditRecords.AsNoTracking();
        if (!string.IsNullOrEmpty(query.System))
            records = records.Where(r => r.SourceSystem == query.System);
        if (!string.IsNullOrEmpty(query.ActorId))
            records = records.Where(r => r.ActorId == query.ActorId);
        if (!string.IsNullOrEmpty(query.Action))
            records = records.Where(r => r.Action == query.Action);
        if (!string.IsNullOrEmpty(query.CorrelationId))
            records = records.Where(r => r.CorrelationId == query.CorrelationId);

        var total = await records.LongCountAsync(cancellationToken);
        var items = await records.OrderByDescending(r => r.OccurredAtUtc)
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<AuditRecord>(items, page.Page, page.PageSize, total);
    }
}

/// <summary>The portal's own audit events skip HTTP and go straight into the central store.</summary>
public sealed class LocalAuditSink(CentralAuditStore store) : IAuditSink
{
    public Task SendAsync(IReadOnlyList<AuditEvent> events, CancellationToken cancellationToken) =>
        store.IngestAsync(events, "host-portal", cancellationToken);
}
