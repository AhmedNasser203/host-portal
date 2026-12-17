using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using System.Collections.Concurrent;
using HostPortal.Common.Contracts;
using HostPortal.Host;
using HostPortal.Identity;
using HostPortal.Identity.Users.Ldap;
using HostPortal.MockOidc;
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

    public const string PartnersIssuer = "https://idp.test/";
    public const string StaffSsoIssuer = "https://sso.test/";
    public const string IdentityBrowserBase = "https://localhost";

    public WebApplicationFactory<IdentityEntryPoint> Identity { get; private set; } = null!;

    /// <summary>Outside providers: partners (new users allowed) and a staff single sign-on that links by verified email.</summary>
    public WebApplicationFactory<MockOidcEntryPoint> Partners { get; private set; } = null!;
    public WebApplicationFactory<MockOidcEntryPoint> StaffSso { get; private set; } = null!;
    public WebApplicationFactory<OrdersDbContext> SystemA { get; private set; } = null!;
    public WebApplicationFactory<LeaveDbContext> LeaveRequests { get; private set; } = null!;

    /// <summary>In-app notifications the leave system tried to push to the portal, newest last.</summary>
    public ConcurrentQueue<PortalNotification> LeaveNotifications { get; } = new();

    public Task InitializeAsync()
    {
        Partners = MockProvider(PartnersIssuer, "partners", "Partner sign-in",
            ("pat-1", "pat", "Pat Partner", "pat@partner.example", "partner"),
            ("sam-1", "sam", "Sam Supplier", "sam@supplier.example", "supplier"),
            ("lee-1", "lee", "Lee Partner", "lee@partner.example", "partner"));
        StaffSso = MockProvider(StaffSsoIssuer, "staff-sso", "Staff single sign-on",
            ("carol-sso", "carol.c", "Carol Clerk", "carol@host-portal.local", "staff"));

        Identity = new WebApplicationFactory<IdentityEntryPoint>().WithWebHostBuilder(web =>
        {
            // The identity server reaches the outside providers through their in-memory servers.
            web.ConfigureServices(services =>
            {
                services.ConfigureAll<Microsoft.Extensions.Http.HttpClientFactoryOptions>(options =>
                    options.HttpMessageHandlerBuilderActions.Add(handler => handler.AdditionalHandlers.Add(new RouteToTestServers(new()
                    {
                        ["idp.test"] = Partners.Server,
                        ["sso.test"] = StaffSso.Server,
                    }))));
                services.Replace(ServiceDescriptor.Singleton<ILdapDirectory>(new FakeDirectory()));
            });
            Setting(web, "ExternalSignIn:Providers:0:Name", "partners");
            Setting(web, "ExternalSignIn:Providers:0:DisplayName", "Partner sign-in");
            Setting(web, "ExternalSignIn:Providers:0:Issuer", PartnersIssuer);
            Setting(web, "ExternalSignIn:Providers:0:ClientId", "host-portal-identity");
            Setting(web, "ExternalSignIn:Providers:0:ClientSecret", "partners-secret");
            Setting(web, "ExternalSignIn:Providers:0:CreateAccounts", "true");
            Setting(web, "ExternalSignIn:Providers:0:ClaimRoles:0:Value", "partner");
            Setting(web, "ExternalSignIn:Providers:0:ClaimRoles:0:Roles:0", "system-a-user");
            Setting(web, "ExternalSignIn:Providers:1:Name", "staff-sso");
            Setting(web, "ExternalSignIn:Providers:1:DisplayName", "Staff single sign-on");
            Setting(web, "ExternalSignIn:Providers:1:Issuer", StaffSsoIssuer);
            Setting(web, "ExternalSignIn:Providers:1:ClientId", "host-portal-identity");
            Setting(web, "ExternalSignIn:Providers:1:ClientSecret", "staff-sso-secret");
            Setting(web, "ExternalSignIn:Providers:1:AutoLinkByVerifiedEmail", "true");
            Setting(web, "Ldap:Enabled", "true");
            Setting(web, "Ldap:Host", "ldap.test");
            Setting(web, "Ldap:BaseDn", "dc=example,dc=org");
            Setting(web, "Ldap:Security", "None");
            Setting(web, "Ldap:GroupRoles:0:Group", "Portal Admins");
            Setting(web, "Ldap:GroupRoles:0:Roles:0", "portal-admin");
            Setting(web, "Ldap:GroupRoles:1:Group", "cn=staff,ou=groups,dc=example,dc=org");
            Setting(web, "Ldap:GroupRoles:1:Roles:0", "system-a-user");
            Setting(web, "Ldap:DefaultRoles:0", "leave-requests-user");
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
            // Only the admin tests use Dan, because they switch the account off.
            Setting(web, "Users:Users:3:Id", "user-dan");
            Setting(web, "Users:Users:3:UserName", "dan");
            Setting(web, "Users:Users:3:DisplayName", "Dan Driver");
            Setting(web, "Users:Users:3:Password", "Passw0rd!");
            Setting(web, "Users:Users:3:Roles:0", "system-a-user");
            // Only the sign-in limit tests use Frank, because they lock his user name.
            Setting(web, "Users:Users:4:Id", "user-frank");
            Setting(web, "Users:Users:4:UserName", "frank");
            Setting(web, "Users:Users:4:DisplayName", "Frank Fixer");
            Setting(web, "Users:Users:4:Password", "Passw0rd!");
            Setting(web, "Users:Users:4:Roles:0", "system-a-user");
            // Only the live access tests use Gina and Hana, because they change their roles and switch Gina off.
            Setting(web, "Users:Users:5:Id", "user-gina");
            Setting(web, "Users:Users:5:UserName", "gina");
            Setting(web, "Users:Users:5:DisplayName", "Gina Grant");
            Setting(web, "Users:Users:5:Email", "gina@host-portal.local");
            Setting(web, "Users:Users:5:Password", "Passw0rd!");
            Setting(web, "Users:Users:5:Roles:0", "system-a-user");
            Setting(web, "Users:Users:6:Id", "user-hana");
            Setting(web, "Users:Users:6:UserName", "hana");
            Setting(web, "Users:Users:6:DisplayName", "Hana Hill");
            Setting(web, "Users:Users:6:Password", "Passw0rd!");
            Setting(web, "Users:Users:6:Roles:0", "system-a-user");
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

    private WebApplicationFactory<HostEntryPoint>? _host;

    /// <summary>
    /// The host portal, talking to the identity server above. Requests sign in with <see cref="TestSignIn.Header"/>
    /// carrying a portal access token from <see cref="SignInAsync(string, string)"/>, as the portal's cookie would.
    /// </summary>
    public WebApplicationFactory<HostEntryPoint> Host => _host ??= new WebApplicationFactory<HostEntryPoint>().WithWebHostBuilder(web =>
    {
        web.UseEnvironment("Testing");
        Setting(web, "Identity:Authority", "http://localhost");
        Setting(web, "Identity:ClientSecret", PortalClientSecret);
        Setting(web, "ConnectionStrings:portal", $"Data Source={Path.Combine(_dataDirectory, "host-portal.db")}");
        foreach (var system in new[] { "system-a", "system-b", "system-c", "leave-requests" })
            Setting(web, $"Portal:Systems:{system}:Destination", $"http://{system}.test");
        Setting(web, "Portal:Systems:system-b:SharedSecret", "integration-shared-secret-0123456789-0123456789");
        Setting(web, "Portal:Systems:system-c:ApiKey", "integration-api-key");
        Setting(web, "Portal:Roles:0", "auditor");
        web.ConfigureServices(services =>
        {
            // Every call the host makes (token exchange, the identity admin API) reaches the in-memory identity server.
            services.ConfigureAll<Microsoft.Extensions.Http.HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = Identity.Server.CreateHandler()));
            services.Configure<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>(
                Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectDefaults.AuthenticationScheme,
                options => options.BackchannelHttpHandler = Identity.Server.CreateHandler());
            services.AddAuthentication().AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, TestSignIn>(TestSignIn.SchemeName, null);
            services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, CookieSessionProbe>();
            services.PostConfigure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(options =>
            {
                options.DefaultScheme = TestSignIn.SchemeName;
                options.DefaultAuthenticateScheme = TestSignIn.SchemeName;
                options.DefaultChallengeScheme = TestSignIn.SchemeName;
                options.DefaultForbidScheme = TestSignIn.SchemeName;
            });
        });
    });

    /// <summary>A client of the host portal signed in as the owner of <paramref name="portalTokens"/>.</summary>
    public HttpClient HostClient(JsonElement portalTokens, bool csrf = true)
    {
        var client = Host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add(TestSignIn.Header, portalTokens.GetProperty("access_token").GetString());
        if (csrf)
            client.DefaultRequestHeaders.Add("X-CSRF", "1");
        return client;
    }

    public async Task DisposeAsync()
    {
        if (_host is not null)
            await _host.DisposeAsync();
        await Partners.DisposeAsync();
        await StaffSso.DisposeAsync();
        await LeaveRequests.DisposeAsync();
        await SystemA.DisposeAsync();
        await Identity.DisposeAsync();
        try { Directory.Delete(_dataDirectory, recursive: true); } catch (IOException) { }
    }

    public HttpClient IdentityClient() =>
        Identity.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>A browser for the identity server: keeps cookies and sees https, as outside providers require.</summary>
    public HttpClient IdentityBrowser() => Identity.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false, HandleCookies = true, BaseAddress = new Uri(IdentityBrowserBase),
    });

    /// <summary>Signs a user in with the authorization code flow and PKCE, as the host portal does, and returns the token response.</summary>
    public Task<JsonElement> SignInAsync(string userName, string password = "Passw0rd!") =>
        SignInAsync(IdentityClient(), (client, loginUrl, page) => client.PostAsync(loginUrl, Form(page, new()
        {
            ["UserName"] = userName,
            ["Password"] = password,
        })));

    /// <summary>
    /// Runs the portal's sign-in in <paramref name="client"/>: authorize, then <paramref name="atLoginPage"/> does whatever
    /// the person does on the login page, then the redirects back to the portal and the token request.
    /// </summary>
    public async Task<JsonElement> SignInAsync(HttpClient client, Func<HttpClient, string, string, Task<HttpResponseMessage>> atLoginPage)
    {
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
        response = await atLoginPage(client, loginUrl, loginPage);

        // Login page -> authorize endpoint -> back to the portal with a code.
        for (var hops = 0; hops < 5 && !response.Headers.Location!.OriginalString.StartsWith(PortalRedirectUri, StringComparison.Ordinal); hops++)
        {
            Assert.True(response.Headers.Location is not null, $"Expected a redirect, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            response = await client.GetAsync(response.Headers.Location);
        }

        var callback = HttpUtility.ParseQueryString(response.Headers.Location!.Query);
        Assert.Equal("test-state", callback["state"]);

        return await TokenRequestAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = callback["code"]!,
            ["redirect_uri"] = PortalRedirectUri,
            ["code_verifier"] = verifier,
        }, "host-portal", PortalClientSecret, baseAddress: client.BaseAddress);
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

    public async Task<JsonElement> TokenRequestAsync(Dictionary<string, string> form, string clientId, string clientSecret, bool expectSuccess = true,
        Uri? baseAddress = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(clientSecret)}")));
        // The code's issuer is the address the browser used, so the token request goes to the same one.
        var client = IdentityClient();
        if (baseAddress is not null)
            client.BaseAddress = baseAddress;
        var response = await client.SendAsync(request);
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

    /// <summary>The address of a page handler, keeping the page's own query (its return address).</summary>
    public static string Handler(string pageUrl, string handler) =>
        pageUrl + (pageUrl.Contains('?') ? '&' : '?') + "handler=" + handler;

    /// <summary>A form post from a page, with its antiforgery token and return address, plus <paramref name="fields"/>.</summary>
    public static FormUrlEncodedContent Form(string page, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = AntiforgeryToken().Match(page).Groups[1].Value;
        var returnUrl = ReturnUrlField().Match(page);
        if (returnUrl.Success)
            fields["ReturnUrl"] = HttpUtility.HtmlDecode(returnUrl.Groups[1].Value);
        return new FormUrlEncodedContent(fields);
    }

    /// <summary>
    /// Signs in at an outside provider: picks <paramref name="mockUser"/> on its page, then delivers its answer to the
    /// identity server's callback (a redirect or an auto-posting form), returning the identity server's response.
    /// </summary>
    public static async Task<HttpResponseMessage> AtOutsideProviderAsync(HttpClient browser, WebApplicationFactory<MockOidcEntryPoint> provider,
        HttpResponseMessage redirectToProvider, string mockUser)
    {
        var authorize = redirectToProvider.Headers.Location!;
        Assert.Equal(provider.Server.BaseAddress.Host, authorize.Host);
        var fields = HttpUtility.ParseQueryString(authorize.Query);
        var form = fields.AllKeys.ToDictionary(k => k!, k => fields[k]!);
        form["mock_user"] = mockUser;
        var providerClient = provider.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = provider.Server.BaseAddress });
        var answer = await providerClient.PostAsync("/connect/authorize", new FormUrlEncodedContent(form));

        if (answer.Headers.Location is { } back)
            return await Redirected(await browser.GetAsync(back.PathAndQuery));

        // response_mode=form_post: the provider's page posts the code to the callback.
        var html = await answer.Content.ReadAsStringAsync();
        var action = new Uri(HttpUtility.HtmlDecode(FormAction().Match(html).Groups[1].Value));
        var inputs = HiddenInput().Matches(html).ToDictionary(m => HttpUtility.HtmlDecode(m.Groups[1].Value), m => HttpUtility.HtmlDecode(m.Groups[2].Value));
        return await Redirected(await browser.PostAsync(action.PathAndQuery, new FormUrlEncodedContent(inputs)));

        static async Task<HttpResponseMessage> Redirected(HttpResponseMessage response)
        {
            Assert.True(response.Headers.Location is not null,
                $"The callback should redirect, but answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return response;
        }
    }

    private static WebApplicationFactory<MockOidcEntryPoint> MockProvider(string issuer, string providerName, string title,
        params (string Subject, string UserName, string Name, string Email, string Role)[] users)
    {
        var factory = new WebApplicationFactory<MockOidcEntryPoint>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Testing");
            Setting(web, "Issuer", issuer);
            Setting(web, "Title", title);
            Setting(web, "Clients:0:ClientId", "host-portal-identity");
            Setting(web, "Clients:0:ClientSecret", $"{providerName}-secret");
            Setting(web, "Clients:0:RedirectUris:0", $"{IdentityBrowserBase}/callback/login/{providerName}");
            for (var i = 0; i < users.Length; i++)
            {
                Setting(web, $"Users:{i}:Subject", users[i].Subject);
                Setting(web, $"Users:{i}:UserName", users[i].UserName);
                Setting(web, $"Users:{i}:Name", users[i].Name);
                Setting(web, $"Users:{i}:Email", users[i].Email);
                Setting(web, $"Users:{i}:Roles:0", users[i].Role);
            }
        });
        factory.Server.BaseAddress = new Uri(issuer);
        return factory;
    }

    /// <summary>Sends the identity server's calls to the outside providers into their in-memory servers.</summary>
    private sealed class RouteToTestServers(Dictionary<string, Microsoft.AspNetCore.TestHost.TestServer> servers) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (servers.TryGetValue(request.RequestUri!.Host, out var server))
                return new HttpMessageInvoker(server.CreateHandler()).SendAsync(request, cancellationToken);
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>The company directory, as the identity server sees it through <see cref="ILdapDirectory"/>.</summary>
    private sealed class FakeDirectory : ILdapDirectory
    {
        public Task<LdapAuthentication> AuthenticateAsync(string userName, string password, CancellationToken cancellationToken) =>
            Task.FromResult((userName, password) switch
            {
                ("dave", "Directory1!") => new LdapAuthentication(new LdapPerson("uid=dave,ou=people,dc=example,dc=org",
                    "5d1c3a7e-0000-4000-8000-00000000da7e", "dave", "Dave Director", "dave@host-portal.local",
                    ["cn=Portal Admins,ou=groups,dc=example,dc=org", "cn=staff,ou=groups,dc=example,dc=org"])),
                ("erin", "Directory1!") => new LdapAuthentication(new LdapPerson("uid=erin,ou=people,dc=example,dc=org",
                    "5d1c3a7e-0000-4000-8000-0000000000e1", "erin", "Erin Engineer", "erin@host-portal.local",
                    ["cn=staff,ou=groups,dc=example,dc=org"])),
                ("offline", _) => new LdapAuthentication(null, Unavailable: true),
                _ => LdapAuthentication.NoMatch,
            });
    }

    [GeneratedRegex("<form[^>]*action=\"([^\"]+)\"")]
    private static partial Regex FormAction();

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\"")]
    private static partial Regex HiddenInput();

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
