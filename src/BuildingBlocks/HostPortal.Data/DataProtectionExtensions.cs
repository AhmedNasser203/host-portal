using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HostPortal.Data;

/// <summary>
/// Keeps the keys that protect cookies and antiforgery tokens across restarts and between instances.
/// Without this, every restart signs everybody out, and two instances cannot read each other's cookies.
/// </summary>
public static class DataProtectionExtensions
{
    /// <summary>
    /// Stores the keys in <typeparamref name="TContext"/>'s database when it runs on PostgreSQL, otherwise in
    /// <c>DataProtection:KeysPath</c> when set. Keys are encrypted with the certificate at
    /// <c>DataProtection:Certificate:Path</c>; outside Development a stored key ring must have one.
    /// </summary>
    public static IHostApplicationBuilder AddPortalDataProtection<TContext>(this IHostApplicationBuilder builder, string applicationName)
        where TContext : DbContext, IDataProtectionKeyContext
    {
        var provider = builder.Configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>()?.Provider ?? DatabaseProvider.Sqlite;
        var dataProtection = builder.Services.AddDataProtection().SetApplicationName(applicationName);
        if (provider == DatabaseProvider.PostgreSql)
        {
            dataProtection.PersistKeysToDbContext<TContext>();
            ProtectKeys(builder, dataProtection, required: true);
            return builder;
        }
        return builder.AddPortalDataProtection(applicationName, dataProtection);
    }

    /// <summary>
    /// For an app without a database of its own: keys in the folder <c>DataProtection:KeysPath</c> (a mounted volume),
    /// encrypted with <c>DataProtection:Certificate:Path</c>. Without a folder, ASP.NET Core's default applies, which only
    /// suits a laptop.
    /// </summary>
    public static IHostApplicationBuilder AddPortalDataProtection(this IHostApplicationBuilder builder, string applicationName) =>
        builder.AddPortalDataProtection(applicationName, builder.Services.AddDataProtection().SetApplicationName(applicationName));

    private static IHostApplicationBuilder AddPortalDataProtection(this IHostApplicationBuilder builder, string applicationName,
        IDataProtectionBuilder dataProtection)
    {
        var keysPath = builder.Configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrEmpty(keysPath))
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
            ProtectKeys(builder, dataProtection, required: true);
        }
        else if (!IsLocal(builder.Environment))
        {
            throw new InvalidOperationException(
                $"{applicationName}: set DataProtection:KeysPath (or use PostgreSQL) so sign-in cookies survive restarts.");
        }
        return builder;
    }

    private static void ProtectKeys(IHostApplicationBuilder builder, IDataProtectionBuilder dataProtection, bool required)
    {
        var path = builder.Configuration["DataProtection:Certificate:Path"];
        if (!string.IsNullOrEmpty(path))
        {
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, builder.Configuration["DataProtection:Certificate:Password"]);
            dataProtection.ProtectKeysWithCertificate(certificate);
            // Lets keys written under an earlier certificate still be read after it is rotated.
            var previous = builder.Configuration["DataProtection:PreviousCertificate:Path"];
            if (!string.IsNullOrEmpty(previous))
                dataProtection.UnprotectKeysWithAnyCertificate(certificate, X509CertificateLoader.LoadPkcs12FromFile(
                    previous, builder.Configuration["DataProtection:PreviousCertificate:Password"]));
        }
        else if (required && !IsLocal(builder.Environment))
        {
            throw new InvalidOperationException(
                "Set DataProtection:Certificate:Path so the stored keys are encrypted at rest.");
        }
    }

    internal static bool IsLocal(IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment("Testing");
}
