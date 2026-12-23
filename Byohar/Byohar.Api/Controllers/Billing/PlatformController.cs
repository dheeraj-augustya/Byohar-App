using System.Security.Claims;
using Byohar.Api.Services.Admin;
using Byohar.Api.Services.Billing;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Byohar.Api.Filters;

namespace Byohar.Api.Controllers.Billing;

/// <summary>The product owner's dashboard across all weddings: counts, plans and payments.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class PlatformController : ControllerBase
{
    public record ListBody(string? Search, string? Status, int Page = 1, int PageSize = 30);

    private readonly BillingService _billing;
    private readonly AdminAuditService _audit;

    public PlatformController(BillingService billing, AdminAuditService audit)
    {
        _billing = billing;
        _audit = audit;
    }

    private static readonly System.Globalization.CultureInfo India = new("en-IN");

    private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? "admin";

    /// <summary>Lets the app decide whether to show the platform dashboard. Never 404s.</summary>
    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var ok = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                 && await _billing.IsPlatformAdminAsync(userId, ct);
        return Ok(Result<bool>.Success(ok));
    }

    [HttpGet("overview")]
    [PlatformAdmin]
    public async Task<IActionResult> Overview(CancellationToken ct) =>
        Ok(Result<PlatformOverview>.Success(await _billing.OverviewAsync(ct)));

    [HttpPost("weddings")]
    [PlatformAdmin]
    public async Task<IActionResult> Weddings([FromBody] ListBody body, CancellationToken ct) =>
        Ok(Result<WeddingList>.Success(await _billing.WeddingsAsync(
            new WeddingListRequest(body.Search, body.Status, body.Page, body.PageSize), ct)));

    [HttpGet("weddings/{id:guid}")]
    [PlatformAdmin]
    public async Task<IActionResult> Wedding(Guid id, CancellationToken ct) =>
        Ok(await _billing.WeddingAsync(id, ct));

    [HttpPost("weddings/{id:guid}/activate")]
    [PlatformAdmin]
    public async Task<IActionResult> Activate(Guid id, [FromBody] ActivateRequest body, CancellationToken ct)
    {
        var result = await _billing.ActivateAsync(id, body, AdminEmail, ct);
        if (result.Succeeded && !result.Data.Replayed)
        {
            var plan = result.Data.Wedding.PlanName ?? "Plan";
            var detail = $"{plan} · ₹{body.AmountInr.ToString("N0", India)} · {body.Method}"
                         + (body.Days is int d ? $" · {d} days" : "")
                         + (string.IsNullOrWhiteSpace(body.Reference) ? "" : $" · ref {body.Reference}");
            await _audit.RecordAsync("wedding.activate", "wedding", id, detail, ct);
        }
        return Ok(result);
    }

    [HttpPost("weddings/{id:guid}/suspend")]
    [PlatformAdmin]
    public async Task<IActionResult> Suspend(Guid id, [FromBody] SuspendRequest body, CancellationToken ct)
    {
        var result = await _billing.SuspendAsync(id, body, ct);
        if (result.Succeeded)
            await _audit.RecordAsync(body.Suspended ? "wedding.pause" : "wedding.resume", "wedding", id,
                body.Suspended ? body.Reason : null, ct);
        return Ok(result);
    }

    [HttpPost("weddings/{id:guid}/card-language")]
    [PlatformAdmin]
    public async Task<IActionResult> CardLanguage(Guid id, [FromBody] CardLanguageRequest body, CancellationToken ct)
    {
        var result = await _billing.SetCardLanguageAsync(id, body.Language, ct);
        if (result.Succeeded) await _audit.RecordAsync("wedding.card-language", "wedding", id, body.Language.ToString(), ct);
        return Ok(result);
    }

    [HttpPost("requests/{id:guid}/dismiss")]
    [PlatformAdmin]
    public async Task<IActionResult> Dismiss(Guid id, CancellationToken ct)
    {
        var result = await _billing.DismissRequestAsync(id, ct);
        if (result.Succeeded) await _audit.RecordAsync("request.dismiss", "request", id, null, ct);
        return Ok(result);
    }

    [HttpGet("plans")]
    [PlatformAdmin]
    public async Task<IActionResult> Plans(CancellationToken ct) =>
        Ok(Result<List<PlanDto>>.Success(await _billing.PlansAsync(ct)));

    [HttpPost("plans/update")]
    [PlatformAdmin]
    public async Task<IActionResult> UpdatePlan([FromBody] PlanUpdate body, CancellationToken ct)
    {
        var result = await _billing.UpdatePlanAsync(body, ct);
        if (result.Succeeded)
        {
            var p = result.Data;
            var detail = $"₹{p.PriceInr.ToString("N0", India)} · {p.DurationDays} days · "
                         + $"{(p.MaxFamilies?.ToString() ?? "∞")} families · {(p.MaxPhotos?.ToString() ?? "∞")} photos"
                         + (p.IsActive ? "" : " · hidden");
            await _audit.RecordAsync("plan.update", "plan", p.Id, detail, ct);
        }
        return Ok(result);
    }
}
