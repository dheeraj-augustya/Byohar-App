using System.Security.Cryptography;
using System.Text.Json;
using Byohar.Application.Interfaces.Common;
using Byohar.Application.Interfaces.User;
using Byohar.Shared.Wrapper;
using MediatR;

namespace Byohar.Application.Behaviours;

/// <summary>
/// Caches the result of every <see cref="ITenantCachedQuery"/> per wedding.
/// Failed results are never cached, and requests without a tenant skip the cache.
/// Writes clear the cache in <c>ApplicationDbContext.SaveChangesAsync</c>.
/// </summary>
public class TenantCachingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly ITenantCache _cache;
    private readonly ITenantContext _tenant;

    public TenantCachingBehavior(ITenantCache cache, ITenantContext tenant)
    {
        _cache = cache;
        _tenant = tenant;
    }

    public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (request is not ITenantCachedQuery cached || _tenant.TenantId is not { } tenantId)
            return next();

        return _cache.GetOrCreateAsync(
            tenantId,
            KeyFor(request),
            _ => next(),
            cached.CacheDuration,
            response => response is not IResult r || r.Succeeded,
            ct);
    }

    /// <summary>
    /// "q:GetAllGuestQuery:&lt;hash&gt;". The hash covers the full type name and every property,
    /// so two queries with the same class name, or different filters and pages, never share an entry.
    /// </summary>
    private static string KeyFor(TRequest request)
    {
        var type = request.GetType();
        var json = JsonSerializer.SerializeToUtf8Bytes(request, type);
        var name = System.Text.Encoding.UTF8.GetBytes(type.FullName ?? type.Name);
        var hash = Convert.ToHexString(SHA256.HashData([.. name, .. json]), 0, 12);
        return $"q:{type.Name}:{hash}";
    }
}
