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

    /// <summary>Cancels a paid book before it is printed. The admin then returns the money.</summary>
    [HttpPost("{orderId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid orderId, [FromServices] BookTrackingService tracking, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await tracking.CancelAsync(id, orderId, ct)) : Unauthorized();

    public class ProblemForm
    {
        public Guid RequestId { get; set; }
        public string? Text { get; set; }
        public List<IFormFile>? Photos { get; set; }
    }

    [HttpPost("{orderId:guid}/problem")]
    [RequestSizeLimit(38 * 1024 * 1024)]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
    public async Task<IActionResult> Problem(Guid orderId, [FromForm] ProblemForm form, [FromServices] OrderProblemService problems, CancellationToken ct) =>
        tenant.TenantId is { } id ? Ok(await problems.ReportAsync(id, orderId, form.RequestId, form.Text, form.Photos ?? [], ct)) : Unauthorized();

    /// <summary>The front cover of the ordered book.</summary>
    [HttpGet("{orderId:guid}/photo")]
    public async Task<IActionResult> Photo(Guid orderId, CancellationToken ct)
    {
        if (tenant.TenantId is not { } id) return Unauthorized();
        if (await orders.PhotoAsync(id, orderId, ct) is not { } photo) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(photo, "image/jpeg");
    }

    [HttpGet("{orderId:guid}/receipt")]
    public async Task<IActionResult> Receipt(Guid orderId, [FromQuery] bool hindi, CancellationToken ct)
    {
        if (tenant.TenantId is not { } id) return Unauthorized();
        return await orders.ReceiptAsync(id, orderId, hindi, ct) switch
        {
            null => NotFound(),
            { Succeeded: true } made => File(made.Data.Content, "application/pdf", made.Data.FileName),
            var failed => StatusCode(StatusCodes.Status503ServiceUnavailable, failed),
        };
    }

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
