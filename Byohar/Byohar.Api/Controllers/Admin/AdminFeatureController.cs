using System.Security.Claims;
using Byohar.Api.Filters;
using Byohar.Api.Services.Admin;
using Byohar.Api.Services.Features;
using Byohar.Domain.Entities.Backup;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Controllers.Admin;

/// <summary>How a wedding's backup looks to the admin: whether it works, never whose Drive it is.</summary>
public record AdminBackupState(bool Connected, bool AutoBackup, DateTime? LastBackupOn, BackupStatus LastStatus,
    int PhotosCopied);

public record WeddingFeaturePage(List<FeatureState> Features, AdminBackupState Backup);

/// <param name="Overrides">How many weddings have their own setting for the feature.</param>
public record PlatformFeature(FeatureState Feature, int Overrides);

/// <summary>
/// Feature switches: for every wedding at once, or one wedding. Off stops a feature; Always on
/// lifts plan limits for it. Platform admins only; every change is in the audit log.
/// </summary>
[Route("api/Admin/features")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class AdminFeatureController : ControllerBase
{
    private readonly WeddingFeatureService _features;
    private readonly AdminAuditService _audit;
    private readonly ApplicationDbContext _db;

    public AdminFeatureController(WeddingFeatureService features, AdminAuditService audit, ApplicationDbContext db)
    {
        _features = features;
        _audit = audit;
        _db = db;
    }

    private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? "admin";

    private static string Detail(FeatureUpdate u) =>
        $"{WeddingFeatureService.Catalog.First(f => f.Code == u.Code).Name}: "
        + (u.Access switch { FeatureAccess.Allowed => "always on", FeatureAccess.Blocked => "off", _ => "default" })
        + (string.IsNullOrWhiteSpace(u.Reason) ? "" : $" · {u.Reason.Trim()}");

    /// <summary>Settings for every wedding, and how many weddings have their own.</summary>
    [HttpGet]
    public async Task<IActionResult> Everyone(CancellationToken ct)
    {
        var counts = await _features.OverrideCountsAsync(ct);
        var list = (await _features.ListAsync(WeddingFeatures.Everyone, ct))
            .Select(f => new PlatformFeature(f, counts.GetValueOrDefault(f.Code))).ToList();
        return Ok(Result<List<PlatformFeature>>.Success(list));
    }

    [HttpPost]
    public async Task<IActionResult> SetEveryone([FromBody] FeatureUpdate body, CancellationToken ct)
    {
        var result = await _features.SetAsync(WeddingFeatures.Everyone, body, AdminEmail, ct);
        if (!result.Succeeded) return Ok(result);
        await _audit.RecordAsync("feature.everyone", "feature", null, Detail(body), ct);
        return await Everyone(ct);
    }

    [HttpGet("weddings/{id:guid}")]
    public async Task<IActionResult> Wedding(Guid id, CancellationToken ct)
    {
        if (!await _db.Tenants.AnyAsync(t => t.Id == id, ct)) return Ok(Result<WeddingFeaturePage>.Fail("Wedding not found."));
        var backup = await _db.DriveConnections.AsNoTracking()
            .Where(c => c.TenantId == id)
            .Select(c => new AdminBackupState(true, c.AutoBackup, c.LastBackupOn, c.LastBackupStatus, c.PhotosCopied))
            .FirstOrDefaultAsync(ct) ?? new AdminBackupState(false, false, null, BackupStatus.None, 0);
        return Ok(Result<WeddingFeaturePage>.Success(new WeddingFeaturePage(await _features.ListAsync(id, ct), backup)));
    }

    [HttpPost("weddings/{id:guid}")]
    public async Task<IActionResult> SetWedding(Guid id, [FromBody] FeatureUpdate body, CancellationToken ct)
    {
        var result = await _features.SetAsync(id, body, AdminEmail, ct);
        if (!result.Succeeded) return Ok(result);
        await _audit.RecordAsync("wedding.feature", "wedding", id, Detail(body), ct);
        var page = await Wedding(id, ct);
        if (page is OkObjectResult { Value: Result<WeddingFeaturePage> r }) r.Messages = result.Messages;
        return page;
    }
}
