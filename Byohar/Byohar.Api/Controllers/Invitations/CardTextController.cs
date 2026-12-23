using System.Security.Claims;
using Byohar.Api.Filters;
using Byohar.Api.Services.Admin;
using Byohar.Application.Features.Invitations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Invitations;

/// <summary>The designs' fixed lines in English and Hindi (platform admins only; everyone else gets 404).</summary>
[Route("api/Admin/card-texts")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class CardTextController(AdminAuditService audit) : BaseApiController<CardTextController>
{
    private const string Target = "design";

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _mediator.Send(new GetCardTextsQuery(), ct));

    [HttpPost]
    public async Task<IActionResult> Save([FromBody] SaveCardTextsCommand command, CancellationToken ct)
    {
        command.Editor = User.FindFirstValue(ClaimTypes.Email) ?? "admin";
        var result = await _mediator.Send(command, ct);
        if (result.Succeeded) await RecordAsync(string.Join(", ", command.Items.Select(i => i.Key)), ct);
        return Ok(result);
    }

    [HttpPost("{key}/delete")]
    public async Task<IActionResult> Delete(string key, CancellationToken ct)
    {
        var result = await _mediator.Send(new DeleteCardTextCommand { Key = key }, ct);
        if (result.Succeeded) await RecordAsync($"deleted {key}", ct);
        return Ok(result);
    }

    // Texts belong to every design, so there is no single target.
    private Task RecordAsync(string detail, CancellationToken ct) =>
        audit.RecordAsync("card-texts.update", Target, null, detail.Length > 500 ? detail[..500] : detail, ct);
}
