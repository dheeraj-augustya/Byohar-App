using MediatR;

namespace Byohar.Api.Services.Tenancy;

/// <summary>
/// Runs work for one wedding outside a web request (background jobs). Repositories and the
/// DbContext read the wedding from HttpContext.Items, so each run gets its own scope with a
/// background HttpContext saying which wedding it is.
/// </summary>
public static class WeddingScope
{
    public static async Task<TResponse> SendAsync<TResponse>(IServiceScopeFactory scopes, Guid tenantId,
        IRequest<TResponse> request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        accessor.HttpContext.Items["TenantId"] = tenantId;
        try
        {
            return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(request, ct);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }
}
