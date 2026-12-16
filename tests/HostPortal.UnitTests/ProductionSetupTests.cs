using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HostPortal.Data;
using HostPortal.Host.AuditStore;
using HostPortal.Identity.Data;
using HostPortal.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenIddict.EntityFrameworkCore.Models;

namespace HostPortal.UnitTests;

/// <summary>Database choice, migrations, key storage and proxy settings used by the container setup.</summary>
public sealed class ProductionSetupTests
{
    private static DbContextOptions<T> PostgreSql<T>(Action<DbContextOptionsBuilder>? configure = null) where T : DbContext
    {
        var options = new DbContextOptionsBuilder<T>();
        DatabaseExtensions.UseProvider(options, DatabaseProvider.PostgreSql, "Host=unused", "unused.db", "test");
        configure?.Invoke(options);
        return options.Options;
    }

    [Fact]
    public void The_portal_migrations_match_the_model()
    {
        using var context = new PortalDbContext(PostgreSql<PortalDbContext>());
        Assert.NotEmpty(context.Database.GetMigrations());
        Assert.False(context.Database.HasPendingModelChanges(),
            "PortalDbContext changed without a migration. Run: dotnet ef migrations add <Name> -p src/Host/HostPortal.Host -o AuditStore/Migrations");
    }

    [Fact]
    public void The_identity_migrations_match_the_model()
    {
        using var context = new IdentityDbContext(PostgreSql<IdentityDbContext>(db => db.UseOpenIddict()));
        Assert.NotEmpty(context.Database.GetMigrations());
        Assert.False(context.Database.HasPendingModelChanges(),
            "IdentityDbContext changed without a migration. Run: dotnet ef migrations add <Name> -p src/Identity/HostPortal.Identity -o Data/Migrations");
        Assert.NotNull(context.Model.FindEntityType(typeof(OpenIddictEntityFrameworkCoreApplication)));
    }

    [Fact]
    public void Sqlite_is_the_default_and_uses_the_named_file()
    {
        var options = new DbContextOptionsBuilder();
        DatabaseExtensions.UseProvider(options, DatabaseProvider.Sqlite, null, "portal.db", "portal");
        using var context = new DbContext(options.Options);
        Assert.Equal("Microsoft.EntityFrameworkCore.Sqlite", context.Database.ProviderName);
        Assert.Contains("portal.db", context.Database.GetConnectionString());
        Assert.Equal(DatabaseProvider.Sqlite, new DatabaseOptions().Provider);
        Assert.True(new DatabaseOptions().MigrateOnStart);
    }

    [Fact]
    public void PostgreSql_without_a_connection_string_fails_with_the_setting_to_fix()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            DatabaseExtensions.UseProvider(new DbContextOptionsBuilder(), DatabaseProvider.PostgreSql, "", "x.db", "portal"));
        Assert.Contains("ConnectionStrings:portal", error.Message);
    }

    [Fact]
    public void The_provider_comes_from_configuration()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" });
        builder.Configuration["Database:Provider"] = "PostgreSql";
        builder.Configuration["Database:MigrateOnStart"] = "false";
        builder.Configuration["ConnectionStrings:portal"] = "Host=db;Database=portal";
        builder.AddPortalDbContext<PortalDbContext>("portal", "portal.db");
        using var services = builder.Services.BuildServiceProvider();
        using var scope = services.CreateScope();

        Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", scope.ServiceProvider.GetRequiredService<PortalDbContext>().Database.ProviderName);
        Assert.Equal(DatabaseProvider.PostgreSql, services.GetRequiredService<PortalDatabaseInfo>().Provider);
        Assert.DoesNotContain(builder.Services, s => s.ImplementationType?.Name.StartsWith("DatabaseInitializer") == true);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Compose")]
    public void Outside_development_keys_need_a_place_to_live(string environment)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environment });
        var error = Assert.Throws<InvalidOperationException>(() => { builder.AddPortalDataProtection("system-b"); });
        Assert.Contains("DataProtection:KeysPath", error.Message);
    }

    [Fact]
    public void Stored_keys_need_a_certificate_outside_development()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
        builder.Configuration["DataProtection:KeysPath"] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var error = Assert.Throws<InvalidOperationException>(() => { builder.AddPortalDataProtection("system-b"); });
        Assert.Contains("DataProtection:Certificate:Path", error.Message);
    }

    [Fact]
    public void Keys_written_to_a_folder_are_encrypted_and_read_back_after_a_restart()
    {
        var folder = Directory.CreateTempSubdirectory();
        var certificate = Path.Combine(folder.FullName, "dp.pfx");
        using (var rsa = RSA.Create(2048))
        {
            var request = new CertificateRequest("CN=test data protection", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
            File.WriteAllBytes(certificate, cert.Export(X509ContentType.Pfx, "pw"));
        }
        var keys = Path.Combine(folder.FullName, "keys");

        IDataProtector Start()
        {
            var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
            builder.Configuration["DataProtection:KeysPath"] = keys;
            builder.Configuration["DataProtection:Certificate:Path"] = certificate;
            builder.Configuration["DataProtection:Certificate:Password"] = "pw";
            builder.AddPortalDataProtection("system-b");
            return builder.Services.BuildServiceProvider().GetDataProtector("test");
        }

        var protectedText = Start().Protect("hello");
        var keyFile = Assert.Single(Directory.GetFiles(keys, "*.xml"));
        Assert.Contains("encryptedSecret", File.ReadAllText(keyFile));
        Assert.Equal("hello", Start().Unprotect(protectedText));
        folder.Delete(recursive: true);
    }

    [Fact]
    public async Task Forwarded_headers_are_trusted_only_from_known_networks()
    {
        static async Task<string> SchemeSeen(string? network)
        {
            var client = await TestApp.StartAsync(builder =>
            {
                if (network is not null)
                    builder.Configuration["Gateway:KnownNetworks:0"] = network;
            }, app =>
            {
                app.Use((context, next) =>
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse("172.30.0.9");
                    return next(context);
                });
                app.UsePortalForwardedHeaders();
                app.MapGet("/", (HttpContext context) => context.Request.Scheme);
            });
            var request = new HttpRequestMessage(HttpMethod.Get, "/");
            request.Headers.Add("X-Forwarded-Proto", "https");
            return await (await client.SendAsync(request)).Content.ReadAsStringAsync();
        }

        Assert.Equal("https", await SchemeSeen("172.30.0.0/24"));
        Assert.Equal("http", await SchemeSeen(null));
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Compose", true)]
    [InlineData("Development", false)]
    public async Task Hsts_is_sent_outside_development(string environment, bool expected)
    {
        var client = await TestApp.StartAsync(_ => { }, app =>
        {
            app.UsePortalHsts();
            app.MapGet("/", () => "ok");
        }, environment);
        client.BaseAddress = new Uri("https://portal.example");
        var response = await client.GetAsync("/");
        Assert.Equal(expected, response.Headers.Contains("Strict-Transport-Security"));
    }
}
