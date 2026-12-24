using System.Security.Claims;
using Byohar.Api.Filters;
using Byohar.Api.Services.Admin;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Interfaces.Invitations;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Invitations;

/// <summary>
/// Invitation card designs, managed in the admin panel (platform admins only; everyone else
/// gets 404). Every change is written to the admin audit log.
/// </summary>
[Route("api/Admin/invitation-templates")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class InvitationTemplateController : BaseApiController<InvitationTemplateController>
{
    private const string Target = "design";
    private const int MaxShareImage = 10 * 1024 * 1024;
    private const int MaxPicture = 40 * 1024 * 1024;

    /// <summary>As many as a book has pages.</summary>
    private const int MaxArtworkPages = 5;
    private readonly AdminAuditService _audit;

    public InvitationTemplateController(AdminAuditService audit) => _audit = audit;

    private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? "admin";

    [HttpGet]
    public async Task<IActionResult> List() =>
        Ok(await _mediator.Send(new GetInvitationTemplatesQuery()));

    /// <summary>Sample data with every placeholder a design can use.</summary>
    [HttpGet("placeholders")]
    public async Task<IActionResult> Placeholders([FromQuery] Byohar.Domain.Entities.Invitations.DesignKind kind,
        [FromQuery] Byohar.Domain.Entities.Invitations.CardLanguage language) =>
        Ok(await _mediator.Send(new GetInvitationPlaceholdersQuery { Kind = kind, Language = language }));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id) =>
        Ok(await _mediator.Send(new GetInvitationTemplateQuery { Id = id }));

    /// <summary>What a new "Premium arch card" starts with. The admin panel adds the name, theme and symbol, then creates it.</summary>
    [HttpGet("premium-arch")]
    public async Task<IActionResult> PremiumArch([FromServices] Byohar.Persistance.Contexts.ApplicationDbContext db, CancellationToken ct) =>
        Ok(Result<InvitationTemplateDto>.Success(InvitationTemplateMapping.ToDto(
            await Byohar.Api.Services.Invitations.StarterDesignSeeder.PremiumArchAsync(db, ct), 0)));

    /// <summary>Draws an unsaved draft with sample data (the editor's live preview).</summary>
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] PreviewInvitationDesignQuery query) =>
        Ok(await _mediator.Send(query));

    /// <summary>
    /// The draft's printed card as a PDF with sample data. Problems come back as the usual JSON result,
    /// so the editor can show the message.
    /// </summary>
    [HttpPost("print-pdf")]
    public async Task<IActionResult> PrintPdf([FromBody] GetSamplePrintPdfQuery query, CancellationToken ct)
    {
        var result = await _mediator.Send(query, ct);
        return result.Succeeded ? File(result.Data, "application/pdf", "card-print.pdf") : Ok(result);
    }

    /// <summary>Tries the draft with short and very long names and with few and many entries, and lists text that doesn't fit.</summary>
    [HttpPost("fit-test")]
    public async Task<IActionResult> FitTest([FromBody] TestDesignFitQuery query, CancellationToken ct) =>
        Ok(await _mediator.Send<Result<FitReport>>(query, ct));

    /// <summary>Uploads a picture for a theme. The file is read and written again, so only the picture itself is kept.</summary>
    [HttpPost("picture")]
    [RequestSizeLimit(MaxPicture + 64 * 1024)]
    public async Task<IActionResult> UploadPicture(IFormFile? file, [FromServices] IDesignFiles files, CancellationToken ct)
    {
        if (file is not { Length: > 0 }) return Ok(Result<DesignPicture>.Fail("Choose a picture first."));
        if (file.Length > MaxPicture) return Ok(Result<DesignPicture>.Fail("The picture is too large (40 MB max)."));
        await using var stream = file.OpenReadStream();
        return Ok(await files.SavePictureAsync(stream, ct) is { } saved
            ? Result<DesignPicture>.Success(saved)
            : Result<DesignPicture>.Fail("This file isn't a picture we can read. Use a JPG or PNG."));
    }

    /// <summary>The pages, boxes and first layout of a design made from artwork.</summary>
    [HttpGet("artwork")]
    public async Task<IActionResult> Artwork([FromQuery] Byohar.Domain.Entities.Invitations.DesignKind kind, CancellationToken ct) =>
        Ok(await _mediator.Send(new Byohar.Application.Features.Invitations.Artwork.GetArtworkOptionsQuery { Kind = kind }, ct));

    /// <summary>A designer's picture, or a PDF whose pages become pictures. Returns one entry for each page, in order.</summary>
    [HttpPost("artwork-pages")]
    [RequestSizeLimit(MaxPicture + 64 * 1024)]
    public async Task<IActionResult> UploadArtwork(IFormFile? file, [FromServices] IDesignFiles files, CancellationToken ct)
    {
        if (file is not { Length: > 0 }) return Ok(Result<List<DesignPicture>>.Fail("Choose a picture first."));
        if (file.Length > MaxPicture) return Ok(Result<List<DesignPicture>>.Fail("The picture is too large (40 MB max)."));
        var start = new byte[5];
        await using (var peek = file.OpenReadStream()) await peek.ReadAtLeastAsync(start, 5, throwOnEndOfStream: false, ct);
        await using var stream = file.OpenReadStream();
        if (start.AsSpan().SequenceEqual("%PDF-"u8))
            return Ok(await files.SavePdfAsync(stream, MaxArtworkPages, ct) is { } pages
                ? Result<List<DesignPicture>>.Success(pages)
                : Result<List<DesignPicture>>.Fail("We can't read this PDF. Remove its password, or save the page as a PNG."));
        return Ok(await files.SavePictureAsync(stream, ct) is { } saved
            ? Result<List<DesignPicture>>.Success([saved])
            : Result<List<DesignPicture>>.Fail("This file isn't a picture we can read. Use a PNG, JPG or PDF."));
    }

    /// <summary>
    /// Uploads a share image and returns its address ("/share-images/…") for the design's CoverImageUrl.
    /// It is used once the design is saved with it.
    /// </summary>
    [HttpPost("share-image")]
    [RequestSizeLimit(MaxShareImage + 64 * 1024)]
    public async Task<IActionResult> UploadShareImage(IFormFile? file, [FromServices] IShareImageStorage images, CancellationToken ct)
    {
        if (file is not { Length: > 0 }) return Ok(Result<string>.Fail("Choose a picture first."));
        if (file.Length > MaxShareImage) return Ok(Result<string>.Fail("The picture is too large (10 MB max)."));
        await using var stream = file.OpenReadStream();
        var name = await images.SaveAsync(stream, ct);
        // Not Result<string>.Success(url): with T = string that call sets the message, not the data.
        return Ok(name == null
            ? Result<string>.Fail("This file isn't a picture we can read. Use a JPG or PNG.")
            : new Result<string> { Succeeded = true, Data = "/share-images/" + name });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveInvitationTemplateCommand command, CancellationToken ct)
    {
        command.Id = null;
        command.Editor = AdminEmail;
        var result = await _mediator.Send(command, ct);
        if (result.Succeeded) await _audit.RecordAsync("design.create", Target, result.Data.Id, result.Data.Name, ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveInvitationTemplateCommand command, CancellationToken ct)
    {
        command.Id = id;
        command.Editor = AdminEmail;
        var result = await _mediator.Send(command, ct);
        if (result.Succeeded)
            await _audit.RecordAsync(command.Publish ? "design.publish" : "design.update", Target, id, command.Publish ? $"version {result.Data.Version}" : "draft", ct);
        return Ok(result);
    }

    /// <summary>Shows or hides the design for owners. Works at once.</summary>
    [HttpPost("{id:guid}/show")]
    public async Task<IActionResult> Show(Guid id, [FromBody] ShowDesignCommand command, CancellationToken ct)
    {
        command.Id = id;
        var result = await _mediator.Send(command, ct);
        if (result.Succeeded) await _audit.RecordAsync("design.show", Target, id, command.IsActive ? "shown to owners" : "hidden from owners", ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/discard")]
    public async Task<IActionResult> DiscardDraft(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new DiscardDesignDraftCommand { Id = id }, ct);
        if (result.Succeeded) await _audit.RecordAsync("design.update", Target, id, "draft removed", ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}/versions")]
    public async Task<IActionResult> Versions(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetDesignVersionsQuery { Id = id }, ct));

    /// <summary>Puts an old version in the editor as the draft.</summary>
    [HttpPost("{id:guid}/versions/{number:int}/restore")]
    public async Task<IActionResult> Restore(Guid id, int number, CancellationToken ct)
    {
        var result = await _mediator.Send(new RestoreDesignVersionCommand { Id = id, Number = number, Editor = AdminEmail }, ct);
        if (result.Succeeded) await _audit.RecordAsync("design.restore", Target, id, $"version {number}", ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/duplicate")]
    public async Task<IActionResult> Duplicate(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new DuplicateInvitationTemplateCommand { Id = id, Editor = AdminEmail }, ct);
        if (result.Succeeded) await _audit.RecordAsync("design.create", Target, result.Data.Id, "copied", ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/default")]
    public async Task<IActionResult> MakeDefault(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new SetDefaultInvitationTemplateCommand { Id = id }, ct);
        if (result.Succeeded) await _audit.RecordAsync("design.default", Target, id, null, ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new DeleteInvitationTemplateCommand { Id = id }, ct);
        // The design is gone, so its name goes in the detail.
        if (result.Succeeded) await _audit.RecordAsync("design.delete", Target, id, result.Data, ct);
        return Ok(result);
    }
}
