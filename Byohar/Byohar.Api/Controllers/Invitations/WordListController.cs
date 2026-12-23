using System.Security.Claims;
using Byohar.Api.Filters;
using Byohar.Api.Services.Admin;
using Byohar.Application.Features.Invitations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Invitations;

/// <summary>English words and their Hindi, used before any automatic conversion (platform admins only; everyone else gets 404).</summary>
[Route("api/Admin/word-list")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class WordListController(AdminAuditService audit) : BaseApiController<WordListController>
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _mediator.Send(new GetWordListQuery(), ct));

    [HttpPost]
    public async Task<IActionResult> Save([FromBody] SaveWordsCommand command, CancellationToken ct)
    {
        command.Editor = User.FindFirstValue(ClaimTypes.Email) ?? "admin";
        var result = await _mediator.Send(command, ct);
        if (result.Succeeded) await RecordAsync(string.Join(", ", command.Items.Select(i => $"{i.English} = {i.Hindi}")), ct);
        return Ok(result);
    }

    [HttpPost("delete")]
    public async Task<IActionResult> Delete([FromBody] DeleteWordCommand command, CancellationToken ct)
    {
        var result = await _mediator.Send(command, ct);
        if (result.Succeeded) await RecordAsync($"removed {command.English}", ct);
        return Ok(result);
    }

    [HttpPost("test")]
    public async Task<IActionResult> Test([FromBody] TestWordQuery query, CancellationToken ct) => Ok(await _mediator.Send(query, ct));

    private Task RecordAsync(string detail, CancellationToken ct) =>
        audit.RecordAsync("word-list.update", "design", null, detail.Length > 500 ? detail[..500] : detail, ct);
}
