using System.Security.Claims;
using Byohar.Api.Filters;
using Byohar.Api.Services.Admin;
using Byohar.Api.Services.PrintOrders;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Byohar.Api.Controllers.PrintOrders;

/// <summary>Prices and orders of printed cards. Platform admins only; every change is in the audit log.</summary>
[Route("api/Admin")]
[ApiController]
[Authorize]
[PlatformAdmin]
public class PrintAdminController(PrintAdminService print, AdminAuditService audit) : ControllerBase
{
    private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? "admin";

    [HttpGet("print-prices")]
    public async Task<IActionResult> Prices(CancellationToken ct) =>
        Ok(Result<PrintSettingsDto>.Success(await print.SettingsAsync(ct)));

    [HttpPost("print-prices")]
    public async Task<IActionResult> SavePrices([FromBody] PrintSettingsInput body, CancellationToken ct)
    {
        var result = await print.SaveSettingsAsync(body, AdminEmail, ct);
        if (result.Succeeded)
            await audit.RecordAsync("print-prices.update", "print", null,
                $"{(body.SellingOn ? "Selling on" : "Selling off")} · {body.Prices.Count(p => p.IsActive)} active prices · minimum {body.MinQuantity}", ct);
        return Ok(result);
    }

    [HttpGet("book-prices")]
    public async Task<IActionResult> BookPrices([FromServices] BookAdminService books, CancellationToken ct) =>
        Ok(Result<BookPricesDto>.Success(await books.GetAsync(ct)));

    [HttpPost("book-prices")]
    public async Task<IActionResult> SaveBookPrices([FromBody] BookPricesInput body, [FromServices] BookAdminService books, CancellationToken ct)
    {
        var saved = await books.SaveAsync(body, AdminEmail, ct);
        if (!saved.Succeeded) return Ok(Result<BookPricesDto>.Fail(saved.Messages));
        foreach (var change in saved.Data) await audit.RecordAsync(BookAdminService.AuditAction, "print", null, change, ct);
        return Ok(Result<BookPricesDto>.Success(await books.GetAsync(ct), "Book prices saved."));
    }

    [HttpPost("print-orders/list")]
    public async Task<IActionResult> Orders([FromBody] PrintOrderListRequest body, CancellationToken ct) =>
        Ok(Result<AdminPrintOrderList>.Success(await print.ListAsync(body, ct)));

    [HttpPost("print-orders/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] PrintOrderUpdate body, CancellationToken ct)
    {
        var result = await print.UpdateAsync(id, body, AdminEmail, ct);
        if (result.Succeeded)
            await audit.RecordAsync("print-order.update", "print", id,
                $"{result.Data.Order.Number}: {result.Data.Order.Status}" + (result.Data.Order.TrackingNumber is { } t ? $" · tracking {t}" : ""), ct);
        return Ok(result);
    }

    [HttpGet("print-orders/{id:guid}/items/{itemId:guid}/{kind}")]
    public async Task<IActionResult> Pdf(Guid id, Guid itemId, PrintFileKind kind, CancellationToken ct) =>
        await print.FileAsync(id, itemId, kind, ct) is { } pdf ? File(pdf.Content, "application/pdf", pdf.FileName) : NotFound();
}
