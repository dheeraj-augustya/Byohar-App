using Byohar.Api.Services.Guests;
using Byohar.Application.Interfaces.User;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Guests;

/// <summary>Upload a guest list (CSV or Excel): check it first, then add the families.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class GuestImportController : ControllerBase
{
    private readonly GuestImportService _import;
    private readonly ITenantContext _tenant;

    public GuestImportController(GuestImportService import, ITenantContext tenant)
    {
        _import = import;
        _tenant = tenant;
    }

    /// <summary>Reads and checks the file; nothing is saved. Form fields: file, defaultEventId.</summary>
    [HttpPost("preview")]
    [RequestSizeLimit(GuestImportService.MaxFileBytes + 64 * 1024)]
    public async Task<IActionResult> Preview(IFormFile? file, [FromForm] Guid defaultEventId, CancellationToken ct)
    {
        if (_tenant.TenantId is not { } tenantId) return Ok(Result<ImportPreview>.Fail("Wedding not found."));
        if (file == null || file.Length == 0) return Ok(Result<ImportPreview>.Fail("Choose a file to upload."));
        if (file.Length > GuestImportService.MaxFileBytes)
            return Ok(Result<ImportPreview>.Fail("The file is too large (5 MB max)."));
        await using var stream = file.OpenReadStream();
        return Ok(await _import.PreviewAsync(tenantId, stream, file.FileName, defaultEventId, ct));
    }

    /// <summary>Adds the checked families. Invitations wait for the owner unless SendInvitations is true.</summary>
    [HttpPost]
    public async Task<IActionResult> Import([FromBody] ImportRequest request, CancellationToken ct) =>
        _tenant.TenantId is { } tenantId
            ? Ok(await _import.ImportAsync(tenantId, request, ct))
            : Ok(Result<ImportResult>.Fail("Wedding not found."));

    /// <summary>An example file to fill in (no login: it holds no data).</summary>
    [HttpGet("template")]
    [AllowAnonymous]
    public IActionResult Template() =>
        File(GuestImportService.TemplateCsv(), "text/csv", "Shagun guest list.csv");
}
