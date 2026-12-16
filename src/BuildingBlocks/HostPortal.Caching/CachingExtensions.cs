using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HostPortal.Caching;

public sealed class PortalCachingOptions
{
    public const string SectionName = "Caching";

    /// <summary>Name of the connection string for Redis. Aspire sets <c>ConnectionStrings:redis</c> for us.</summary>
    public string RedisConnectionName { get; set; } = "redis";

    /// <summary>How long an entry lives in Redis.</summary>
    public TimeSpan DefaultExpiration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long an entry lives in this process's memory. Keep it short so instances see changes quickly.</summary>
    public TimeSpan DefaultLocalExpiration { get; set; } = TimeSpan.FromMinutes(1);
}

public static class CachingExtensions
{
    /// <summary>
    /// Registers <see cref="HybridCache"/>. When a Redis connection string is configured, Redis becomes the shared
    /// second level; without it (for example in tests) the cache works in memory only.
    /// </summary>
    public static IHostApplicationBuilder AddPortalCaching(this IHostApplicationBuilder builder)
    {
        var options = new PortalCachingOptions();
        builder.Configuration.GetSection(PortalCachingOptions.SectionName).Bind(options);

        var redis = builder.Configuration.GetConnectionString(options.RedisConnectionName);
        if (!string.IsNullOrWhiteSpace(redis))
        {
            builder.Services.AddStackExchangeRedisCache(redisOptions =>
            {
                redisOptions.Configuration = redis;
                redisOptions.InstanceName = "host-portal:";
            });
        }

        builder.Services.AddHybridCache(hybrid =>
        {
            hybrid.MaximumPayloadBytes = 1024 * 1024;
            hybrid.DefaultEntryOptions = new HybridCacheEntryOptions
            {
                Expiration = options.DefaultExpiration,
                LocalCacheExpiration = options.DefaultLocalExpiration,
            };
        });

        return builder;
    }
}
