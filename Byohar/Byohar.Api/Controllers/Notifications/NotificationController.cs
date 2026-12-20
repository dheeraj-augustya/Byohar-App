using Byohar.Application.Features.Notifications;
using Byohar.Domain.Entities.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Notifications;

/// <summary>The owner's guest messages: settings, outbox, and "send reminders now".</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class NotificationController : BaseApiController<NotificationController>
{
    public record KindFilter(NotificationKind? Kind);
    public record MessageId(Guid Id);

    [HttpGet("settings")]
    public async Task<IActionResult> Settings() =>
        Ok(await _mediator.Send(new GetNotificationSettingsQuery()));

    [HttpPost("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] UpdateNotificationSettingsCommand command) =>
        Ok(await _mediator.Send(command));

    [HttpPost("get-all")]
    public async Task<IActionResult> GetAll([FromBody] KindFilter filter) =>
        Ok(await _mediator.Send(new GetNotificationsQuery { Kind = filter.Kind }));

    [HttpPost("send-reminders")]
    public async Task<IActionResult> SendReminders() =>
        Ok(await _mediator.Send(new SendMorningRemindersCommand { Force = true }));

    [HttpPost("mark-shared")]
    public async Task<IActionResult> MarkShared([FromBody] MessageId body) =>
        Ok(await _mediator.Send(new MarkNotificationSharedCommand { Id = body.Id }));
}
