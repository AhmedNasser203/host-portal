using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using System.Collections.Concurrent;
using HostPortal.Common.Contracts;
using HostPortal.Identity;
using HostPortal.Notifications.Channels;
using LeaveRequests.Api.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SystemA.Api.Data;

namespace HostPortal.IntegrationTests;

/// <summary>
/// Runs the real identity server and System A in memory. System A downloads the identity server's signing keys
/// through the in-memory handler, exactly as it would over the network.
/// </summary>
public sealed partial class PortalFixture : IAsyncLifetime
{
    public const string PortalClientSecret = "integration-portal-secret";
    public const string ServiceSecret = "integration-service-secret";
    public const string PortalRedirectUri = "https://portal.test/signin-oidc";

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("host-portal-tests").FullName;

    public WebApplicationFactory<IdentityEntryPoint> Identity { get; private set; } = null!;
    public WebApplicationFactory<OrdersDbContext> SystemA { get; private set; } = null!;
    public WebApplicationFactory<LeaveDbContext> LeaveRequests { get; private set; } = null!;

    /// <summary>In-app notifications the leave system tried to push to the portal, newest last.</summary>
    public ConcurrentQueue<PortalNotification> LeaveNotifications { get; } = new();

    public Task InitializeAsync()
    {
        Identity = new WebApplicationFactory<IdentityEntryPoint>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Testing");
            Setting(web, "ConnectionStrings:identity", $"Data Source={Path.Combine(_dataDirectory, "identity.db")}");
            Setting(web, "Clients:HostPortal:ClientSecret", PortalClientSecret);
            Setting(web, "Clients:HostPortal:BaseUrls:0", "https://portal.test");
            Setting(web, "Clients:Services:0:ClientId", "system-a-service");
            Setting(web, "Clients:Services:0:ClientSecret", ServiceSecret);
            Setting(web, "Users:Users:0:Id", "user-alice");
            Setting(web, "Users:Users:0:UserName", "alice");
            Setting(web, "Users:Users:0:DisplayName", "Alice Admin");
            Setting(web, "Users:Users:0:Email", "alice@host-portal.local");
            Setting(web, "Users:Users:0:Password", "Passw0rd!");
            Setting(web, "Users:Users:0:Roles:0", "system-a-user");
            Setting(web, "Users:Users:0:Roles:1", "leave-requests-user");
            Setting(web, "Users:Users:0:Roles:2", "leave-requests-approver");
            Setting(web, "Users:Users:1:Id", "user-carol");
            Setting(web, "Users:Users:1:UserName", "carol");
            Setting(web, "Users:Users:1:DisplayName", "Carol Clerk");
            Setting(web, "Users:Users:1:Email", "carol@host-portal.local");
            Setting(web, "Users:Users:1:Password", "Passw0rd!");
            Setting(web, "Users:Users:1:Roles:0", "system-c-user");
            Setting(web, "Users:Users:2:Id", "user-bob");
            Setting(web, "Users:Users:2:UserName", "bob");
            Setting(web, "Users:Users:2:DisplayName", "Bob Builder");
            Setting(web, "Users:Users:2:Email", "bob@host-portal.local");
            Setting(web, "Users:Users:2:Password", "Passw0rd!");
            Setting(web, "Users:Users:2:Roles:0", "leave-requests-user");
        });
        _ = Identity.Server; // start it and seed the clients

        SystemA = new WebApplicationFactory<OrdersDbContext>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Testing");
            Setting(web, "Identity:Authority", "http://localhost");
            Setting(web, "ConnectionStrings:orders", $"Data Source={Path.Combine(_dataDirectory, "system-a.db")}");
            // Configure, not PostConfigure: JWT bearer builds its metadata client in its own post-configure step.
            web.ConfigureServices(services => services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                options => options.BackchannelHttpHandler = Identity.Server.CreateHandler()));
        });

        LeaveRequests = new WebApplicationFactory<LeaveDbContext>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Testing");
            Setting(web, "Identity:Authority", "http://localhost");
            Setting(web, "ConnectionStrings:leave", $"Data Source={Path.Combine(_dataDirectory, "leave-requests.db")}");
            web.ConfigureServices(services =>
            {
                services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                    options => options.BackchannelHttpHandler = Identity.Server.CreateHandler());
                // The portal is not running here, so in-app notifications are recorded instead of posted to it.
                services.Replace(ServiceDescriptor.Singleton<IInAppPublisher>(new RecordingPublisher(LeaveNotifications)));
            });
        });
        return Task.CompletedTask;
    }

    private sealed class RecordingPublisher(ConcurrentQueue<PortalNotification> sent) : IInAppPublisher
    {
        public Task PublishAsync(PortalNotification notification, CancellationToken cancellationToken)
        {
            sent.Enqueue(notification);
            return Task.CompletedTask;
        }
    }

    private static void Setting(IWebHostBuilder web, string key, string value) => web.UseSetting(key, value);

    public async Task DisposeAsync()
    {
        await LeaveRequests.DisposeAsync();
        await SystemA.DisposeAsync();
        await Identity.DisposeAsync();
        try { Directory.Delete(_dataDirectory, recursive: true); } catch (IOException) { }
    }

    public HttpClient IdentityClient() =>
        Identity.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>Signs a user in with the authorization code flow and PKCE, as the host portal does, and returns the token response.</summary>
    public async Task<JsonElement> SignInAsync(string userName, string password = "Passw0rd!")
    {
        var client = IdentityClient();
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var authorize = "/connect/authorize?client_id=host-portal&response_type=code"
            + $"&redirect_uri={Uri.EscapeDataString(PortalRedirectUri)}"
            + $"&scope={Uri.EscapeDataString("openid profile email roles offline_access host-portal.api")}"
            + $"&code_challenge={challenge}&code_challenge_method=S256&state=test-state&nonce=test-nonce";

        var response = await client.GetAsync(authorize);
        var loginUrl = response.Headers.Location!.OriginalString;
        Assert.Contains("/account/login", loginUrl, StringComparison.OrdinalIgnoreCase);

        var loginPage = await client.GetStringAsync(loginUrl);
        var antiforgery = AntiforgeryToken().Match(loginPage).Groups[1].Value;
        var returnUrl = HttpUtility.HtmlDecode(ReturnUrlField().Match(loginPage).Groups[1].Value);
        response = await client.PostAsync(loginUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = antiforgery,
            ["ReturnUrl"] = returnUrl,
            ["UserName"] = userName,
            ["Password"] = password,
        }));

        // Login page -> authorize endpoint -> back to the portal with a code.
        for (var hops = 0; hops < 5 && !response.Headers.Location!.OriginalString.StartsWith(PortalRedirectUri, StringComparison.Ordinal); hops++)
            response = await client.GetAsync(response.Headers.Location);

        var callback = HttpUtility.ParseQueryString(response.Headers.Location!.Query);
        Assert.Equal("test-state", callback["state"]);

        return await TokenRequestAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = callback["code"]!,
            ["redirect_uri"] = PortalRedirectUri,
            ["code_verifier"] = verifier,
        }, "host-portal", PortalClientSecret);
    }

    public Task<JsonElement> ExchangeForSystemAAsync(string portalAccessToken) =>
        ExchangeAsync(portalAccessToken, "system-a", "system-a.api");

    /// <summary>Does what the gateway does for a BearerToken system: trades the portal token for one meant only for that system.</summary>
    public async Task<JsonElement> ExchangeAsync(string portalAccessToken, string audience, string scope)
    {
        return await TokenRequestAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
            ["subject_token"] = portalAccessToken,
            ["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["requested_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["audience"] = audience,
            ["scope"] = scope,
        }, "host-portal", PortalClientSecret);
    }

    public async Task<JsonElement> TokenRequestAsync(Dictionary<string, string> form, string clientId, string clientSecret, bool expectSuccess = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(clientSecret)}")));
        var response = await IdentityClient().SendAsync(request);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        if (expectSuccess)
            Assert.True(response.IsSuccessStatusCode, body.ToString());
        return body;
    }

    /// <summary>Reads a JWT's payload without validating it, to check what the identity server put in.</summary>
    public static JsonElement Claims(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        return JsonDocument.Parse(Convert.FromBase64String(payload)).RootElement;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    [GeneratedRegex("name=\"ReturnUrl\" value=\"([^\"]*)\"")]
    private static partial Regex ReturnUrlField();
}

[CollectionDefinition(Name)]
public sealed class PortalCollection : ICollectionFixture<PortalFixture>
{
    public const string Name = "portal";
}
