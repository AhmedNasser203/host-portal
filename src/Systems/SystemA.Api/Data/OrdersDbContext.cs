using HostPortal.Audit.Outbox;
using Microsoft.EntityFrameworkCore;

namespace SystemA.Api.Data;

public sealed class Order
{
    public int Id { get; set; }
    public string Customer { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Status { get; set; } = OrderStatus.Pending;
    public string? ApprovedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public static class OrderStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
}

/// <summary>System A's own data. The audit outbox lives in the same database, so an approval and its audit record commit together.</summary>
public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(entity =>
        {
            entity.ToTable("orders");
            entity.Property(o => o.Amount).HasConversion<double>();
            entity.HasData(Enumerable.Range(1, 42).Select(i => new Order
            {
                Id = i,
                Customer = $"Customer {i:00}",
                Amount = 100 + i * 17.5m,
                Status = i % 4 == 0 ? OrderStatus.Approved : OrderStatus.Pending,
                ApprovedBy = i % 4 == 0 ? "seed" : null,
                CreatedAtUtc = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc).AddHours(i),
            }));
        });
        modelBuilder.AddPortalAuditOutbox();
    }
}
