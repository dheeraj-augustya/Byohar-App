using System.Security.Claims;
using Byohar.Api.Filters;
using Byohar.Api.Services.Admin;
using Byohar.Api.Services.Symbols;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Byohar.Api.Controllers.Invitations;

/// <summary>The symbols families can put on their cards (platform admins only; everyone else gets 404).</summary>
[Route("api/Admin/symbols")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class SymbolController(SymbolService symbols, AdminAuditService audit) : ControllerBase
{
    private const string Target = "symbol";
    private const int MaxRequest = SymbolPicture.MaxBytes + 64 * 1024;

    private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? "admin";

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Ok(Byohar.Shared.Wrapper.Result<List<SymbolDto>>.Success(await symbols.ListAsync(ct)));

    /// <summary>Checks and cleans a file without saving it, so the admin sees what will be stored.</summary>
    [HttpPost("file-preview")]
    [RequestSizeLimit(MaxRequest)]
    public async Task<IActionResult> Preview(IFormFile? file, CancellationToken ct) => Ok(await symbols.PreviewAsync(file, ct));

    [HttpPost]
    [RequestSizeLimit(MaxRequest)]
    public async Task<IActionResult> Create([FromForm] SymbolForm form, CancellationToken ct)
    {
        var result = await symbols.SaveAsync(null, form, AdminEmail, ct);
        if (result.Succeeded) await audit.RecordAsync("symbol.create", Target, result.Data.Id, null, ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}")]
    [RequestSizeLimit(MaxRequest)]
    public async Task<IActionResult> Update(Guid id, [FromForm] SymbolForm form, CancellationToken ct)
    {
        var result = await symbols.SaveAsync(id, form, AdminEmail, ct);
        if (result.Succeeded) await audit.RecordAsync("symbol.update", Target, id, form.File == null ? null : "new file", ct);
        return Ok(result);
    }

    [HttpPost("order")]
    public async Task<IActionResult> Reorder([FromBody] SymbolOrder order, CancellationToken ct)
    {
        var result = await symbols.ReorderAsync(order.Ids ?? [], ct);
        if (result.Succeeded) await audit.RecordAsync("symbol.update", Target, null, "changed the order", ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/visible")]
    public async Task<IActionResult> Show(Guid id, [FromBody] SymbolVisibility change, CancellationToken ct)
    {
        var result = await symbols.ShowAsync(id, change.Visible, AdminEmail, ct);
        if (result.Succeeded) await audit.RecordAsync("symbol.update", Target, id, change.Visible ? "shown to families" : "hidden from families", ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await symbols.DeleteAsync(id, ct);
        // The symbol is gone, so its name goes in the detail.
        if (result.Succeeded) await audit.RecordAsync("symbol.delete", Target, id, result.Data, ct);
        return Ok(result);
    }

    /// <summary>A picture symbol, small, for web pages. Cards are public, so their symbols are too.</summary>
    [HttpGet("/symbols/{id:guid}-{version:int}.png")]
    [AllowAnonymous]
    [EnableRateLimiting("public-files")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public async Task<IActionResult> Image(Guid id, int version, CancellationToken ct)
    {
        if (await symbols.ImageAsync(id, ct) is not { } image) return NotFound();
        // Card pages run without an origin, and "Download card" reads the picture into the JPG.
        Response.Headers.AccessControlAllowOrigin = "*";
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(image, "image/png");
    }
}
