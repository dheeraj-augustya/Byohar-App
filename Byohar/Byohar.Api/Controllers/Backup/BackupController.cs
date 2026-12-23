using System.Net;
using System.Security.Claims;
using Byohar.Api.Services.Backup;
using Byohar.Application.Interfaces.User;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Backup;

/// <summary>
/// The owner's backups: connect Google Drive (backed up nightly and on request), or download
/// everything as an Excel file.
/// </summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class BackupController : ControllerBase
{
    private readonly DriveBackupService _backup;
    private readonly ITenantContext _tenant;
    private readonly IConfiguration _config;

    public BackupController(DriveBackupService backup, ITenantContext tenant, IConfiguration config)
    {
        _backup = backup;
        _tenant = tenant;
        _config = config;
    }

    /// <summary>This API's public address (same rule as invitation links).</summary>
    private string ApiBase =>
        _config["Invitations:PublicBaseUrl"]?.Trim().TrimEnd('/') is { Length: > 0 } configured
            ? configured
            : $"{Request.Scheme}://{Request.Host}";

    /// <summary>Must be listed under "Authorized redirect URIs" of the Google OAuth client.</summary>
    private string RedirectUri =>
        _config["Google:RedirectUri"]?.Trim() is { Length: > 0 } configured
            ? configured
            : $"{ApiBase}/api/Backup/google/callback";

    private Guid UserId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;

    private IActionResult NoWedding() => Ok(Result<BackupOverview>.Fail("Wedding not found."));

    [HttpGet]
    public async Task<IActionResult> Overview(CancellationToken ct) =>
        _tenant.TenantId is { } t ? Ok(Result<BackupOverview>.Success(await _backup.OverviewAsync(t, ct))) : NoWedding();

    /// <summary>Google's sign-in page address; the app opens it in the browser.</summary>
    [HttpPost("google/connect")]
    public async Task<IActionResult> Connect(CancellationToken ct) =>
        _tenant.TenantId is { } t ? Ok(await _backup.ConnectUrlAsync(t, UserId, RedirectUri, ct)) : NoWedding();

    /// <summary>Where Google sends the owner back after they allow (or refuse) access.</summary>
    [HttpGet("google/callback")]
    [AllowAnonymous]
    public async Task<ContentResult> Callback([FromQuery] string? state, [FromQuery] string? code,
        [FromQuery] string? error, CancellationToken ct)
    {
        var (ok, message) = await _backup.CompleteConnectAsync(state, code, error, RedirectUri, ct);
        return Content(BackupPages.Connected(ok, message), "text/html; charset=utf-8");
    }

    [HttpPost("now")]
    public async Task<IActionResult> BackupNow(CancellationToken ct) =>
        _tenant.TenantId is { } t ? Ok(await _backup.RequestBackupAsync(t, ct)) : NoWedding();

    [HttpPost("auto")]
    public async Task<IActionResult> Auto([FromBody] AutoBackupRequest body, CancellationToken ct) =>
        _tenant.TenantId is { } t ? Ok(await _backup.SetAutoBackupAsync(t, body.AutoBackup, ct)) : NoWedding();

    [HttpPost("google/disconnect")]
    public async Task<IActionResult> Disconnect(CancellationToken ct) =>
        _tenant.TenantId is { } t ? Ok(await _backup.DisconnectAsync(t, ct)) : NoWedding();

    /// <summary>A link, valid for 5 minutes, that downloads the backup workbook.</summary>
    [HttpPost("download-link")]
    public async Task<IActionResult> DownloadLink(CancellationToken ct) =>
        _tenant.TenantId is { } t ? Ok(await _backup.DownloadLinkAsync(t, ApiBase, ct)) : NoWedding();

    [HttpGet("file")]
    [AllowAnonymous]
    public async Task<IActionResult> Download([FromQuery] string? token, CancellationToken ct)
    {
        var file = await _backup.DownloadAsync(token, ct);
        if (file == null)
            return Content(BackupPages.Connected(false, "This download link has expired. Press Download again in the Shagun app."),
                "text/html; charset=utf-8");
        Response.Headers.CacheControl = "no-store";
        return File(file.Bytes, WeddingBackupWorkbook.ContentType, file.FileName);
    }
}

/// <summary>The small pages shown in the browser after Google sign-in or an expired link.</summary>
internal static class BackupPages
{
    public static string Connected(bool ok, string message)
    {
        var title = ok ? "Google Drive connected" : "Not connected";
        var body = ok
            ? $"Backups for <b>{WebUtility.HtmlEncode(message)}</b> will be saved in your Google Drive, in the folder “Shagun”. The first one starts now."
            : WebUtility.HtmlEncode(message);
        return $$"""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1"><meta name="robots" content="noindex">
            <title>{{title}} · Shagun</title>
            <style>
              body{margin:0;min-height:100vh;display:grid;place-items:center;padding:24px;box-sizing:border-box;
                font-family:system-ui,-apple-system,'Segoe UI',Roboto,sans-serif;background:linear-gradient(160deg,#6E1423,#2a0710);color:#1c1412}
              .card{max-width:420px;background:#fffaf2;border-radius:24px;padding:32px 28px;text-align:center;box-shadow:0 30px 80px rgba(0,0,0,.35)}
              .icon{width:64px;height:64px;border-radius:50%;display:grid;place-items:center;margin:0 auto 16px;font-size:32px;
                background:{{(ok ? "#e5f6ec" : "#fdecec")}};color:{{(ok ? "#18794e" : "#8a1c2b")}}}
              h1{margin:0 0 10px;font-size:22px;color:#6E1423} p{margin:0 0 8px;line-height:1.55;color:#4a3f3b}
              small{display:block;margin-top:18px;color:#8b7d77}
            </style></head><body><main class="card">
            <div class="icon">{{(ok ? "✓" : "!")}}</div><h1>{{title}}</h1><p>{{body}}</p>
            <small>You can close this page and go back to the Shagun app.</small>
            </main></body></html>
            """;
    }
}
