using Byohar.Api.Services.Billing;
using Byohar.Application.Interfaces.User;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Billing;

/// <summary>The signed-in owner's own plan: usage, limits, and asking for an upgrade.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class SubscriptionController : ControllerBase
{
    private readonly BillingService _billing;
    private readonly ITenantContext _tenant;

    public SubscriptionController(BillingService billing, ITenantContext tenant)
    {
        _billing = billing;
        _tenant = tenant;
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct) =>
        _tenant.TenantId is { } id ? Ok(await _billing.MineAsync(id, ct)) : Unauthorized();

    [HttpPost("request-upgrade")]
    public async Task<IActionResult> RequestUpgrade([FromBody] UpgradeAsk ask, CancellationToken ct) =>
        _tenant.TenantId is { } id ? Ok(await _billing.RequestUpgradeAsync(id, ask, ct)) : Unauthorized();
}
