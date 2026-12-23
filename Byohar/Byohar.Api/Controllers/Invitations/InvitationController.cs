using Byohar.Application.Features.Invitations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Invitations;

/// <summary>The owner's invitations: choose a design and send it to guests on WhatsApp.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class InvitationController : BaseApiController<InvitationController>
{
    public record GuestRef(Guid GuestId);

    /// <summary>Designs to choose from, the chosen one, and how many guests are invited.</summary>
    [HttpGet]
    public async Task<IActionResult> Overview() =>
        Ok(await _mediator.Send(new GetInvitationOverviewQuery()));

    [HttpPost("settings")]
    public async Task<IActionResult> Settings([FromBody] UpdateInvitationSettingsCommand command) =>
        Ok(await _mediator.Send(command));

    /// <summary>The family name and contact printed on every card.</summary>
    [HttpPost("details")]
    public async Task<IActionResult> Details([FromBody] UpdateCardDetailsCommand command) =>
        Ok(await _mediator.Send(command));

    /// <summary>The symbol, line and seal words at the top of every card.</summary>
    [HttpPost("top")]
    public async Task<IActionResult> Top([FromBody] UpdateCardTopCommand command) =>
        Ok(await _mediator.Send(command));

    /// <summary>The wedding's card language, and the Hindi a card uses for a common ceremony name.</summary>
    [HttpGet("hindi-title")]
    public async Task<IActionResult> HindiTitle([FromQuery] string? title) =>
        Ok(await _mediator.Send(new GetHindiTitleQuery { Title = title }));

    /// <summary>
    /// Sends one guest's invitation: automatically when WhatsApp is set up on the server,
    /// otherwise returns the text and a wa.me link for the owner to send.
    /// </summary>
    [HttpPost("send")]
    public async Task<IActionResult> Send([FromBody] GuestRef body) =>
        Ok(await _mediator.Send(new SendInvitationCommand { GuestId = body.GuestId }));

    /// <summary>Sends every guest who hasn't had one yet (automatic WhatsApp only).</summary>
    [HttpPost("send-all")]
    public async Task<IActionResult> SendAll() =>
        Ok(await _mediator.Send(new SendAllInvitationsCommand()));
}
