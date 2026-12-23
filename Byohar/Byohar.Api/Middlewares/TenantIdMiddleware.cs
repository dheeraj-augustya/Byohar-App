using Byohar.Application.Interfaces.Common;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Byohar.Api.Middlewares;

/// <summary>
/// Puts the signed-in user's wedding (tenant) in HttpContext.Items["TenantId"].
/// A user's tenant is set when the account is created and never changes, so it is
/// cached (Redis or memory) instead of reading the Users table on every request.
/// </summary>
public class TenantIdMiddleware
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromHours(12);
    private readonly RequestDelegate _next;

    public TenantIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ApplicationDbContext dbContext, ITenantCache cache)
    {
        var userIdClaim = context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (Guid.TryParse(userIdClaim, out var userId))
        {
            var key = CacheKeys.UserTenant(userId);
            var tenantId = await cache.GetGlobalAsync<Guid?>(key, context.RequestAborted);

            if (tenantId == null)
            {
                tenantId = await dbContext.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => (Guid?)u.TenantId)
                    .FirstOrDefaultAsync(context.RequestAborted);

                if (tenantId is { } found && found != Guid.Empty)
                    await cache.SetGlobalAsync(key, found, CacheFor, context.RequestAborted);
            }

            if (tenantId != null)
                context.Items["TenantId"] = tenantId.Value;
        }

        await _next(context);
    }
}
