namespace Byohar.Application.Interfaces.Common;

/// <summary>
/// Cache for data that belongs to one wedding (tenant). Backed by Redis when
/// <c>ConnectionStrings:Redis</c> is set, otherwise by process memory.
/// <para>
/// Every key is stored under the tenant's current "version". <see cref="InvalidateAsync"/>
/// moves the tenant to a new version, so all of its old entries stop being read at once
/// (Redis has no cheap "delete by prefix"); they then expire on their own.
/// </para>
/// Cache failures never fail a request: on a Redis error the value is loaded from the database.
/// </summary>
public interface ITenantCache
{
    /// <summary>Returns the cached value, or runs <paramref name="factory"/> and caches its result.</summary>
    /// <param name="shouldCache">Return false to skip caching a result (for example a failed <c>Result</c>).</param>
    Task<T> GetOrCreateAsync<T>(
        Guid tenantId,
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? ttl = null,
        Func<T, bool>? shouldCache = null,
        CancellationToken ct = default);

    /// <summary>Drops every cached entry of the tenant. Called after any change to its data.</summary>
    Task InvalidateAsync(Guid tenantId, CancellationToken ct = default);

    /// <summary>A small value not tied to a tenant's data version, such as a user's tenant id.</summary>
    Task<T?> GetGlobalAsync<T>(string key, CancellationToken ct = default);

    Task SetGlobalAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default);

    Task RemoveGlobalAsync(string key, CancellationToken ct = default);

    /// <summary>Round-trips a probe key, for the admin System page.</summary>
    Task<CacheHealth> CheckAsync(CancellationToken ct = default);
}

/// <param name="Provider">"Redis" or "Memory".</param>
/// <param name="Healthy">The probe value was written and read back.</param>
/// <param name="LatencyMs">Time for the write and read, in milliseconds.</param>
/// <param name="Message">What went wrong, when not healthy.</param>
public record CacheHealth(string Provider, bool Healthy, double LatencyMs, string? Message);

/// <summary>Cache keys shared by more than one class.</summary>
public static class CacheKeys
{
    /// <summary>The wedding a login belongs to (see TenantIdMiddleware).</summary>
    public static string UserTenant(Guid userId) => $"user-tenant:{userId:N}";
}

/// <summary>
/// Marks a MediatR query whose result is cached per tenant by the caching pipeline.
/// The cache key is built from the query's type and all its properties, so different
/// filters and pages get separate entries.
/// </summary>
public interface ITenantCachedQuery
{
    /// <summary>How long a result stays cached. Null uses the default (Caching:DefaultMinutes).</summary>
    TimeSpan? CacheDuration => null;
}
