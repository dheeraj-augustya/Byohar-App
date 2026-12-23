using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Byohar.Infrastructure.Services.Caching;

/// <summary>
/// Wraps the Redis <see cref="IDistributedCache"/> so a Redis outage never fails a request.
/// On an error a read is a miss and a write is skipped, and Redis is not tried again for
/// <see cref="CacheSettings.CircuitBreakSeconds"/>, so requests don't each wait on a timeout.
/// Every user of IDistributedCache gets this, including the permission cache in the identity services.
/// </summary>
public sealed class ResilientDistributedCache : IDistributedCache
{
    private readonly IDistributedCache _inner;
    private readonly ILogger<ResilientDistributedCache> _logger;
    private readonly TimeSpan _breakFor;
    private long _skipUntilTicks;

    public ResilientDistributedCache(IDistributedCache inner, IOptions<CacheSettings> settings, ILogger<ResilientDistributedCache> logger)
    {
        _inner = inner;
        _logger = logger;
        _breakFor = TimeSpan.FromSeconds(Math.Max(1, settings.Value.CircuitBreakSeconds));
    }

    public byte[]? Get(string key) => Try(() => _inner.Get(key));

    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) =>
        TryAsync(() => _inner.GetAsync(key, token));

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) =>
        Try(() => { _inner.Set(key, value, options); return true; });

    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
        TryAsync(async () => { await _inner.SetAsync(key, value, options, token); return true; });

    public void Refresh(string key) => Try(() => { _inner.Refresh(key); return true; });

    public Task RefreshAsync(string key, CancellationToken token = default) =>
        TryAsync(async () => { await _inner.RefreshAsync(key, token); return true; });

    public void Remove(string key) => Try(() => { _inner.Remove(key); return true; });

    public Task RemoveAsync(string key, CancellationToken token = default) =>
        TryAsync(async () => { await _inner.RemoveAsync(key, token); return true; });

    /// <summary>
    /// Writes and reads a probe key on Redis itself, ignoring the circuit breaker.
    /// A success closes the breaker, so the cache comes back before the break time is up.
    /// </summary>
    public async Task<(bool Ok, string? Error)> ProbeAsync(CancellationToken ct)
    {
        try
        {
            var value = Guid.NewGuid().ToByteArray();
            await _inner.SetAsync("health:probe", value, new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1),
            }, ct);
            var back = await _inner.GetAsync("health:probe", ct);
            if (back == null || !back.AsSpan().SequenceEqual(value)) return (false, "Probe value did not read back.");

            Interlocked.Exchange(ref _skipUntilTicks, 0);
            return (true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trip(ex);
            return (false, ex.GetBaseException().Message);
        }
    }

    private bool IsBroken => DateTime.UtcNow.Ticks < Interlocked.Read(ref _skipUntilTicks);

    private T? Try<T>(Func<T> action)
    {
        if (IsBroken) return default;
        try { return action(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Trip(ex); return default; }
    }

    private async Task<T?> TryAsync<T>(Func<Task<T>> action)
    {
        if (IsBroken) return default;
        try { return await action(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Trip(ex); return default; }
    }

    private void Trip(Exception ex)
    {
        var until = DateTime.UtcNow.Add(_breakFor).Ticks;
        if (Interlocked.Exchange(ref _skipUntilTicks, until) < DateTime.UtcNow.Ticks)
            _logger.LogWarning(ex, "Redis unavailable; serving from the database for the next {Seconds}s.", _breakFor.TotalSeconds);
    }
}
