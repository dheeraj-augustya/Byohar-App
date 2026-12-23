using Byohar.Api.Services.Features;
using Byohar.Application.Interfaces.User;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Backup;

/// <summary>Which features the platform admin has switched off for the owner's wedding.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class FeatureController : ControllerBase
{
    private readonly WeddingFeatureService _features;
    private readonly ITenantContext _tenant;

    public FeatureController(WeddingFeatureService features, ITenantContext tenant)
    {
        _features = features;
        _tenant = tenant;
    }

    [HttpGet]
    public async Task<IActionResult> Mine(CancellationToken ct) =>
        Ok(_tenant.TenantId is { } t
            ? Result<List<OwnerFeature>>.Success(await _features.ForOwnerAsync(t, ct))
            : Result<List<OwnerFeature>>.Fail("Wedding not found."));
}
