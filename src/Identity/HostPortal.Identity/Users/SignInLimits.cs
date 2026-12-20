using System.Text.Json;
using System.Threading.RateLimiting;
using HostPortal.Caching;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace HostPortal.Identity.Users;

/// <summary>
/// Limits on password sign-in (section <c>SignInLimits</c>). Two limits work together:
/// <list type="bullet">
/// <item>a user name that gets too many wrong passwords is locked for a while, whoever is guessing and from where;</item>
/// <item>one client address may post only so many passwords a minute, whichever user names it tries.</item>
/// </list>
/// </summary>
public sealed class SignInLimitOptions
{
    public const string SectionName = "SignInLimits";

    /// <summary>Wrong passwords for one user name, within <see cref="FailureWindow"/>, that lock it. 0 turns the lock off.</summary>
    /// <remarks>Keep it below the directory's own lockout threshold, so the portal stops guessing before Active Directory locks the person out everywhere.</remarks>
    public int MaxFailures { get; set; } = 5;

    /// <summary>Wrong passwords older than this are forgotten.</summary>
    public TimeSpan FailureWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How long a locked user name is refused, even with the right password.</summary>
    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Password posts one client address may make per <see cref="PerClientWindow"/>. 0 turns the limit off.</summary>
    /// <remarks>Many people behind one company address share it, so keep it well above a busy morning's sign-ins.</remarks>
    public int PerClientPermitLimit { get; set; } = 30;

    public TimeSpan PerClientWindow { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>Where a user name stands: how many wrong passwords it has had, and whether it is locked.</summary>
public sealed record SignInFailures(int Count, DateTimeOffset WindowStart, DateTimeOffset? LockedUntil);

/// <summary>
/// Counts wrong passwords per user name and locks the name after too many. The counts live in the distributed cache
/// (Redis when configured), so every identity server instance sees the same lock; without Redis each instance counts
/// on its own. Updates are not atomic, so a burst of parallel guesses can get a few past the limit before the lock
/// lands; the per-address limit covers that case.
/// </summary>
public sealed class SignInLockout(IDistributedCache cache, IOptions<SignInLimitOptions> options, TimeProvider clock)
{
    private SignInLimitOptions Options => options.Value;

    public bool Enabled => Options.MaxFailures > 0;

    /// <summary>How much longer the user name is locked, or null when it is not.</summary>
    public async Task<TimeSpan?> LockedForAsync(string userName, CancellationToken cancellationToken)
    {
        if (!Enabled || await ReadAsync(userName, cancellationToken) is not { LockedUntil: { } until })
            return null;
        var left = until - clock.GetUtcNow();
        return left > TimeSpan.Zero ? left : null;
    }

    /// <summary>Records a wrong password. Returns true when this one locked the user name.</summary>
    public async Task<bool> RecordFailureAsync(string userName, CancellationToken cancellationToken)
    {
        if (!Enabled)
            return false;
        var now = clock.GetUtcNow();
        var current = await ReadAsync(userName, cancellationToken);
        if (current is null || now - current.WindowStart > Options.FailureWindow || current.LockedUntil <= now)
            current = new SignInFailures(0, now, null);

        var count = current.Count + 1;
        var locks = count >= Options.MaxFailures && current.LockedUntil is null;
        var next = current with { Count = count, LockedUntil = locks ? now + Options.LockoutDuration : current.LockedUntil };

        var keepUntil = Max(next.WindowStart + Options.FailureWindow, next.LockedUntil ?? now);
        await cache.SetAsync(Key(userName), JsonSerializer.SerializeToUtf8Bytes(next),
            new DistributedCacheEntryOptions { AbsoluteExpiration = keepUntil }, cancellationToken);
        return locks;
    }

    /// <summary>Forgets the wrong passwords after the right one.</summary>
    public Task ResetAsync(string userName, CancellationToken cancellationToken) =>
        Enabled ? cache.RemoveAsync(Key(userName), cancellationToken) : Task.CompletedTask;

    /// <summary>"15 minutes", "1 minute": the wait, rounded up, for the message on the page.</summary>
    public static string Describe(TimeSpan wait)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
        return minutes == 1 ? "1 minute" : $"{minutes} minutes";
    }

    /// <summary>One key per user name, whatever its case or surrounding spaces, as the directory sees it.</summary>
    public static string Key(string userName) =>
        CacheKeys.For("identity", "sign-in-failures", userName.Trim().ToLowerInvariant());

    private async Task<SignInFailures?> ReadAsync(string userName, CancellationToken cancellationToken)
    {
        var bytes = await cache.GetAsync(Key(userName), cancellationToken);
        if (bytes is null)
            return null;
        try
        {
            return JsonSerializer.Deserialize<SignInFailures>(bytes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}

public static class SignInLimitExtensions
{
    /// <summary>The rate limiting policy on the pages that take a password.</summary>
    public const string PasswordPolicy = "password-sign-in";

    public static IServiceCollection AddSignInLimits(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SignInLimitOptions>().Bind(configuration.GetSection(SignInLimitOptions.SectionName));
        services.TryAddTimeProvider();
        // Redis, when configured, is already registered as the distributed cache; this is the fallback without it.
        services.AddDistributedMemoryCache();
        services.AddScoped<SignInLockout>();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(PasswordPolicy, context => PartitionFor(context,
                context.RequestServices.GetRequiredService<IOptions<SignInLimitOptions>>().Value));
            limiter.OnRejected = async (rejected, cancellationToken) =>
            {
                var response = rejected.HttpContext.Response;
                if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                rejected.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("HostPortal.Identity.SignInLimits")
                    .LogWarning("Too many password attempts from {ClientAddress}", rejected.HttpContext.Connection.RemoteIpAddress);
                response.ContentType = "text/plain; charset=utf-8";
                await response.WriteAsync("Too many sign-in attempts from your network. Please wait a minute and try again.", cancellationToken);
            };
        });
        return services;
    }

    /// <summary>
    /// Only posts are limited (showing the page is free), one bucket per client address. Behind a load balancer the
    /// address comes from the forwarded headers, so trust them only from the balancer (<c>Gateway:KnownNetworks</c>).
    /// A request with no address comes from the in-process test server.
    /// </summary>
    public static RateLimitPartition<string> PartitionFor(HttpContext context, SignInLimitOptions options)
    {
        var address = context.Connection.RemoteIpAddress;
        if (!HttpMethods.IsPost(context.Request.Method) || options.PerClientPermitLimit <= 0 || address is null)
            return RateLimitPartition.GetNoLimiter(string.Empty);

        var key = (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = options.PerClientPermitLimit,
            Window = options.PerClientWindow,
            QueueLimit = 0,
        });
    }

    private static void TryAddTimeProvider(this IServiceCollection services)
    {
        if (services.All(s => s.ServiceType != typeof(TimeProvider)))
            services.AddSingleton(TimeProvider.System);
    }
}
