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

    /// <summary>"q:GetAllGuestQuery:&lt;hash of the query's JSON&gt;".</summary>
    private static string KeyFor(TRequest request)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(request, request.GetType());
        var hash = Convert.ToHexString(SHA256.HashData(json), 0, 12);
        return $"q:{typeof(TRequest).Name}:{hash}";
    }
}
