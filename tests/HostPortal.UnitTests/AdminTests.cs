using System.Reflection;
using System.Security.Claims;
using HostPortal.Audit;
using HostPortal.Common.Contracts;
using HostPortal.Common.Paging;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Host.AuditStore;
using HostPortal.Host.Configuration;
using HostPortal.Host.Endpoints;
using HostPortal.Host.Systems;
using HostPortal.Identity.Data;
using HostPortal.Identity.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;

namespace HostPortal.UnitTests;

public sealed class RoleNameTests
{
    [Theory]
    [InlineData("portal-admin", true)]
    [InlineData("leave-requests.approver_2", true)]
    [InlineData("9lives", true)]
    [InlineData("", false)]
    [InlineData("Admin", false)]
    [InlineData("-admin", false)]
    [InlineData("a b", false)]
    [InlineData("role,other", false)]
    public void Role_names_are_short_lower_case_and_safe_in_headers(string role, bool valid) =>
        Assert.Equal(valid, PortalRoles.IsValidName(role));

    [Fact]
    public void A_role_name_has_at_most_64_characters()
    {
        Assert.True(PortalRoles.IsValidName(new string('a', 64)));
        Assert.False(PortalRoles.IsValidName(new string('a', 65)));
    }
}

public sealed class SystemRegistryTests
{
    private static PortalOptions Options() => new()
    {
        Systems =
        {
            ["system-a"] = new() { Name = "System A", Description = "Orders", Icon = "chart", RequiredRole = "system-a-user" },
            ["system-b"] = new() { Name = "System B", Description = "Archive", Icon = "archive", RequiredRole = "system-b-user" },
            ["open"] = new() { Name = "Notice board", Description = "For everyone" },
        },
    };

    [Fact]
    public void Admin_changes_sit_on_top_of_configuration()
    {
        var systems = SystemRegistry.Merge(Options(),
        [
            new SystemSettings { SystemId = "system-a", Name = "Orders", RequiredRole = "" },
            new SystemSettings { SystemId = "system-b", Enabled = false },
            new SystemSettings { SystemId = "no-longer-configured", Name = "Ghost" },
        ]);

        var a = systems.Single(s => s.Id == "system-a");
        Assert.Equal("Orders", a.Name);
        Assert.Equal("Orders", a.Description); // configured, unchanged
        Assert.Null(a.RequiredRole);          // empty means anyone signed in
        Assert.False(systems.Single(s => s.Id == "system-b").Enabled);
        Assert.Equal("system-b-user", systems.Single(s => s.Id == "system-b").RequiredRole);
        Assert.DoesNotContain(systems, s => s.Id == "no-longer-configured");
    }

    [Fact]
    public void The_menu_follows_the_admins_order_and_hides_switched_off_systems()
    {
        var systems = SystemRegistry.Merge(Options(),
        [
            new SystemSettings { SystemId = "system-b", SortOrder = 1 },
            new SystemSettings { SystemId = "open", Enabled = false },
        ]);

        var menu = PortalEndpoints.BuildMenu(systems, ["system-a-user", "system-b-user"]);
        Assert.Equal(["system-b", "system-a"], menu.Select(m => m.Id));

        Assert.Equal(["system-a"], PortalEndpoints.BuildMenu(systems, ["system-a-user"]).Select(m => m.Id));
    }

    [Fact]
    public async Task The_gateway_checks_the_current_role_and_whether_the_system_is_on()
    {
        await using var services = Services(Options());
        var registry = services.GetRequiredService<SystemRegistry>();
        var handler = new SystemAccessHandler(registry);

        async Task<bool> CanOpen(string systemId, params string[] roles)
        {
            var identity = new ClaimsIdentity(roles.Select(r => new Claim(PortalClaimTypes.Role, r)), "test", PortalClaimTypes.Name, PortalClaimTypes.Role);
            var requirement = new SystemAccessRequirement(systemId);
            var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(identity), null);
            await handler.HandleAsync(context);
            return context.HasSucceeded;
        }

        Assert.True(await CanOpen("system-a", "system-a-user"));
        Assert.False(await CanOpen("system-a", "system-b-user"));
        Assert.True(await CanOpen("open"));
        Assert.False(await CanOpen("unknown", "system-a-user"));

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
            db.SystemSettings.Add(new SystemSettings { SystemId = "system-a", Enabled = false });
            db.SystemSettings.Add(new SystemSettings { SystemId = "open", RequiredRole = "staff" });
            await db.SaveChangesAsync();
        }
        Assert.True(await CanOpen("system-a", "system-a-user")); // still cached
        await registry.InvalidateAsync(default);
        Assert.False(await CanOpen("system-a", "system-a-user"));
        Assert.False(await CanOpen("open"));
        Assert.True(await CanOpen("open", "staff"));
    }

    [Fact]
    public void Admin_and_bad_role_names_are_refused_at_start_up()
    {
        var options = Options();
        options.Systems["admin"] = new() { Name = "Clash" };
        options.Systems["system-a"].RequiredRole = "System A Users";

        var result = new PortalOptionsValidator().Validate(null, options);
        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("'admin' is reserved", StringComparison.Ordinal));
        Assert.Contains(result.Failures!, f => f.Contains("system-a:RequiredRole", StringComparison.Ordinal));
    }

    internal static ServiceProvider Services(PortalOptions options, SqliteConnection? connection = null)
    {
        connection ??= new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var services = new ServiceCollection();
        services.AddSingleton<IOptionsMonitor<PortalOptions>>(new StaticOptions(options));
        services.AddDbContext<PortalDbContext>(o => o.UseSqlite(connection));
        services.AddHybridCache();
        services.AddSingleton<SystemRegistry>();
        var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<PortalDbContext>().Database.EnsureCreated();
        return provider;
    }

    private sealed class StaticOptions(PortalOptions value) : IOptionsMonitor<PortalOptions>
    {
        public PortalOptions CurrentValue => value;
        public PortalOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<PortalOptions, string?> listener) => null;
    }
}

public sealed class SystemAdminTests : IAsyncLifetime
{
    private readonly RecordingAudit audit = new();
    private ServiceProvider services = null!;

    public Task InitializeAsync()
    {
        services = SystemRegistryTests.Services(new PortalOptions
        {
            Systems =
            {
                ["system-a"] = new()
                {
                    Name = "System A", Description = "Orders", Icon = "chart", RequiredRole = "system-a-user",
                    Destination = "https://system-a.internal", AuthMode = SystemAuthMode.BearerToken, Audience = "system-a",
                },
                ["system-c"] = new()
                {
                    Name = "System C", Description = "Keys", Icon = "key", RequiredRole = "system-c-user",
                    AuthMode = SystemAuthMode.ApiKey, ApiKey = "do-not-show-me",
                },
            },
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<T> WithAdmin<T>(Func<SystemAdminService, Task<T>> action)
    {
        await using var scope = services.CreateAsyncScope();
        var admin = new SystemAdminService(scope.ServiceProvider.GetRequiredService<PortalDbContext>(),
            scope.ServiceProvider.GetRequiredService<SystemRegistry>(), audit, new Admin(), TimeProvider.System);
        return await action(admin);
    }

    private static SystemSettingsUpdate Update(string name = "System A", string? role = "system-a-user", bool enabled = true,
        int? sortOrder = null, string description = "Orders", string icon = "chart") =>
        new(name, description, icon, role, enabled, sortOrder);

    [Fact]
    public async Task Only_what_differs_from_configuration_is_kept_and_every_change_is_audited()
    {
        var view = await WithAdmin(a => a.UpdateAsync("system-a", Update(name: "Orders", role: null, sortOrder: 2), default));

        Assert.Equal("Orders", view.Name);
        Assert.Null(view.RequiredRole);
        Assert.True(view.Customized);
        Assert.Equal("Ada Admin", view.UpdatedByName);
        await using (var scope = services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<PortalDbContext>().SystemSettings.SingleAsync();
            Assert.Equal("Orders", stored.Name);
            Assert.Null(stored.Description); // as configured
            Assert.Equal(string.Empty, stored.RequiredRole);
            Assert.Equal(2, stored.SortOrder);
        }

        var (action, data, actor) = Assert.Single(audit.Events);
        Assert.Equal("system.settings_changed", action);
        Assert.Equal("Orders", data["name"]);
        Assert.Equal("(anyone signed in)", data["requiredRole"]);
        Assert.Equal("2", data["sortOrder"]);
        Assert.False(data.ContainsKey("icon"));
        Assert.Equal("admin-1", actor!.Id);
    }

    [Fact]
    public async Task Saving_the_same_values_changes_nothing_and_reset_goes_back_to_configuration()
    {
        await WithAdmin(a => a.UpdateAsync("system-a", Update(enabled: false), default));
        await WithAdmin(a => a.UpdateAsync("system-a", Update(enabled: false), default));
        Assert.Single(audit.Events);

        var reset = await WithAdmin(a => a.ResetAsync("system-a", default));
        Assert.True(reset.Enabled);
        Assert.False(reset.Customized);
        Assert.Equal(["system.settings_changed", "system.settings_reset"], audit.Events.Select(e => e.Action));
    }

    [Fact]
    public async Task Changing_back_to_the_configured_values_removes_the_stored_change()
    {
        await WithAdmin(a => a.UpdateAsync("system-a", Update(name: "Orders"), default));
        var view = await WithAdmin(a => a.UpdateAsync("system-a", Update(), default));
        Assert.False(view.Customized);
        await using var scope = services.CreateAsyncScope();
        Assert.Empty(scope.ServiceProvider.GetRequiredService<PortalDbContext>().SystemSettings);
    }

    [Fact]
    public async Task Bad_input_and_unknown_systems_are_refused()
    {
        var invalid = await Assert.ThrowsAsync<ValidationException>(() =>
            WithAdmin(a => a.UpdateAsync("system-a", Update(name: " ", role: "Not A Role", icon: "<script>", sortOrder: 5000), default)));
        Assert.Equal(["Icon", "Name", "RequiredRole", "SortOrder"], invalid.Details!.Keys.Order());

        await Assert.ThrowsAsync<NotFoundException>(() => WithAdmin(a => a.UpdateAsync("nope", Update(), default)));
        Assert.Empty(audit.Events);
    }

    [Fact]
    public async Task The_admin_page_shows_whether_a_secret_is_set_but_never_the_secret()
    {
        var systems = await WithAdmin(a => a.ListAsync(default));
        var c = systems.Single(s => s.Id == "system-c");
        Assert.True(c.Connection.SecretConfigured);
        Assert.DoesNotContain("do-not-show-me", System.Text.Json.JsonSerializer.Serialize(systems), StringComparison.Ordinal);

        var roles = await WithAdmin(a => a.KnownRolesAsync(["auditor", "Bad Role"], default));
        Assert.Equal(["auditor", "portal-admin", "system-a-user", "system-c-user"], roles);
    }

    private sealed class Admin : IUserContext
    {
        public bool IsAuthenticated => true;
        public string? UserId => "admin-1";
        public string? UserName => "Ada Admin";
        public string? Email => null;
        public IReadOnlyCollection<string> Roles => [PortalRoles.Admin];
        public string? ClientId => null;
        public bool IsInRole(string role) => Roles.Contains(role);
    }
}

public sealed class AccountAdminTests : IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly IdentityDbContext db;
    private readonly RecordingAudit audit = new();
    private readonly List<string> revoked = [];
    private readonly AccountAdminService admin;
    private readonly AuditActor ada = new("acc-ada", "Ada Admin");

    public AccountAdminTests()
    {
        connection.Open();
        db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        var accounts = new AccountService(db, audit, TimeProvider.System);
        admin = new AccountAdminService(db, accounts, audit, RevocationRecorder.Create(revoked), TimeProvider.System);

        Add("acc-ada", "ada", "Ada Admin", ("ldap", "uuid-ada", [PortalRoles.Admin]));
        Add("acc-bea", "bea", "Bea Builder", ("ldap", "uuid-bea", ["system-a-user"]), ("partners", "p-bea", ["partner"]));
        Add("acc-cid", "cid", "Cid Clerk", ("partners", "p-cid", []));
        db.SaveChanges();
        db.ChangeTracker.Clear();
        audit.Events.Clear();
    }

    public void Dispose()
    {
        db.Dispose();
        connection.Dispose();
    }

    private void Add(string id, string userName, string name, params (string Provider, string Key, string[] Roles)[] logins) =>
        db.Accounts.Add(new PortalAccount
        {
            Id = id, UserName = userName, DisplayName = name, CreatedAtUtc = DateTimeOffset.UtcNow,
            Logins = [.. logins.Select(l => new AccountLogin
            {
                Provider = l.Provider, ProviderKey = l.Key, AccountId = id, Roles = [.. l.Roles], LinkedAtUtc = DateTimeOffset.UtcNow,
            })],
        });

    [Fact]
    public async Task Admins_find_people_by_name_user_name_or_email()
    {
        var all = await admin.ListAsync(null, new PageRequest(), default);
        Assert.Equal(["Ada Admin", "Bea Builder", "Cid Clerk"], all.Items.Select(a => a.DisplayName));
        Assert.Equal(["ldap", "partners"], all.Items[1].Providers);

        Assert.Equal(["acc-bea"], (await admin.ListAsync("BUILD", new PageRequest(), default)).Items.Select(a => a.Id));
        var page = await admin.ListAsync(null, new PageRequest(2, 2), default);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(["acc-cid"], page.Items.Select(a => a.Id));
    }

    [Fact]
    public async Task Given_roles_add_to_the_sign_in_roles_and_are_audited_with_the_admin()
    {
        var result = await admin.SetAccessAsync("acc-cid", new(true, ["system-b-user", "system-a-user"]), ada, default);

        Assert.Equal(AccessChangeOutcome.Changed, result.Outcome);
        Assert.Equal(["system-a-user", "system-b-user"], result.Account!.GrantedRoles);
        db.ChangeTracker.Clear();
        Assert.Equal(["system-a-user", "system-b-user"], (await new AccountUserStore(db).FindByIdAsync("acc-cid", default))!.Roles);

        var (action, data, actor) = Assert.Single(audit.Events);
        Assert.Equal("account.access_changed", action);
        Assert.Equal("system-a-user,system-b-user", data["rolesAdded"]);
        Assert.Equal(ada, actor);

        var removed = await admin.SetAccessAsync("acc-cid", new(true, ["system-b-user"]), ada, default);
        Assert.Equal(["system-b-user"], removed.Account!.Roles);
        Assert.Equal("system-a-user", audit.Events[^1].Data["rolesRemoved"]);
    }

    [Fact]
    public async Task A_switched_off_account_gets_no_tokens_and_its_refresh_tokens_are_revoked()
    {
        var result = await admin.SetAccessAsync("acc-bea", new(false, []), ada, default);

        Assert.False(result.Account!.IsActive);
        Assert.Equal(["acc-bea"], revoked);
        db.ChangeTracker.Clear();
        Assert.Null(await new AccountUserStore(db).FindByIdAsync("acc-bea", default));

        Assert.Equal(AccessChangeOutcome.Unchanged, (await admin.SetAccessAsync("acc-bea", new(false, null), ada, default)).Outcome);
        Assert.Single(audit.Events);
    }

    [Fact]
    public async Task Admins_cannot_lock_themselves_out()
    {
        Assert.Equal(AccessChangeOutcome.WouldLockOutSelf, (await admin.SetAccessAsync("acc-ada", new(false, []), ada, default)).Outcome);

        // Taking away a given admin role is refused when no sign-in grants it.
        db.AccountRoleGrants.Add(new AccountRoleGrant { AccountId = "acc-cid", Role = PortalRoles.Admin });
        await db.SaveChangesAsync();
        var cid = new AuditActor("acc-cid", "Cid Clerk");
        Assert.Equal(AccessChangeOutcome.WouldLockOutSelf, (await admin.SetAccessAsync("acc-cid", new(true, []), cid, default)).Outcome);

        // Ada's admin role comes from the directory, so she may still change her own given roles.
        Assert.Equal(AccessChangeOutcome.Changed, (await admin.SetAccessAsync("acc-ada", new(true, ["auditor"]), ada, default)).Outcome);
        Assert.Empty(revoked);
    }

    [Fact]
    public async Task Role_names_are_checked_and_unknown_accounts_reported()
    {
        var invalid = await admin.SetAccessAsync("acc-cid", new(true, ["system-a-user", "Root Access"]), ada, default);
        Assert.Equal(AccessChangeOutcome.InvalidRole, invalid.Outcome);
        Assert.Contains("Root Access", invalid.Detail, StringComparison.Ordinal);

        Assert.Equal(AccessChangeOutcome.NotFound, (await admin.SetAccessAsync("nobody", new(true, []), ada, default)).Outcome);
        Assert.Empty(audit.Events);
    }

    [Fact]
    public async Task An_admin_removes_a_sign_in_but_never_the_last_one()
    {
        Assert.Equal(UnlinkOutcome.Unlinked, await admin.UnlinkAsync("acc-bea", "partners", "p-bea", ada, default));
        Assert.Equal(UnlinkOutcome.LastSignIn, await admin.UnlinkAsync("acc-bea", "ldap", "uuid-bea", ada, default));

        var (action, _, actor) = Assert.Single(audit.Events);
        Assert.Equal("account.unlinked", action);
        Assert.Equal(ada, actor);
    }

    /// <summary>Records which subjects had their tokens revoked; nothing else of the token manager is used.</summary>
    public class RevocationRecorder : DispatchProxy
    {
        private List<string> revoked = null!;

        public static IOpenIddictTokenManager Create(List<string> revoked)
        {
            var proxy = Create<IOpenIddictTokenManager, RevocationRecorder>();
            ((RevocationRecorder)(object)proxy).revoked = revoked;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(IOpenIddictTokenManager.RevokeBySubjectAsync))
                throw new NotSupportedException(method?.Name);
            revoked.Add((string)args![0]!);
            return ValueTask.FromResult(1L);
        }
    }
}

/// <summary>Keeps every successful audit record: its action, data and actor.</summary>
internal sealed class RecordingAudit : IAuditLogger
{
    public List<(string Action, IReadOnlyDictionary<string, string?> Data, AuditActor? Actor)> Events { get; } = [];

    public AuditEvent Record(string action, string resourceType, string? resourceId = null, string outcome = AuditOutcome.Success,
        IReadOnlyDictionary<string, string?>? data = null, AuditActor? actor = null)
    {
        if (outcome == AuditOutcome.Success)
            Events.Add((action, data ?? new Dictionary<string, string?>(), actor));
        return new AuditEvent { SourceSystem = "test", Action = action, ResourceType = resourceType };
    }

    public Task<AuditEvent> WriteAsync(string action, string resourceType, string? resourceId = null, string outcome = AuditOutcome.Success,
        IReadOnlyDictionary<string, string?>? data = null, AuditActor? actor = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(Record(action, resourceType, resourceId, outcome, data, actor));
}
