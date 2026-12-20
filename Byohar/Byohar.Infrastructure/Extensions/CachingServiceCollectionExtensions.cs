using Byohar.Application.Interfaces.Common;
using Byohar.Infrastructure.Services.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Byohar.Infrastructure.Extensions;

public static class CachingServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="Microsoft.Extensions.Caching.Distributed.IDistributedCache"/> and <see cref="ITenantCache"/>.
    /// Uses Redis when <c>ConnectionStrings:Redis</c> is set (e.g. "localhost:6379"),
    /// otherwise an in-process memory cache so local runs need no Redis.
    /// </summary>
    public static IServiceCollection AddAppCaching(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CacheSettings>(configuration.GetSection("Caching"));

        var redis = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis))
        {
            services.AddDistributedMemoryCache();
        }
        else
        {
            var options = ConfigurationOptions.Parse(redis);
            options.AbortOnConnectFail = false; // start even if Redis is down; it reconnects in the background
            options.ConnectTimeout = Math.Min(options.ConnectTimeout, 3000);
            options.SyncTimeout = Math.Min(options.SyncTimeout, 1000);
            options.AsyncTimeout = Math.Min(options.AsyncTimeout, 1000);

            services.AddStackExchangeRedisCache(o =>
            {
                o.ConfigurationOptions = options;
                o.InstanceName = configuration["Caching:InstanceName"] ?? "byohar:";
            });

            // Wrap Redis so an outage turns into cache misses instead of failed requests,
            // for every IDistributedCache user (login permissions included).
            var redisCache = services.Last(d => d.ServiceType == typeof(IDistributedCache));
            services.Remove(redisCache);
            services.AddSingleton<IDistributedCache>(sp => new ResilientDistributedCache(
                (IDistributedCache)(redisCache.ImplementationInstance
                    ?? redisCache.ImplementationFactory?.Invoke(sp)
                    ?? ActivatorUtilities.CreateInstance(sp, redisCache.ImplementationType!)),
                sp.GetRequiredService<IOptions<CacheSettings>>(),
                sp.GetRequiredService<ILogger<ResilientDistributedCache>>()));
        }

        services.AddSingleton<ITenantCache, TenantCache>();
        return services;
    }
}
