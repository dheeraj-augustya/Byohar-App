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

    // ───────────── Books, step by step ─────────────

    [HttpGet("delivery")]
    public async Task<IActionResult> Delivery([FromServices] BookTrackingService tracking, CancellationToken ct) =>
        Ok(Result<DeliveryPlanDto>.Success(await tracking.PlanAsync(ct)));

    [HttpPost("delivery")]
    public async Task<IActionResult> SaveDelivery([FromBody] DeliveryPlanInput body, [FromServices] BookTrackingService tracking, CancellationToken ct)
    {
        var saved = await tracking.SavePlanAsync(body, AdminEmail, ct);
        if (saved.Succeeded) await audit.RecordAsync("delivery.update", "print", null, "Days after payment: " + string.Join(", ", saved.Data.Days), ct);
        return Ok(saved);
    }

    [HttpPost("print-orders/next")]
    public async Task<IActionResult> Next([FromBody] NextStepRequest body, [FromServices] BookTrackingService tracking, CancellationToken ct)
    {
        var moved = await tracking.NextAsync(body, AdminEmail, ct);
        if (moved.Succeeded) await audit.RecordAsync("print-order.step", "print", body.Ids.Count == 1 ? body.Ids[0] : null, $"{body.Step}: {string.Join(", ", moved.Data)}", ct);
        return Ok(moved);
    }

    [HttpPost("print-orders/{id:guid}/correct")]
    public async Task<IActionResult> Correct(Guid id, [FromBody] CorrectStepRequest body, [FromServices] BookTrackingService tracking, CancellationToken ct) =>
        await Changed(id, await tracking.CorrectAsync(id, body, AdminEmail, ct), "correct", $"back to {body.Step} · {body.Reason}", ct);

    [HttpPost("print-orders/{id:guid}/shipment")]
    public async Task<IActionResult> Shipment(Guid id, [FromBody] Shipment body, [FromServices] BookTrackingService tracking, CancellationToken ct) =>
        await Changed(id, await tracking.ShipmentAsync(id, body, AdminEmail, ct), "shipment", $"{body.Courier} {body.TrackingNumber}", ct);

    [HttpPost("print-orders/{id:guid}/place")]
    public async Task<IActionResult> Place(Guid id, [FromBody] PlaceRequest body, [FromServices] BookTrackingService tracking, CancellationToken ct) =>
        await Changed(id, await tracking.PlaceAsync(id, body, AdminEmail, ct), "place", body.Text, ct);

    [HttpPost("print-orders/{id:guid}/date")]
    public async Task<IActionResult> NewDate(Guid id, [FromBody] NewDateRequest body, [FromServices] BookTrackingService tracking, CancellationToken ct) =>
        await Changed(id, await tracking.NewDateAsync(id, body, AdminEmail, ct), "date", $"{body.Date:yyyy-MM-dd} · {body.Reason} · {body.Note}", ct);

    [HttpPost("print-orders/{id:guid}/state")]
    public async Task<IActionResult> State(Guid id, [FromBody] StateRequest body, [FromServices] BookTrackingService tracking, CancellationToken ct) =>
        await Changed(id, await tracking.StateAsync(id, body, AdminEmail, ct), "state", $"{body.State} · {body.Note}", ct);

    [HttpPost("print-orders/{id:guid}/problems/{problemId:guid}/solved")]
    public async Task<IActionResult> Solved(Guid id, Guid problemId, [FromServices] OrderProblemService problems, CancellationToken ct) =>
        await Changed(id, await problems.SolveAsync(id, problemId, AdminEmail, ct), "problem-solved", "", ct);

    [HttpGet("print-orders/{id:guid}/problems/{problemId:guid}/photos/{number:int}")]
    public async Task<IActionResult> ProblemPhoto(Guid id, Guid problemId, int number, [FromServices] OrderProblemService problems, CancellationToken ct) =>
        await problems.PhotoAsync(id, problemId, number, ct) is { } photo ? File(photo, "image/jpeg") : NotFound();

    /// <summary>The order as it is now, so the page shows what was really saved.</summary>
    private async Task<IActionResult> Changed(Guid id, Result<string> saved, string action, string detail, CancellationToken ct)
    {
        if (!saved.Succeeded) return Ok(Result<AdminPrintOrder>.Fail(saved.Messages));
        await audit.RecordAsync("print-order." + action, "print", id, detail.Length > 0 ? $"{saved.Data}: {detail}" : saved.Data, ct);
        return Ok(Result<AdminPrintOrder>.Success(await print.OrderAsync(id, ct), saved.Messages.FirstOrDefault()));
    }

    [HttpGet("print-orders/{id:guid}/items/{itemId:guid}/{kind}")]
    public async Task<IActionResult> Pdf(Guid id, Guid itemId, PrintFileKind kind, CancellationToken ct) =>
        await print.FileAsync(id, itemId, kind, ct) is { } pdf ? File(pdf.Content, "application/pdf", pdf.FileName) : NotFound();
}
