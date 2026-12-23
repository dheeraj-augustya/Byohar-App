using Byohar.Application.Features.Shagun;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Shagun;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class ShagunController : BaseApiController<ShagunController>
{
    /// <summary>Gift list, family members and ceremonies: the one-tap choices of the "Add shagun" screen.</summary>
    [HttpGet("setup")]
    public async Task<IActionResult> Setup() => Ok(await _mediator.Send(new GetShagunSetupQuery()));

    [HttpPost("gifts/save")]
    public async Task<IActionResult> SaveGift([FromBody] SaveGiftCommand request) => Ok(await _mediator.Send(request));

    [HttpPost("gifts/delete")]
    public async Task<IActionResult> DeleteGift([FromBody] DeleteGiftCommand request) => Ok(await _mediator.Send(request));

    [HttpPost("members/update")]
    public async Task<IActionResult> UpdateMember([FromBody] UpdateFamilyMemberCommand request) => Ok(await _mediator.Send(request));

    [HttpPost("get-all")]
    public async Task<IActionResult> GetAll([FromBody] GetAllShagunQuery request) =>
        Ok(await _mediator.Send(request));

    [HttpPost("create")]
    public async Task<IActionResult> Create([FromBody] CreateShagunCommand request) =>
        Ok(await _mediator.Send(request));

    [HttpPost("update")]
    public async Task<IActionResult> Update([FromBody] UpdateShagunCommand request) =>
        Ok(await _mediator.Send(request));

    [HttpPost("delete")]
    public async Task<IActionResult> Delete([FromBody] DeleteShagunCommand request) =>
        Ok(await _mediator.Send(request));
}
