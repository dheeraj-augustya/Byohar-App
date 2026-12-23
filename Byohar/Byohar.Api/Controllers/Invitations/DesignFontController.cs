#nullable enable
using System.Security.Claims;
using Byohar.Api.Filters;
using Byohar.Api.Services.Admin;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Invitations.Themes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Byohar.Api.Controllers.Invitations;

public record FontChange(string? Name, bool IsActive);

/// <summary>The fonts themes can use (platform admins only; everyone else gets 404).</summary>
[Route("api/Admin/fonts")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class DesignFontController(AdminAuditService audit) : BaseApiController<DesignFontController>
{
    private const string Target = "font";
    private const int MostFiles = 10;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _mediator.Send(new GetFontsQuery(), ct));

    [HttpPost]
    [RequestSizeLimit(MostFiles * DesignFontHandler.MaxBytes)]
    public async Task<IActionResult> Add([FromForm] List<IFormFile> files, [FromForm] string? license, CancellationToken ct)
    {
        var command = new AddFontCommand { License = license, Editor = User.FindFirstValue(ClaimTypes.Email) ?? "admin" };
        foreach (var file in files.Take(MostFiles))
        {
            using var bytes = new MemoryStream();
            await file.CopyToAsync(bytes, ct);
            command.Files.Add(bytes.ToArray());
        }
        var result = await _mediator.Send(command, ct);
        if (result.Succeeded) await audit.RecordAsync("font.create", Target, null, string.Join(", ", files.Select(f => Path.GetFileName(f.FileName)))[..Math.Min(200, files.Sum(f => Path.GetFileName(f.FileName).Length + 2) - 2)], ct);
        return Ok(result);
    }

    [HttpPost("show")]
    public async Task<IActionResult> Show([FromBody] FontChange change, CancellationToken ct)
    {
        var result = await _mediator.Send(new ShowFontCommand { Name = change.Name ?? "", IsActive = change.IsActive }, ct);
        if (result.Succeeded) await audit.RecordAsync("font.update", Target, null, $"{change.Name}: {(change.IsActive ? "shown" : "hidden")}", ct);
        return Ok(result);
    }

    [HttpPost("delete")]
    public async Task<IActionResult> Delete([FromBody] FontChange change, CancellationToken ct)
    {
        var result = await _mediator.Send(new DeleteFontCommand { Name = change.Name ?? "" }, ct);
        if (result.Succeeded) await audit.RecordAsync("font.delete", Target, null, change.Name, ct);
        return Ok(result);
    }

    /// <summary>A theme's font or picture. Cards are public, so what they are drawn with is too; names can't be guessed.</summary>
    [HttpGet("/design-files/{file}")]
    [AllowAnonymous]
    [EnableRateLimiting("public-files")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult Open(string file, [FromServices] IDesignFiles files)
    {
        if (files.Read(file) is not { } bytes) return NotFound();
        // Card pages run without an origin, and "Download card" reads these into the JPG.
        Response.Headers.AccessControlAllowOrigin = "*";
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(bytes, DesignFiles.ContentType(file));
    }
}
