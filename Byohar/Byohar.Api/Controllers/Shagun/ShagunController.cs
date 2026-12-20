using Byohar.Application.Features.Shagun;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Shagun;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class ShagunController : BaseApiController<ShagunController>
{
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
