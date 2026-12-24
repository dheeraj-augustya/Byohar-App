using Microsoft.Extensions.Logging;
using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Requests.Identity;
using Byohar.Application.Responses.Identity;
using Byohar.Infrastructure.Extensions;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Http;
using static Byohar.Shared.Permission.Permissions;

namespace Byohar.Infrastructure.Services.Identity
{
    public class PermissionService : IPermissionService
    {
        private readonly ApplicationDbContext _context;
        private readonly IHttpContextAccessor _httpContextAccessor;

        private readonly ILogger<PermissionService> _logger;

        public PermissionService(
            ILogger<PermissionService> logger,
            ApplicationDbContext context, IHttpContextAccessor httpContextAccessor)
        {
            _logger = logger;
            _context = context;
            _httpContextAccessor = httpContextAccessor;
        }
        public async Task<Result<PaginatedResult<PermissionsResponse>>> GetAllAsync(PermissionPagingRequest request)
        {
            try
            {
                var tenantId = GetTenantId();
                var query = _context.Permissions
                 .Where(p => !string.Equals(p.Description, SystemPreferencesPermissions.All) && !string.Equals(p.DisplayName, "Roles") && !string.Equals(p.Description, "Role Permissions") && p.TenantId == tenantId)
                 .GroupBy(x => x.Group)
                 .OrderBy(g => g.Key)
                 .Select(g => new PermissionsResponse
                 {
                     Group = g.Key,
                     PermissionDisplay = g.Select(p => new PermissionDisplay
                     {
                         Name = p.DisplayName,
                         Description = p.Description
                     }).ToList()
                 });
                var PermissionQuery = await query.ToPaginatedListAsync(request.PageNumber, request.PageSize);
                return Result<PaginatedResult<PermissionsResponse>>.Success(PermissionQuery);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PermissionService failed");
                return Result<PaginatedResult<PermissionsResponse>>.Fail("Something went wrong");
            }
        }

        private Guid? GetTenantId()
        {
            if (_httpContextAccessor.HttpContext?.Items?.TryGetValue("TenantId", out object tenantIdValue) ?? false)
            {
                if (Guid.TryParse(tenantIdValue?.ToString(), out Guid guidValue))
                {
                    return guidValue;
                }
            }

            return null;
        }
    }
}
