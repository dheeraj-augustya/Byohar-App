using System.Security.Claims;
using Byohar.Api.Services.PrintOrders;
using Byohar.Application.Interfaces.User;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.PrintOrders;

/// <summary>The signed-in owner buying their printed Shagun book. After ordering, <see cref="PrintOrderController"/> takes over.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class BookOrderController(BookOrderService books, ITenantContext tenant) : ControllerBase
{
    [HttpGet("offer")]
    public async Task<IActionResult> Offer(CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(Result<BookOffer>.Success(await books.OfferAsync(id, ct))) : Unauthorized();

    [HttpGet("start")]
    public async Task<IActionResult> Start(CancellationToken ct) =>
        tenant.TenantId is { } id && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)
            ? Ok(await books.StartAsync(id, user, ct)) : Unauthorized();

    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] BookPreviewRequest body, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await books.PreviewAsync(id, body, ct)) : Unauthorized();

    /// <summary>A page of the previewed book as a picture. Needs the owner's login, like everything else about the book.</summary>
    [HttpGet("pages/{version}/{number:int}")]
    public IActionResult Page(string version, int number)
    {
        if (tenant.TenantId is not { } id) return Unauthorized();
        Response.Headers.CacheControl = "no-store";
        return books.Page(id, version, number) is { } picture ? File(picture, "image/jpeg") : NotFound();
    }

    [HttpPost("quote")]
    public async Task<IActionResult> Quote([FromBody] BookQuoteRequest body, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await books.QuoteAsync(id, body, ct)) : Unauthorized();

    /// <summary>Confirms: locks the book and returns its payment page.</summary>
    [HttpPost]
    public async Task<IActionResult> Place([FromBody] PlaceBookOrder body, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await books.PlaceAsync(id, body, ct)) : Unauthorized();
}
