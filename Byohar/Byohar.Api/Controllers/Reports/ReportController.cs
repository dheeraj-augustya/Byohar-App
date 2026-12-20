using Byohar.Application.Features.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.Reports;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class ReportController : BaseApiController<ReportController>
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary() =>
        Ok(await _mediator.Send(new GetReportSummaryQuery()));
}
