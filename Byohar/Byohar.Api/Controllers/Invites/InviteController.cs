using Byohar.Application.Features.Invites;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Invites;

/// <summary>The owner's wedding QR invite.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class InviteController : BaseApiController<InviteController>
{
    [HttpGet]
    public async Task<IActionResult> Get() =>
        Ok(await _mediator.Send(new GetInviteQuery()));

    /// <summary>Makes a new QR code; the old printed QR stops working.</summary>
    [HttpPost("reset")]
    public async Task<IActionResult> Reset() =>
        Ok(await _mediator.Send(new GetInviteQuery { Regenerate = true }));
}
