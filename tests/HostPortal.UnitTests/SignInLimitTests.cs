using System.Net;
using System.Threading.RateLimiting;
using HostPortal.Identity.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HostPortal.UnitTests;

public sealed class SignInLockoutTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));

    private SignInLockout Lockout(SignInLimitOptions? options = null) => new(
        new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions { Clock = new SystemClockAdapter(_clock) })),
        Options.Create(options ?? new SignInLimitOptions()), _clock);

    [Fact]
    public async Task The_fifth_wrong_password_locks_the_name_for_fifteen_minutes_then_it_starts_again()
    {
        var lockout = Lockout();
        for (var i = 1; i <= 4; i++)
            Assert.False(await lockout.RecordFailureAsync("dave", default));
        Assert.Null(await lockout.LockedForAsync("dave", default));

        Assert.True(await lockout.RecordFailureAsync("dave", default));
        Assert.Equal(TimeSpan.FromMinutes(15), await lockout.LockedForAsync("dave", default));

        _clock.Now += TimeSpan.FromMinutes(14);
        Assert.Equal(TimeSpan.FromMinutes(1), await lockout.LockedForAsync("dave", default));

        _clock.Now += TimeSpan.FromMinutes(1);
        Assert.Null(await lockout.LockedForAsync("dave", default));
        // A fresh count: one wrong password after the lock does not lock again.
        Assert.False(await lockout.RecordFailureAsync("dave", default));
        Assert.Null(await lockout.LockedForAsync("dave", default));
    }

    [Fact]
    public async Task Wrong_passwords_older_than_the_window_are_forgotten()
    {
        var lockout = Lockout();
        for (var i = 1; i <= 4; i++)
            await lockout.RecordFailureAsync("dave", default);

        _clock.Now += TimeSpan.FromMinutes(16);
        Assert.False(await lockout.RecordFailureAsync("dave", default));
        Assert.Null(await lockout.LockedForAsync("dave", default));
    }

    [Fact]
    public async Task The_right_password_clears_the_count()
    {
        var lockout = Lockout();
        for (var i = 1; i <= 4; i++)
            await lockout.RecordFailureAsync("dave", default);
        await lockout.ResetAsync("dave", default);

        for (var i = 1; i <= 4; i++)
            Assert.False(await lockout.RecordFailureAsync("dave", default));
    }

    [Fact]
    public async Task One_name_whatever_its_case_or_spaces_and_other_names_are_counted_apart()
    {
        var lockout = Lockout(new SignInLimitOptions { MaxFailures = 2 });
        await lockout.RecordFailureAsync("Dave", default);
        Assert.True(await lockout.RecordFailureAsync("  dave ", default));

        Assert.NotNull(await lockout.LockedForAsync("DAVE", default));
        Assert.Null(await lockout.LockedForAsync("erin", default));
    }

    [Fact]
    public async Task Max_failures_zero_turns_the_lock_off()
    {
        var lockout = Lockout(new SignInLimitOptions { MaxFailures = 0 });
        for (var i = 1; i <= 20; i++)
            Assert.False(await lockout.RecordFailureAsync("dave", default));
        Assert.Null(await lockout.LockedForAsync("dave", default));
    }

    [Theory]
    [InlineData(15, "15 minutes")]
    [InlineData(0.5, "1 minute")]
    [InlineData(1.2, "2 minutes")]
    public void The_wait_is_rounded_up_to_whole_minutes(double minutes, string text) =>
        Assert.Equal(text, SignInLockout.Describe(TimeSpan.FromMinutes(minutes)));

    private sealed class SystemClockAdapter(TimeProvider time) : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow => time.GetUtcNow();
    }
}

public sealed class PasswordRateLimitTests
{
    private static HttpContext Request(string method, string? address)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Connection.RemoteIpAddress = address is null ? null : IPAddress.Parse(address);
        return context;
    }

    private static RateLimiter Limiter(HttpContext context, SignInLimitOptions? options = null)
    {
        var partition = SignInLimitExtensions.PartitionFor(context, options ?? new SignInLimitOptions());
        return partition.Factory(partition.PartitionKey);
    }

    [Fact]
    public void One_address_may_post_thirty_passwords_a_minute()
    {
        var limiter = Limiter(Request("POST", "203.0.113.7"));
        for (var i = 1; i <= 30; i++)
            Assert.True(limiter.AttemptAcquire().IsAcquired, $"attempt {i}");
        Assert.False(limiter.AttemptAcquire().IsAcquired);
    }

    [Fact]
    public void Each_address_has_its_own_bucket_and_mapped_addresses_count_as_the_same()
    {
        var options = new SignInLimitOptions();
        Assert.Equal(
            SignInLimitExtensions.PartitionFor(Request("POST", "203.0.113.7"), options).PartitionKey,
            SignInLimitExtensions.PartitionFor(Request("POST", "::ffff:203.0.113.7"), options).PartitionKey);
        Assert.NotEqual(
            SignInLimitExtensions.PartitionFor(Request("POST", "203.0.113.7"), options).PartitionKey,
            SignInLimitExtensions.PartitionFor(Request("POST", "203.0.113.8"), options).PartitionKey);
    }

    [Theory]
    [InlineData("GET", "203.0.113.7", 30)]   // showing the page is free
    [InlineData("POST", null, 30)]           // the in-process test server has no address
    [InlineData("POST", "203.0.113.7", 0)]   // turned off
    public void Some_requests_are_not_limited(string method, string? address, int permitLimit)
    {
        var limiter = Limiter(Request(method, address), new SignInLimitOptions { PerClientPermitLimit = permitLimit });
        for (var i = 1; i <= 100; i++)
            Assert.True(limiter.AttemptAcquire().IsAcquired);
    }
}
