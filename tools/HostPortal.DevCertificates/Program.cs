// Creates the certificates `docker compose` needs for a local, production-shaped run:
//
//   ca.crt              a private certificate authority (trust it on your machine to avoid browser warnings)
//   ca-bundle.crt       the system's trusted roots plus ca.crt, so the containers trust each other over HTTPS
//   server.pfx          the HTTPS certificate for every name in HOSTNAMES, issued by ca.crt
//   signing.pfx         the identity server's token signing key
//   encryption.pfx      the identity server's token encryption key
//   data-protection.pfx encrypts the stored cookie keys at rest
//
// Existing files are kept, so restarts reuse the same keys and tokens and cookies stay valid. In a real
// environment these come from your own certificate authority and secret store instead.
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

var output = args.ElementAtOrDefault(0) ?? Environment.GetEnvironmentVariable("CERT_OUTPUT") ?? "/certs";
var password = Environment.GetEnvironmentVariable("CERT_PASSWORD");
if (string.IsNullOrEmpty(password))
{
    Console.Error.WriteLine("Set CERT_PASSWORD.");
    return 1;
}
var hostnames = (Environment.GetEnvironmentVariable("HOSTNAMES") ?? "localhost")
    .Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var systemRoots = Environment.GetEnvironmentVariable("SYSTEM_ROOTS") ?? "/etc/ssl/certs/ca-certificates.crt";

Directory.CreateDirectory(output);
string PathOf(string name) => Path.Combine(output, name);
var now = DateTimeOffset.UtcNow.AddMinutes(-5);

// The CA is the anchor: if it is kept, everything it issued is kept too.
X509Certificate2 ca;
if (File.Exists(PathOf("ca.pfx")))
{
    ca = X509CertificateLoader.LoadPkcs12FromFile(PathOf("ca.pfx"), password, X509KeyStorageFlags.Exportable);
    Console.WriteLine("Keeping the existing CA.");
}
else
{
    using var caKey = RSA.Create(3072);
    var request = new CertificateRequest("CN=Host portal local CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
    request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
    ca = request.CreateSelfSigned(now, now.AddYears(5));
    File.WriteAllBytes(PathOf("ca.pfx"), ca.Export(X509ContentType.Pfx, password));
    Console.WriteLine("Created a new CA.");
}
File.WriteAllText(PathOf("ca.crt"), ca.ExportCertificatePem() + "\n");
var roots = File.Exists(systemRoots) ? File.ReadAllText(systemRoots).TrimEnd() + "\n" : "";
File.WriteAllText(PathOf("ca-bundle.crt"), roots + ca.ExportCertificatePem() + "\n");

// The HTTPS certificate is re-issued when the list of names changes.
var namesFile = PathOf("server.names");
var names = string.Join(",", hostnames);
if (!File.Exists(PathOf("server.pfx")) || !File.Exists(namesFile) || File.ReadAllText(namesFile) != names)
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest($"CN={hostnames[0]}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var san = new SubjectAlternativeNameBuilder();
    foreach (var name in hostnames)
        san.AddDnsName(name);
    request.CertificateExtensions.Add(san.Build());
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
    request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));
    // Browsers refuse server certificates that live longer than about 13 months.
    using var issued = request.Create(ca, now, now.AddDays(397), RandomNumberGenerator.GetBytes(16));
    using var withKey = issued.CopyWithPrivateKey(key);
    File.WriteAllBytes(PathOf("server.pfx"), withKey.Export(X509ContentType.Pfx, password));
    File.WriteAllText(namesFile, names);
    Console.WriteLine($"Issued the HTTPS certificate for {names}.");
}

KeyCertificate("signing.pfx", "CN=Host portal token signing", X509KeyUsageFlags.DigitalSignature);
KeyCertificate("encryption.pfx", "CN=Host portal token encryption", X509KeyUsageFlags.KeyEncipherment);
KeyCertificate("data-protection.pfx", "CN=Host portal data protection", X509KeyUsageFlags.KeyEncipherment);

// The apps run as a non-root user and read the other files (the PFX files are protected by the password). The CA's
// private key stays readable by this tool's user only, so no app can issue certificates.
foreach (var file in Directory.GetFiles(output))
    if (!OperatingSystem.IsWindows())
        File.SetUnixFileMode(file, Path.GetFileName(file) == "ca.pfx"
            ? UnixFileMode.UserRead | UnixFileMode.UserWrite
            : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
return 0;

void KeyCertificate(string file, string subject, X509KeyUsageFlags usage)
{
    if (File.Exists(PathOf(file)))
        return;
    using var key = RSA.Create(3072);
    var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
    using var certificate = request.CreateSelfSigned(now, now.AddYears(2));
    File.WriteAllBytes(PathOf(file), certificate.Export(X509ContentType.Pfx, password));
    Console.WriteLine($"Created {file}.");
}
