using Byohar.Application.Features.Gallery;
using Byohar.Domain.Entities.Gallery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Gallery;

/// <summary>The owner's wedding gallery.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class GalleryController : BaseApiController<GalleryController>
{
    public record AlbumFilter(GalleryAlbum? Album, Guid? AfterId = null, int PageSize = 500);
    public record PhotoId(Guid Id);

    [HttpPost("get-all")]
    public async Task<IActionResult> GetAll([FromBody] AlbumFilter filter) =>
        Ok(await _mediator.Send(new GetPhotosQuery { Album = filter.Album, AfterId = filter.AfterId, PageSize = filter.PageSize }));

    [HttpPost("upload")]
    [RequestSizeLimit(13 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? file, [FromForm] GalleryAlbum album, [FromForm] string? caption)
    {
        await using var stream = file?.OpenReadStream();
        return Ok(await _mediator.Send(new UploadPhotoCommand
        {
            Album = album,
            Caption = caption,
            Content = stream,
            Length = file?.Length ?? 0,
        }));
    }

    [HttpPost("delete")]
    public async Task<IActionResult> Delete([FromBody] PhotoId body) =>
        Ok(await _mediator.Send(new DeletePhotoCommand { Id = body.Id }));

    /// <summary>Tells Shagun support about a photo that shouldn't be there.</summary>
    [HttpPost("{id:guid}/report")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
    public async Task<IActionResult> Report(Guid id, [FromBody] Byohar.Api.Services.Gallery.PhotoReportRequest body,
        [FromServices] Byohar.Api.Services.Gallery.PhotoReportService reports, CancellationToken ct) =>
        Ok(await reports.ReportAsync(id, null, body, ct));

    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> File(Guid id, [FromQuery] bool thumb = false)
    {
        var stream = await _mediator.Send(new GetPhotoFileQuery { Id = id, Thumb = thumb });
        if (stream == null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(stream, "image/jpeg");
    }
}
