using System.Text.Json;
using System.Text.Json.Serialization;
using Byohar.Application.Interfaces.Common;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace Byohar.Infrastructure.Services.Caching;

public class CacheSettings
{
    /// <summary>Default lifetime of a cached query result.</summary>
    public int DefaultMinutes { get; set; } = 5;

    /// <summary>After a Redis error, Redis is skipped for this long so requests don't wait on timeouts.</summary>
    public int CircuitBreakSeconds { get; set; } = 30;
}

/// <summary>
/// <see cref="ITenantCache"/> on top of <see cref="IDistributedCache"/> (Redis or memory).
/// Keys look like <c>t:{tenantId}:{version}:{key}</c>; the version lives at <c>t:{tenantId}:ver</c>.
/// Redis errors are absorbed by <see cref="ResilientDistributedCache"/>: a failed read is a miss,
/// so the value is loaded from the database.
/// </summary>
public sealed class TenantCache : ITenantCache
{
    // Nulls are kept on purpose: if they were left out, a property with a default
    // (e.g. AddressResponse.Country = "India") would come back with the default instead of null.
    private static readonly JsonSerializerOptions Json = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
    };

    // Version keys outlive any entry, so an old version is never read again.
    private static readonly DistributedCacheEntryOptions VersionEntry = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(30),
    };

    private readonly IDistributedCache _cache;
    private readonly TimeSpan _defaultTtl;

    public TenantCache(IDistributedCache cache, IOptions<CacheSettings> settings)
    {
        _cache = cache;
        _defaultTtl = TimeSpan.FromMinutes(Math.Max(1, settings.Value.DefaultMinutes));
    }

    public async Task<T> GetOrCreateAsync<T>(
        Guid tenantId,
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        Func<T, bool>? shouldCache = null,
        CancellationToken ct = default)
    {
        var fullKey = $"t:{tenantId:N}:{await VersionAsync(tenantId, ct)}:{key}";

        var bytes = await _cache.GetAsync(fullKey, ct);
        if (bytes != null && Deserialize<T>(bytes) is { } hit) return hit;

        var value = await factory(ct);
        if (value == null || (shouldCache != null && !shouldCache(value))) return value;

        await _cache.SetAsync(fullKey, JsonSerializer.SerializeToUtf8Bytes(value, Json),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl ?? _defaultTtl }, ct);
        return value;
    }

    /// <remarks>If Redis is down this is skipped; entries are short-lived, so data is stale for at most one TTL.</remarks>
    public Task InvalidateAsync(Guid tenantId, CancellationToken ct = default) =>
        _cache.SetStringAsync(VersionKey(tenantId), NewVersion(), VersionEntry, ct);

    public async Task<T?> GetGlobalAsync<T>(string key, CancellationToken ct = default)
    {
        var bytes = await _cache.GetAsync($"g:{key}", ct);
        return bytes == null ? default : Deserialize<T>(bytes);
    }

    public Task SetGlobalAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) =>
        _cache.SetAsync($"g:{key}", JsonSerializer.SerializeToUtf8Bytes(value, Json),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl }, ct);

    public Task RemoveGlobalAsync(string key, CancellationToken ct = default) =>
        _cache.RemoveAsync($"g:{key}", ct);

    public async Task<CacheHealth> CheckAsync(CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (_cache is ResilientDistributedCache redis)
        {
            var (ok, error) = await redis.ProbeAsync(ct);
            return new CacheHealth("Redis", ok, Math.Round(sw.Elapsed.TotalMilliseconds, 1), error);
        }

        await _cache.SetStringAsync("health:probe", "ok", ct);
        var ok2 = await _cache.GetStringAsync("health:probe", ct) == "ok";
        return new CacheHealth("Memory", ok2, Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            ok2 ? null : "Probe value did not read back.");
    }

    private async Task<string> VersionAsync(Guid tenantId, CancellationToken ct)
    {
        var version = await _cache.GetStringAsync(VersionKey(tenantId), ct);
        if (version != null) return version;

        // Missing (first use, or evicted): start a fresh version so entries written
        // under an earlier one can never come back.
        version = NewVersion();
        await _cache.SetStringAsync(VersionKey(tenantId), version, VersionEntry, ct);
        return version;
    }

    /// <summary>An entry that no longer matches its type (after a deploy) counts as a miss.</summary>
    private static T? Deserialize<T>(byte[] bytes)
    {
        try { return JsonSerializer.Deserialize<T>(bytes, Json); }
        catch (JsonException) { return default; }
    }

    private static string VersionKey(Guid tenantId) => $"t:{tenantId:N}:ver";

    private static string NewVersion() => Guid.NewGuid().ToString("N")[..10];
}
