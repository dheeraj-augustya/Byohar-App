using Byohar.Application.Extensions;
using Byohar.Application.Features.PrintOrders;
using Byohar.Application.Interfaces.Payments;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.PrintOrders;

/// <summary>The admin's "Print prices" and "Print orders" pages. Platform admins only (checked by the controllers).</summary>
public class PrintAdminService(ApplicationDbContext db, IPaymentPages pages)
{
    private const int MaxTracking = 100;

    // ───────────── Prices ─────────────

    public async Task<PrintSettingsDto> SettingsAsync(CancellationToken ct)
    {
        var s = await db.PrintSettings.AsNoTracking().FirstAsync(ct);
        var prices = await db.PrintPrices.AsNoTracking().OrderBy(p => p.Finish).ThenBy(p => p.QuantityFrom)
            .Select(p => new PrintPriceRow(p.Finish, p.QuantityFrom, p.PricePerCardInr, p.IsActive)).ToListAsync(ct);
        return new PrintSettingsDto(s.SellingOn, s.MinQuantity, s.QuantityStep, s.DeliveryChargeInr, s.DeliveryDays,
            s.PricesIncludeGst, s.GstPercent, prices, pages.IsConfigured, s.UpdatedOn, s.UpdatedBy);
    }

    /// <summary>New orders use the new prices at once. Orders already made keep their own copy.</summary>
    public async Task<Result<PrintSettingsDto>> SaveSettingsAsync(PrintSettingsInput input, string admin, CancellationToken ct)
    {
        var settings = await db.PrintSettings.FirstAsync(ct);
        settings.SellingOn = input.SellingOn;
        settings.MinQuantity = input.MinQuantity;
        settings.QuantityStep = input.QuantityStep;
        settings.DeliveryChargeInr = input.DeliveryChargeInr;
        settings.DeliveryDays = input.DeliveryDays;
        settings.PricesIncludeGst = input.PricesIncludeGst;
        settings.GstPercent = input.GstPercent;
        settings.UpdatedOn = DateTime.UtcNow;
        settings.UpdatedBy = admin;
        var prices = (input.Prices ?? []).Select(p => new PrintPrice
        {
            Id = Guid.NewGuid(), Finish = p.Finish, QuantityFrom = p.QuantityFrom, PricePerCardInr = p.PricePerCardInr, IsActive = p.IsActive,
        }).ToList();
        if (PrintQuotes.Problems(settings, prices) is { Count: > 0 } problems) return Result<PrintSettingsDto>.Fail(problems);

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.PrintPrices.ExecuteDeleteAsync(ct);
            db.PrintPrices.AddRange(prices);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return Result<PrintSettingsDto>.Success(await SettingsAsync(ct), "Print prices saved.");
    }

    // ───────────── Orders ─────────────

    public async Task<AdminPrintOrderList> ListAsync(PrintOrderListRequest request, CancellationToken ct)
    {
        var orders = db.PrintOrders.AsNoTracking();
        // Without a filter: real orders only, not unfinished ones.
        orders = request.Status is not { } status ? orders.Where(o => o.PaidOn != null)
            : status == PrintOrderStatus.Cancelled ? orders.Where(o => o.Status == status && o.PaidOn == null) : orders.Where(o => o.Status == status);
        if (request.Kind is { } kind) orders = orders.Where(o => o.Kind == kind);
        if (request.Step is { } step) orders = orders.Where(o => o.Step == step && o.State == BookState.Normal);
        if (request.State is { } state) orders = orders.Where(o => o.Step != BookStep.None && o.State == state);
        if (request.Urgent) orders = orders.Where(Urgent());
        if (request.Problem) orders = orders.Where(o => o.Problems.Any(p => p.SolvedOn == null));
        if (request.Search?.Trim() is { Length: > 0 } search)
        {
            var sequence = int.TryParse(search.TrimStart('S', 'H', 's', 'h'), out var number) ? number - 10000 : -1;
            orders = orders.Where(o => o.Sequence == sequence || o.WeddingName.Contains(search) || o.DeliveryName.Contains(search)
                || o.DeliveryMobile.Contains(search) || (o.CourierName != null && o.CourierName.Contains(search)) || (o.TrackingNumber != null && o.TrackingNumber.Contains(search)));
        }
        var size = Math.Clamp(request.PageSize, 1, 100);
        var page = await (request.Urgent ? orders.OrderBy(o => o.ExpectedOn).ThenBy(o => o.Sequence) : orders.OrderByDescending(o => o.PaidOn ?? o.CreatedOn).ThenBy(o => o.Sequence))
            .Include(o => o.Items).Include(o => o.Events).Include(o => o.Problems).AsSplitQuery()
            .Skip((Math.Max(1, request.Page) - 1) * size).Take(size).ToListAsync(ct);
        return new AdminPrintOrderList(page.Select(Row).ToList(), await orders.CountAsync(ct),
            await db.PrintOrders.CountAsync(o => o.Status == PrintOrderStatus.Paid, ct), await db.PrintOrders.CountAsync(Urgent(), ct),
            await db.PrintOrders.CountAsync(o => o.State == BookState.Cancelled || o.State == BookState.Returned, ct),
            await db.PrintOrders.CountAsync(o => o.Problems.Any(p => p.SolvedOn == null), ct));
    }

    private static System.Linq.Expressions.Expression<Func<PrintOrder, bool>> Urgent()
    {
        var until = PrintOrderService.Today.AddDays(BookTracking.UrgentDays);
        return o => o.Step != BookStep.None && o.Step < BookStep.Delivered && o.State == BookState.Normal && o.ExpectedOn <= until;
    }

    public async Task<AdminPrintOrder?> OrderAsync(Guid id, CancellationToken ct) =>
        await db.PrintOrders.AsNoTracking().Include(o => o.Items).Include(o => o.Events).Include(o => o.Problems).AsSplitQuery().FirstOrDefaultAsync(o => o.Id == id, ct) is { } order
            ? Row(order) : null;

    private static AdminPrintOrder Row(PrintOrder o)
    {
        // Gold foil goes to the printer as two files; the whole card is there too, to check against.
        PrintFileKind[] kinds = o.Kind == PrintOrderKind.Book ? o.PrintedPages > 0 ? [PrintFileKind.BookInside, PrintFileKind.BookCover] : [PrintFileKind.Book]
            : o.Finish == PrintFinish.GoldFoil ? [PrintFileKind.Card, PrintFileKind.Colour, PrintFileKind.Foil] : [PrintFileKind.Card];
        return new AdminPrintOrder(PrintOrderDto.From(o), o.TenantId, o.WeddingName,
            o.Items.SelectMany(i => kinds.Select(k => new AdminPrintFile(i.Id, k, PrintOrderService.FileName(o, i, k)))).ToList(),
            o.StatusUpdatedOn, o.StatusUpdatedBy,
            o.Events.OrderByDescending(e => e.OccurredOn).Select(e => new AdminOrderEvent(e.Kind, e.Step, e.State, e.OccurredOn, e.By, e.Note, e.NoteHi, e.NewDate, e.Reason)).ToList(),
            o.TrackingNumber == null ? null : new Shipment(o.CourierName, o.TrackingNumber, o.TrackingUrl),
            o.Problems.OrderByDescending(p => p.CreatedOn)
                .Select(p => new AdminOrderProblem(p.Id, p.Text, OrderProblemService.PhotoNames(p.Photos).Length, p.CreatedOn, p.SolvedOn, p.SolvedBy)).ToList());
    }

    public async Task<Result<AdminPrintOrder>> UpdateAsync(Guid id, PrintOrderUpdate update, string admin, CancellationToken ct)
    {
        var order = await db.PrintOrders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order == null) return Result<AdminPrintOrder>.Fail("Order not found.");
        // Books have their own steps, each written down: see BookTrackingService.
        if (order.Kind == PrintOrderKind.Book) return Result<AdminPrintOrder>.Fail("Use the steps to change a book order.");
        if (order.Status < PrintOrderStatus.Paid) return Result<AdminPrintOrder>.Fail("This order isn't paid, so it can't be printed.");
        if (!Enum.IsDefined(update.Status) || update.Status < PrintOrderStatus.Paid)
            return Result<AdminPrintOrder>.Fail("Choose Paid, Printing, Shipped or Delivered.");
        var tracking = TextTidy.LineOrNull(update.TrackingNumber);
        if (tracking?.Length > MaxTracking) return Result<AdminPrintOrder>.Fail("The tracking number is too long (100 characters max).");

        order.Status = update.Status;
        order.TrackingNumber = tracking;
        order.StatusUpdatedOn = DateTime.UtcNow;
        order.StatusUpdatedBy = admin;
        await db.SaveChangesAsync(ct);
        return Result<AdminPrintOrder>.Success(Row(order), $"Order {order.Number} saved.");
    }

    public async Task<PrintPdf?> FileAsync(Guid orderId, Guid itemId, PrintFileKind kind, CancellationToken ct)
    {
        var order = await db.PrintOrders.AsNoTracking().Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.PaidOn != null, ct);
        return order?.Items.FirstOrDefault(i => i.Id == itemId) is { } item ? await PrintOrderService.FileAsync(db, order, item, kind, ct) : null;
    }
}
