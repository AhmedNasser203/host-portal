using HostPortal.Audit.Outbox;
using LeaveRequests.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace LeaveRequests.Api.Data;

public sealed class LeaveDbContext(DbContextOptions<LeaveDbContext> options) : DbContext(options)
{
    public DbSet<LeaveRequest> Requests => Set<LeaveRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LeaveRequest>(entity =>
        {
            entity.ToTable("leave_requests");
            entity.Property(r => r.Type).HasConversion<string>().HasMaxLength(20);
            entity.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(r => r.EmployeeId).HasMaxLength(100);
            entity.Property(r => r.EmployeeName).HasMaxLength(200);
            entity.Property(r => r.Reason).HasMaxLength(500);
            entity.Property(r => r.DecisionNote).HasMaxLength(500);
            entity.HasIndex(r => new { r.EmployeeId, r.From });
            entity.HasIndex(r => r.Status);
        });

        // The shared audit outbox lives in this system's own database, so a request and its audit event are
        // committed together.
        modelBuilder.AddPortalAuditOutbox();
    }
}
