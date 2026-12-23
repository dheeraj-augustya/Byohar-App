using System.Security.Claims;
using Byohar.Api.Services.PrintOrders;
using Byohar.Application.Interfaces.User;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.PrintOrders;

/// <summary>The signed-in owner buying printed cards. Another wedding's order or PDF is "not found".</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class PrintOrderController(PrintOrderService orders, ITenantContext tenant) : ControllerBase
{
    /// <summary>Whether printed cards are on sale for this wedding's design, and from what price.</summary>
    [HttpGet("offer")]
    public async Task<IActionResult> Offer(CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(Result<PrintOffer>.Success(await orders.OfferAsync(id, ct))) : Unauthorized();

    [HttpGet("start")]
    public async Task<IActionResult> Start(CancellationToken ct) =>
        tenant.TenantId is { } id && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var user)
            ? Ok(await orders.StartAsync(id, user, ct)) : Unauthorized();

    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] PrintPreviewRequest body, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await orders.PreviewAsync(id, body, ct)) : Unauthorized();

    [HttpPost("quote")]
    public async Task<IActionResult> Quote([FromBody] PrintQuoteRequest body, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await orders.QuoteAsync(id, body, ct)) : Unauthorized();

    /// <summary>Confirms: locks the order and returns its payment page.</summary>
    [HttpPost]
    public async Task<IActionResult> Place([FromBody] PlacePrintOrder body, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await orders.PlaceAsync(id, body, ct)) : Unauthorized();

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(Result<List<PrintOrderDto>>.Success(await orders.ListAsync(id, ct))) : Unauthorized();

    [HttpGet("{orderId:guid}")]
    public async Task<IActionResult> Get(Guid orderId, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await orders.GetAsync(id, orderId, ct)) : Unauthorized();

    /// <summary>The payment page again, after a failed or unfinished payment.</summary>
    [HttpPost("{orderId:guid}/pay")]
    public async Task<IActionResult> Pay(Guid orderId, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await orders.PayAsync(id, orderId, ct)) : Unauthorized();

    [HttpGet("{orderId:guid}/items/{itemId:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid orderId, Guid itemId, CancellationToken ct)
    {
        if (tenant.TenantId is not { } id) return Unauthorized();
        return await orders.PdfAsync(id, orderId, itemId, ct) is { } pdf ? File(pdf.Content, "application/pdf", pdf.FileName) : NotFound();
    }
}
