using Byohar.Application.Features.Gallery;
using Byohar.Application.Features.Invites;
using Byohar.Application.Features.Notifications;
using Byohar.Domain.Entities.Gallery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Byohar.Api.Controllers.Invites;

/// <summary>
/// No-login endpoints for guests who scanned the wedding QR. Access comes only from the
/// unguessable invite code (whole wedding) or card code (one guest).
/// </summary>
[Route("api/public")]
[ApiController]
[AllowAnonymous]
[EnableRateLimiting("public")]
public class PublicController : BaseApiController<PublicController>
{
    [HttpGet("wedding/{code}")]
    public async Task<IActionResult> Wedding(string code) =>
        Ok(await _mediator.Send(new GetPublicWeddingQuery { Code = code }));

    [HttpGet("wedding/{code}/inviters")]
    public async Task<IActionResult> Inviters(string code, [FromQuery] string? q) =>
        Ok(await _mediator.Send(new SearchInvitersQuery { Code = code, Q = q }));

    [HttpPost("wedding/{code}/join")]
    public async Task<IActionResult> Join(string code, [FromBody] JoinWeddingCommand command)
    {
        command.Code = code;
        return Ok(await _mediator.Send(command));
    }

    [HttpGet("card/{cardCode}")]
    public async Task<IActionResult> Card(string cardCode) =>
        Ok(await _mediator.Send(new GetGuestCardQuery { CardCode = cardCode }));

    [HttpPost("card/{cardCode}/check-in")]
    public async Task<IActionResult> CheckIn(string cardCode) =>
        Ok(await _mediator.Send(new CardCheckInCommand { CardCode = cardCode }));

    // ── Gallery for verified guests ──

    [HttpGet("card/{cardCode}/photos")]
    public async Task<IActionResult> Photos(string cardCode, [FromQuery] GalleryAlbum? album, [FromQuery] Guid? afterId = null, [FromQuery] int pageSize = 500) =>
        Ok(await _mediator.Send(new GetPhotosQuery { CardCode = cardCode, Album = album, AfterId = afterId, PageSize = pageSize }));

    [HttpPost("card/{cardCode}/photos")]
    [RequestSizeLimit(13 * 1024 * 1024)]
    public async Task<IActionResult> Upload(
        string cardCode, IFormFile? file, [FromForm] GalleryAlbum album, [FromForm] string? caption)
    {
        await using var stream = file?.OpenReadStream();
        return Ok(await _mediator.Send(new UploadPhotoCommand
        {
            CardCode = cardCode,
            Album = album,
            Caption = caption,
            Content = stream,
            Length = file?.Length ?? 0,
        }));
    }

    [HttpPost("card/{cardCode}/photos/{id:guid}/delete")]
    public async Task<IActionResult> DeletePhoto(string cardCode, Guid id) =>
        Ok(await _mediator.Send(new DeletePhotoCommand { CardCode = cardCode, Id = id }));

    /// <summary>Tells Shagun support and the wedding owner about a photo that shouldn't be there.</summary>
    [HttpPost("card/{cardCode}/photos/{id:guid}/report")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ReportPhoto(string cardCode, Guid id,
        [FromBody] Byohar.Api.Services.Gallery.PhotoReportRequest body,
        [FromServices] Byohar.Api.Services.Gallery.PhotoReportService reports, CancellationToken ct) =>
        Ok(await reports.ReportAsync(id, cardCode, body, ct));

    /// <summary>Image bytes; the card code in the path is the guest's access.</summary>
    [HttpGet("card/{cardCode}/photos/{id:guid}/file")]
    [EnableRateLimiting("public-files")]
    public async Task<IActionResult> PhotoFile(string cardCode, Guid id, [FromQuery] bool thumb = false)
    {
        var stream = await _mediator.Send(new GetPhotoFileQuery { CardCode = cardCode, Id = id, Thumb = thumb });
        if (stream == null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(stream, "image/jpeg");
    }

    public record ReadMessages(Guid[] Ids);

    // ── Messages for the guest (reminders, thank-yous) ──

    [HttpGet("card/{cardCode}/messages")]
    public async Task<IActionResult> Messages(string cardCode) =>
        Ok(await _mediator.Send(new GetGuestMessagesQuery { CardCode = cardCode }));

    [HttpPost("card/{cardCode}/messages/read")]
    public async Task<IActionResult> MessagesRead(string cardCode, [FromBody] ReadMessages body) =>
        Ok(await _mediator.Send(new MarkGuestMessagesReadCommand { CardCode = cardCode, Ids = body.Ids }));

    [HttpGet("card/{cardCode}/guests")]
    public async Task<IActionResult> Guests(string cardCode, [FromQuery] string? q) =>
        Ok(await _mediator.Send(new SearchGuestDirectoryQuery { CardCode = cardCode, Q = q }));
}
