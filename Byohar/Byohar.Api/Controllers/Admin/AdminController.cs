using System.Security.Claims;
using System.Text;
using Byohar.Api.Filters;
using Byohar.Api.Services.Account;
using Byohar.Api.Services.Admin;
using Byohar.Api.Services.Billing;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Admin;

/// <summary>
/// Admin panel API: every account, payment, request and activity across the platform.
/// Platform admins only (Platform:AdminEmails); anyone else gets 404, no login gets 401.
/// Wedding, plan and activation endpoints stay on <see cref="Billing.PlatformController"/>.
/// </summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class AdminController : ControllerBase
{
    private readonly AdminService _admin;
    private readonly BillingService _billing;
    private readonly AdminAuditService _audit;

    public AdminController(AdminService admin, BillingService billing, AdminAuditService audit)
    {
        _admin = admin;
        _billing = billing;
        _audit = audit;
    }

    /// <summary>Returns the result, and writes an audit entry when it succeeded.</summary>
    private async Task<IActionResult> Audited(Byohar.Shared.Wrapper.IResult result, string action, string type, Guid? id, string? detail,
        CancellationToken ct)
    {
        if (result.Succeeded) await _audit.RecordAsync(action, type, id, detail, ct);
        return Ok(result);
    }

    private Guid AdminId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;

    // ── Users ──

    /// <summary>All user accounts, with their wedding, plan and last sign-in. Status: active | inactive | locked | unverified.</summary>
    [HttpPost("users")]
    public async Task<IActionResult> Users([FromBody] UserListRequest body, CancellationToken ct) =>
        Ok(Result<UserList>.Success(await _admin.UsersAsync(body, ct)));

    /// <summary>One account in full: profile, roles, wedding, sign-in history and payments.</summary>
    [HttpGet("users/{id:guid}")]
    public async Task<IActionResult> UserDetail(Guid id, CancellationToken ct) =>
        Ok(await _admin.UserAsync(id, _billing, ct));

    [HttpPost("users/{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, [FromBody] UserStatusRequest body, CancellationToken ct) =>
        await Audited(await _admin.SetUserActiveAsync(id, body.Active, AdminId, ct),
            body.Active ? "user.activate" : "user.deactivate", "user", id, null, ct);

    [HttpPost("users/{id:guid}/unlock")]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct) =>
        await Audited(await _admin.UnlockAsync(id, ct), "user.unlock", "user", id, null, ct);

    [HttpPost("users/{id:guid}/sign-out")]
    public async Task<IActionResult> SignOutEverywhere(Guid id, CancellationToken ct) =>
        await Audited(await _admin.SignOutEverywhereAsync(id, ct), "user.sign-out", "user", id, null, ct);

    /// <summary>Emails the user a 6-digit code to set a new password. The admin never sees the password.</summary>
    [HttpPost("users/{id:guid}/send-reset-code")]
    public async Task<IActionResult> SendResetCode(Guid id, [FromServices] PasswordResetService reset, CancellationToken ct)
    {
        var result = await _admin.SendResetCodeAsync(id, reset, ct);
        return await Audited(result, "user.reset-code", "user", id, result.Succeeded ? result.Data : null, ct);
    }

    // ── Payments, requests, activity ──

    [HttpPost("payments")]
    public async Task<IActionResult> Payments([FromBody] PaymentListRequest body, CancellationToken ct) =>
        Ok(Result<PaymentList>.Success(await _admin.PaymentsAsync(body, ct)));

    /// <summary>Upgrade requests. Status: pending (default) | activated | dismissed | all.</summary>
    [HttpGet("requests")]
    public async Task<IActionResult> Requests([FromQuery] string? status, CancellationToken ct) =>
        Ok(Result<List<RequestRow>>.Success(await _admin.RequestsAsync(status, ct)));

    [HttpGet("activity")]
    public async Task<IActionResult> Activity([FromQuery] int take = 50, CancellationToken ct = default) =>
        Ok(Result<List<ActivityItem>>.Success(await _admin.ActivityAsync(take, ct)));

    // ── Audit log ──

    /// <summary>What admins did, newest first. Filter by search, target type (wedding | user | plan | request | export), target id and dates.</summary>
    [HttpPost("audit")]
    public async Task<IActionResult> Audit([FromBody] AuditListRequest body, CancellationToken ct) =>
        Ok(Result<AuditList>.Success(await _audit.ListAsync(body, ct)));

    [HttpGet("system")]
    public async Task<IActionResult> SystemInfo(CancellationToken ct) =>
        Ok(Result<SystemInfo>.Success(await _admin.SystemAsync(_billing, ct)));

    // ── CSV exports ──

    private FileContentResult CsvFile(string csv, string name) =>
        File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv",
            $"{name}-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");

    [HttpGet("export/users")]
    public async Task<IActionResult> ExportUsers(CancellationToken ct)
    {
        var csv = await _admin.UsersCsvAsync(ct);
        await _audit.RecordAsync("export.users", "export", null, "All users as CSV", ct);
        return CsvFile(csv, "shagun-users");
    }

    [HttpGet("export/weddings")]
    public async Task<IActionResult> ExportWeddings(CancellationToken ct)
    {
        var csv = await _admin.WeddingsCsvAsync(_billing, ct);
        await _audit.RecordAsync("export.weddings", "export", null, "All weddings as CSV", ct);
        return CsvFile(csv, "shagun-weddings");
    }

    [HttpGet("export/payments")]
    public async Task<IActionResult> ExportPayments(CancellationToken ct)
    {
        var csv = await _admin.PaymentsCsvAsync(ct);
        await _audit.RecordAsync("export.payments", "export", null, "All payments as CSV", ct);
        return CsvFile(csv, "shagun-payments");
    }
}
