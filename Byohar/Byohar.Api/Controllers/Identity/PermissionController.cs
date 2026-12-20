using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Requests.Identity;
using Byohar.Shared.Constants.Api;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Identity
{
    // Account and role management: platform admins only. Wedding owners never need it
    // (each wedding has one owner account), and every owner has the "Admin" role.
    [Microsoft.AspNetCore.Authorization.Authorize]
    [Byohar.Api.Filters.PlatformAdmin]
    public class PermissionController : BaseApiController<PermissionController>
    {
        private readonly IPermissionService _permissionService;

        public PermissionController(IPermissionService permissionService)
        {
            _permissionService = permissionService;
        }   
        
        [HttpPost(ApiConstants.GetAll)]
        public async Task<IActionResult> GetAll(PermissionPagingRequest request)
        {
            var permissions = await _permissionService.GetAllAsync(request);
            return Ok(permissions);
        }


    }
}
