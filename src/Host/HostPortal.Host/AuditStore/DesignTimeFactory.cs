using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HostPortal.Host.AuditStore;

/// <summary>
/// Used only by <c>dotnet ef migrations add</c>. Migrations are written for PostgreSQL, the production engine; SQLite
/// (laptop and tests) creates its schema directly. No connection is opened.
/// </summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<PortalDbContext>
{
    public PortalDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PortalDbContext>().UseNpgsql("Host=design-time").Options);
}
