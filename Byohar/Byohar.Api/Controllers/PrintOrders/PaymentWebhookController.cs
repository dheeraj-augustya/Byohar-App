using Byohar.Api.Services.PrintOrders;
using Byohar.Application.Interfaces.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.PrintOrders;

/// <summary>
/// Where Razorpay reports payments. There is no login: the signature, made with a secret only Razorpay
/// and this server know, is what proves the message. An error answer makes Razorpay send it again.
/// </summary>
[Route("api/payments/razorpay/webhook")]
[ApiController]
[AllowAnonymous]
public class PaymentWebhookController(IPaymentPages pages, PrintPaymentService payments) : ControllerBase
{
    private const int MaxBody = 256 * 1024;

    [HttpPost]
    [RequestSizeLimit(MaxBody)]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        // The signature covers the exact bytes, so they are read before anything parses them.
        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body, ct);
        var bytes = body.ToArray();
        if (!pages.IsGenuine(bytes, Request.Headers["X-Razorpay-Signature"])) return BadRequest();
        if (pages.Read(bytes) is { } payment) await payments.ConfirmAsync(payment, ct);
        return Ok();
    }
}
