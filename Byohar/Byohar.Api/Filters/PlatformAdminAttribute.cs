using System.Security.Claims;
using Byohar.Api.Services.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Byohar.Api.Filters;

/// <summary>
/// Only platform admins (emails in Platform:AdminEmails) get through; everyone else, signed in
/// or not, gets 404 so the endpoint doesn't reveal it exists. Actions marked [AllowAnonymous]
/// are skipped, so a controller can keep a few public actions (e.g. forgot password).
/// Deliberately not an Identity role: every wedding owner has the "Admin" role.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class PlatformAdminAttribute : TypeFilterAttribute
{
    public PlatformAdminAttribute() : base(typeof(PlatformAdminFilter)) { }
}

public class PlatformAdminFilter : IAsyncAuthorizationFilter
{
    private readonly BillingService _billing;

    public PlatformAdminFilter(BillingService billing) => _billing = billing;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any()) return;

        var id = context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(id, out var userId)
            || !await _billing.IsPlatformAdminAsync(userId, context.HttpContext.RequestAborted))
            context.Result = new NotFoundResult();
    }
}
