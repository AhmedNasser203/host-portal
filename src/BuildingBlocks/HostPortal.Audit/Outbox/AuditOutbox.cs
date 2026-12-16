using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace HostPortal.Audit.Outbox;

/// <summary>A row in the system's own database holding an audit event until it reaches the central store.</summary>
public sealed class AuditOutboxMessage
{
    public Guid Id { get; set; }
    public string Payload { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
    public DateTime? DispatchedAtUtc { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

public static class AuditOutboxModel
{
    public const string TableName = "audit_outbox";

    /// <summary>Adds the outbox table to a system's own DbContext. Call it from <c>OnModelCreating</c>.</summary>
    public static ModelBuilder AddPortalAuditOutbox(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditOutboxMessage>(entity =>
        {
            entity.ToTable(TableName);
            entity.HasKey(m => m.Id);
            entity.Property(m => m.Payload).IsRequired();
            entity.Property(m => m.LastError).HasMaxLength(2000);
            entity.HasIndex(m => new { m.DispatchedAtUtc, m.NextAttemptAtUtc });
        });
        return modelBuilder;
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

/// <summary>Where audit events wait to be delivered. One implementation per system database.</summary>
public interface IAuditOutbox
{
    void Add(AuditEvent auditEvent);
    Task SaveAsync(CancellationToken cancellationToken);
}

/// <summary>Writes outbox rows through the system's own <typeparamref name="TContext"/>.</summary>
public sealed class EfAuditOutbox<TContext>(TContext context, TimeProvider timeProvider) : IAuditOutbox
    where TContext : DbContext
{
    public void Add(AuditEvent auditEvent)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        context.Set<AuditOutboxMessage>().Add(new AuditOutboxMessage
        {
            Id = auditEvent.Id,
            Payload = JsonSerializer.Serialize(auditEvent, AuditOutboxModel.Json),
            CreatedAtUtc = now,
            NextAttemptAtUtc = now,
        });
    }

    public Task SaveAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);
}

/// <summary>A database holding only the outbox, for systems that have no database of their own.</summary>
public sealed class AuditOutboxDbContext(DbContextOptions<AuditOutboxDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddPortalAuditOutbox();
}
