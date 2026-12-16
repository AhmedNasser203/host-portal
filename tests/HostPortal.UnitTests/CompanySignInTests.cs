using System.Security.Claims;
using HostPortal.Audit;
using HostPortal.Data;
using HostPortal.Identity.Data;
using HostPortal.Identity.Users;
using HostPortal.Identity.Users.External;
using HostPortal.Identity.Users.Ldap;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HostPortal.UnitTests;

public sealed class LdapRulesTests
{
    [Theory]
    [InlineData("dave", "dave")]
    [InlineData("*", @"\2a")]
    [InlineData("a)(uid=*", @"a\29\28uid=\2a")]
    [InlineData(@"back\slash", @"back\5cslash")]
    [InlineData("nul\0", @"nul\00")]
    public void User_names_are_escaped_before_they_go_into_a_search_filter(string value, string escaped) =>
        Assert.Equal(escaped, LdapFilter.Escape(value));

    [Fact]
    public void Groups_map_to_roles_by_full_name_or_by_common_name()
    {
        var settings = new LdapOptions
        {
            GroupRoles =
            [
                new() { Group = "Portal Admins", Roles = ["portal-admin"] },
                new() { Group = "cn=staff,ou=groups,dc=example,dc=org", Roles = ["system-a-user"] },
                new() { Group = "cn=other,ou=groups,dc=example,dc=org", Roles = ["never"] },
            ],
            DefaultRoles = ["leave-requests-user"],
        };

        var roles = LdapSignInSource.RolesFor(["CN=Portal Admins,OU=Groups,DC=example,DC=org", "CN=Staff,OU=Groups,DC=example,DC=org"], settings);

        Assert.Equal(["leave-requests-user", "portal-admin", "system-a-user"], roles);
        // A full name only matches the same full name, never a group that merely shares the CN.
        Assert.Equal(["leave-requests-user"], LdapSignInSource.RolesFor(["cn=other,ou=elsewhere,dc=example,dc=org"], settings));
    }

    [Fact]
    public async Task An_empty_password_never_reaches_the_directory()
    {
        var directory = new CountingDirectory();
        var signIn = new PasswordSignIn([new LdapSignInSource(directory, Options.Create(new LdapOptions()))]);

        Assert.Null((await signIn.CheckAsync("dave", "", CancellationToken.None)).Identity);
        Assert.Null((await signIn.CheckAsync("  ", "secret", CancellationToken.None)).Identity);
        Assert.Equal(0, directory.Calls);
    }

    [Fact]
    public async Task A_directory_outage_is_reported_as_one_not_as_a_wrong_password()
    {
        var signIn = new PasswordSignIn([new LdapSignInSource(new CountingDirectory { Down = true }, Options.Create(new LdapOptions()))]);
        var result = await signIn.CheckAsync("dave", "secret", CancellationToken.None);
        Assert.Null(result.Identity);
        Assert.True(result.Unavailable);
    }

    private sealed class CountingDirectory : ILdapDirectory
    {
        public int Calls { get; private set; }
        public bool Down { get; init; }

        public Task<LdapAuthentication> AuthenticateAsync(string userName, string password, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Down ? new LdapAuthentication(null, Unavailable: true) : LdapAuthentication.NoMatch);
        }
    }
}

public sealed class ExternalProviderTests
{
    private static readonly ExternalProviderOptions Partners = new()
    {
        Name = "partners",
        ClaimRoles = [new() { Value = "partner", Roles = ["system-a-user"] }],
        DefaultRoles = ["leave-requests-user"],
    };

    [Theory]
    [InlineData("partners", true)]
    [InlineData("staff-sso", true)]
    [InlineData("Partners", false)]
    [InlineData("-partners", false)]
    [InlineData("partners/../x", false)]
    [InlineData("", false)]
    public void Provider_names_are_safe_to_use_in_an_address(string name, bool valid) =>
        Assert.Equal(valid, ExternalProviderOptions.IsValidName(name));

    [Fact]
    public void The_provider_says_who_signed_in_and_its_roles_are_mapped()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "pat-1"), new Claim("sub", "pat-1"), // the identity token and the user info both carry it
            new Claim("preferred_username", "pat"), new Claim("name", "Pat Partner"),
            new Claim("email", "pat@partner.example"), new Claim("email_verified", "true"),
            new Claim("roles", "partner"), new Claim("roles", "unmapped"),
        ]));

        var identity = Partners.ToIdentity(principal)!;

        Assert.Equal(("partners", "pat-1", "pat", "Pat Partner"), (identity.Provider, identity.ProviderKey, identity.UserName, identity.DisplayName));
        Assert.True(identity.EmailVerified);
        Assert.Equal(["leave-requests-user", "system-a-user"], identity.Roles);
    }

    [Fact]
    public void An_unverified_email_is_not_trusted_and_a_missing_subject_is_refused()
    {
        var identity = Partners.ToIdentity(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "x"), new Claim("email", "x@example.org")])))!;
        Assert.False(identity.EmailVerified);
        Assert.Equal("x@example.org", identity.UserName);

        Assert.Null(Partners.ToIdentity(new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "x@example.org")]))));
    }
}

public sealed class AccountServiceTests : IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly IdentityDbContext db;
    private readonly RecordingAudit audit = new();
    private readonly AccountService accounts;

    public AccountServiceTests()
    {
        connection.Open();
        db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        accounts = new AccountService(db, audit, TimeProvider.System);
    }

    public void Dispose()
    {
        db.Dispose();
        connection.Dispose();
    }

    private static ExternalIdentity Person(string provider, string key, string? email = null, bool verified = false, params string[] roles) => new()
    {
        Provider = provider,
        ProviderKey = key,
        UserName = key,
        DisplayName = key.ToUpperInvariant(),
        Email = email,
        EmailVerified = verified,
        Roles = roles,
    };

    [Fact]
    public async Task A_new_person_waits_to_link_unless_the_source_may_create_accounts()
    {
        Assert.Equal(SignInOutcome.NeedsLink, (await accounts.SignInAsync(Person("partners", "p1"), new(), default)).Outcome);
        Assert.Empty(db.Accounts);

        var created = await accounts.SignInAsync(Person("partners", "p1"), new() { CreateAccounts = true }, default);
        Assert.Equal(SignInOutcome.SignedIn, created.Outcome);
        Assert.Equal(created.Account!.Id, (await accounts.SignInAsync(Person("partners", "p1"), new(), default)).Account!.Id);
        Assert.Contains("account.created", audit.Actions);
    }

    [Fact]
    public async Task Roles_from_every_linked_sign_in_add_up_and_are_refreshed_each_time()
    {
        var account = (await accounts.SignInAsync(Person("ldap", "d1", roles: "portal-admin"), new() { CreateAccounts = true }, default)).Account!;
        Assert.Equal(LinkOutcome.Linked, await accounts.LinkAsync(account.Id, Person("partners", "p1", roles: "system-a-user"), default));
        Assert.Equal(["portal-admin", "system-a-user"], (await accounts.FindAsync(account.Id, default))!.Roles);

        // Removed from the admin group in the directory: the role goes at the next sign-in.
        await accounts.SignInAsync(Person("ldap", "d1"), new(), default);
        db.ChangeTracker.Clear();
        Assert.Equal(["system-a-user"], (await accounts.FindAsync(account.Id, default))!.Roles);
    }

    [Fact]
    public async Task A_verified_email_links_only_when_exactly_one_account_has_it()
    {
        var carol = (await accounts.SignInAsync(Person("local", "carol", "carol@example.org", true), new() { CreateAccounts = true }, default)).Account!;
        var trusting = new SignInPolicy { AutoLinkByVerifiedEmail = true };

        Assert.Equal(SignInOutcome.NeedsLink, (await accounts.SignInAsync(Person("sso", "c1", "carol@example.org", verified: false), trusting, default)).Outcome);
        Assert.Equal(carol.Id, (await accounts.SignInAsync(Person("sso", "c1", "CAROL@example.org", verified: true), trusting, default)).Account!.Id);

        await accounts.SignInAsync(Person("local", "carol2", "shared@example.org", true), new() { CreateAccounts = true }, default);
        await accounts.SignInAsync(Person("local", "carol3", "shared@example.org", true), new() { CreateAccounts = true }, default);
        Assert.Equal(SignInOutcome.NeedsLink, (await accounts.SignInAsync(Person("sso", "c2", "shared@example.org", true), trusting, default)).Outcome);
    }

    [Fact]
    public async Task A_sign_in_belongs_to_one_account_and_the_last_one_cannot_be_removed()
    {
        var first = (await accounts.SignInAsync(Person("local", "a"), new() { CreateAccounts = true }, default)).Account!;
        var second = (await accounts.SignInAsync(Person("local", "b"), new() { CreateAccounts = true }, default)).Account!;
        Assert.Equal(LinkOutcome.Linked, await accounts.LinkAsync(first.Id, Person("partners", "p1"), default));
        Assert.Equal(LinkOutcome.AlreadyLinked, await accounts.LinkAsync(first.Id, Person("partners", "p1"), default));
        Assert.Equal(LinkOutcome.LinkedToAnotherAccount, await accounts.LinkAsync(second.Id, Person("partners", "p1"), default));

        Assert.Equal(UnlinkOutcome.Unlinked, await accounts.UnlinkAsync(first.Id, "local", "a", default));
        Assert.Equal(UnlinkOutcome.LastSignIn, await accounts.UnlinkAsync(first.Id, "partners", "p1", default));
        Assert.Equal(UnlinkOutcome.NotLinked, await accounts.UnlinkAsync(second.Id, "partners", "p1", default));
        Assert.Equal(["account.created", "account.created", "account.linked", "account.unlinked"], audit.Actions);
    }

    [Fact]
    public async Task A_switched_off_account_does_not_sign_in()
    {
        var account = (await accounts.SignInAsync(Person("local", "a"), new() { CreateAccounts = true }, default)).Account!;
        account.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(SignInOutcome.Disabled, (await accounts.SignInAsync(Person("local", "a"), new(), default)).Outcome);
        Assert.Null(await new AccountUserStore(db).FindByIdAsync(account.Id, default));
    }

    private sealed class RecordingAudit : IAuditLogger
    {
        public List<string> Actions { get; } = [];

        public AuditEvent Record(string action, string resourceType, string? resourceId = null, string outcome = AuditOutcome.Success,
            IReadOnlyDictionary<string, string?>? data = null, AuditActor? actor = null)
        {
            if (outcome == AuditOutcome.Success)
                Actions.Add(action);
            return new AuditEvent { SourceSystem = "identity", Action = action, ResourceType = resourceType };
        }

        public Task<AuditEvent> WriteAsync(string action, string resourceType, string? resourceId = null, string outcome = AuditOutcome.Success,
            IReadOnlyDictionary<string, string?>? data = null, AuditActor? actor = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Record(action, resourceType, resourceId, outcome, data, actor));
    }
}

public sealed class SqliteUpgradeTests
{
    [Fact]
    public async Task An_older_sqlite_file_gains_the_new_tables_and_keeps_its_data()
    {
        var file = Path.Combine(Path.GetTempPath(), $"identity-upgrade-{Guid.NewGuid():N}.db");
        try
        {
            await using (var old = new SqliteConnection($"Data Source={file}"))
            {
                await old.OpenAsync();
                using var create = old.CreateCommand();
                create.CommandText = "CREATE TABLE \"older_table\" (\"Id\" INTEGER PRIMARY KEY); INSERT INTO \"older_table\" VALUES (7);";
                await create.ExecuteNonQueryAsync();
            }

            var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" });
            builder.Configuration["ConnectionStrings:identity"] = $"Data Source={file};Pooling=False";
            builder.AddPortalDbContext<IdentityDbContext>("identity", "identity.db");
            using var host = builder.Build();
            await host.StartAsync();
            await host.StopAsync();

            using var scope = host.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Assert.Equal(0, await db.Accounts.CountAsync());
            Assert.Equal(7, await db.Database.SqlQueryRaw<int>("SELECT \"Id\" AS \"Value\" FROM \"older_table\"").SingleAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }
}
