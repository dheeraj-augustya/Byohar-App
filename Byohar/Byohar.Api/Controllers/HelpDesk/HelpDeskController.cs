using System.Security.Claims;
using Byohar.Api.Filters;
using Byohar.Api.Services.Addresses;
using Byohar.Api.Services.Admin;
using Byohar.Api.Services.HelpDesk;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Byohar.Api.Controllers.HelpDesk;

/// <summary>How the signed-in owner reaches us.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class HelpDeskController(HelpDeskService desk) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Contact(CancellationToken ct) => Ok(Result<HelpContact>.Success(await desk.ContactAsync(ct)));
}

/// <summary>Address search for the delivery form. POST, so an address never ends up in a web server's log.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class AddressController(AddressSearch search) : ControllerBase
{
    [HttpGet("ready")]
    public async Task<IActionResult> Ready(CancellationToken ct) => Ok(Result<bool>.Success(await search.ReadyAsync(ct)));

    [HttpPost("search")]
    [EnableRateLimiting("address")]
    public async Task<IActionResult> Search([FromBody] AddressSearchRequest body, CancellationToken ct) => Ok(await search.SearchAsync(body, ct));

    [HttpPost("pick")]
    [EnableRateLimiting("address")]
    public async Task<IActionResult> Pick([FromBody] AddressPickRequest body, CancellationToken ct) => Ok(await search.PickAsync(body, ct));

    [HttpPost("pin")]
    [EnableRateLimiting("address")]
    public async Task<IActionResult> Pin([FromBody] PinRequest body, CancellationToken ct) => Ok(await search.PinAsync(body, ct));
}

/// <summary>The admin's "Help Desk" page. Platform admins only; every change is in the audit log, never with a key in it.</summary>
[Route("api/Admin/help-desk")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class HelpDeskAdminController(HelpDeskService desk, AdminAuditService audit) : ControllerBase
{
    private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? "admin";

    private async Task<IActionResult> Done(Result<HelpDeskDto> result, string action, string detail, CancellationToken ct)
    {
        if (result.Succeeded) await audit.RecordAsync(action, "help-desk", null, detail, ct);
        return Ok(result);
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) => Ok(Result<HelpDeskDto>.Success(await desk.GetAsync(ct)));

    [HttpPost("contact")]
    public async Task<IActionResult> Contact([FromBody] HelpContactInput body, CancellationToken ct)
    {
        var saved = await desk.SaveContactAsync(body, AdminEmail, ct);
        return await Done(saved, "help-desk.contact", $"WhatsApp {saved.Data?.WhatsAppNumber ?? "removed"}", ct);
    }

    [HttpPost("maps")]
    public async Task<IActionResult> Maps([FromBody] MapsKeyInput body, CancellationToken ct)
    {
        var saved = await desk.SaveMapsKeyAsync(body, AdminEmail, ct);
        return await Done(saved, "help-desk.maps", string.IsNullOrWhiteSpace(body.Key) ? "Maps key removed" : "Maps key changed", ct);
    }

    [HttpPost("maps/test")]
    public async Task<IActionResult> TestMaps([FromServices] AddressSearch search, CancellationToken ct) => Tested(await search.ProblemAsync(ct));

    [HttpPost("firebase")]
    public async Task<IActionResult> Firebase([FromBody] FirebaseInput body, CancellationToken ct)
    {
        var saved = await desk.SaveFirebaseAsync(body, AdminEmail, ct);
        return await Done(saved, "help-desk.firebase", $"Firebase project {saved.Data?.FirebaseProjectId}", ct);
    }

    [HttpPost("firebase/remove")]
    public async Task<IActionResult> RemoveFirebase(CancellationToken ct) =>
        await Done(await desk.RemoveFirebaseAsync(AdminEmail, ct), "help-desk.firebase", "Firebase removed", ct);

    [HttpPost("firebase/test")]
    public async Task<IActionResult> TestFirebase([FromServices] FirebaseCheck check, CancellationToken ct) => Tested(await check.ProblemAsync(ct));

    private IActionResult Tested(string problem) => Ok(problem == null ? Result<bool>.Success(true, "It works.") : Result<bool>.Fail(problem));
}
