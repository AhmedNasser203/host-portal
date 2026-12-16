using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HostPortal.Identity.Data;

/// <summary>
/// Used only by <c>dotnet ef migrations add</c>. Migrations are written for PostgreSQL, the production engine; SQLite
/// (laptop and tests) creates its schema directly. No connection is opened.
/// </summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql("Host=design-time").UseOpenIddict().Options);
}
