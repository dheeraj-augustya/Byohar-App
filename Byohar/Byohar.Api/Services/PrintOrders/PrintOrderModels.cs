using System.Text.Json;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.PrintOrders;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.PrintOrders;

namespace Byohar.Api.Services.PrintOrders;

// ───────────── Owner: what's on sale ─────────────

/// <summary>The box on the owner's card page. Not shown when <paramref name="Available"/> is false.</summary>
public record PrintOffer(bool Available, decimal FromPriceInr, int MinQuantity, int Orders);

public record PrintLevelDto(int QuantityFrom, decimal PricePerCardInr);

public record PrintFinishDto(PrintFinish Finish, List<PrintLevelDto> Levels);

/// <param name="Address">The whole address in one line. Made on the server when the parts are sent; older apps send only this.</param>
public record PrintDelivery(string? Name, string? Mobile, string? Address, string? Pin, string? House = null, string? Area = null,
    string? Landmark = null, string? City = null, string? State = null)
{
    public static PrintDelivery From(PrintOrder o) => new(o.DeliveryName, o.DeliveryMobile, o.DeliveryAddress, o.DeliveryPin, o.DeliveryHouse,
        o.DeliveryArea, o.DeliveryLandmark, o.DeliveryCity, o.DeliveryState);

    public void CopyTo(PrintOrder o)
    {
        (o.DeliveryName, o.DeliveryMobile, o.DeliveryAddress, o.DeliveryPin) = (Name!, Mobile!, Address!, Pin!);
        (o.DeliveryHouse, o.DeliveryArea, o.DeliveryLandmark, o.DeliveryCity, o.DeliveryState) = (House, Area, Landmark, City, State);
    }
}

/// <summary>Everything the buying steps start with, already filled from the wedding in both languages.</summary>
public record PrintStart(Guid DesignId, int DesignVersion, string DesignName, CardLanguage Language, int MinQuantity, int QuantityStep,
    int MaxFunctions, List<PrintFinishDto> Finishes, PrintCardDetails English, PrintCardDetails Hindi, PrintDelivery Delivery,
    CardTopOptions TopOptions);

// ───────────── Owner: requests ─────────────

public record PrintPreviewRequest(CardLanguage Language, PrintCardDetails Details);

/// <summary>The outside and inside pages as JPEG pictures.</summary>
public record PrintPreview(List<byte[]> Pages);

public record PrintQuoteRequest(PrintFinish Finish, List<int> Quantities, DateOnly? FirstDate);

/// <param name="Late">The cards can't arrive 15 days before the first function.</param>
public record PrintQuoteDto(PrintQuote Quote, DateOnly ExpectedOn, bool Late);

public record PlacePrintItem(CardLanguage Language, int Quantity, PrintCardDetails Details);

/// <param name="RequestId">Made by the app for each confirmation; sending it twice returns the same order.</param>
/// <param name="ShownTotalInr">The total on the customer's screen. Never used as the price: if it differs from ours, nothing is ordered.</param>
public record PlacePrintOrder(Guid RequestId, Guid DesignId, PrintFinish Finish, List<PlacePrintItem> Items, PrintDelivery Delivery,
    bool UpdateWedding, bool DetailsChecked, bool NoCancelAccepted, decimal ShownTotalInr, int? DesignVersion = null);

// ───────────── Orders ─────────────

public record PrintItemDto(Guid Id, CardLanguage Language, int Quantity, decimal PricePerCardInr, decimal AmountInr,
    PrintCardDetails? Details)
{
    public static PrintItemDto From(PrintOrderItem i) => new(i.Id, i.Language, i.Quantity, i.PricePerCardInr, i.AmountInr,
        i.DetailsJson.Length == 0 ? null : JsonSerializer.Deserialize<PrintCardDetails>(i.DetailsJson, JsonSerializerOptions.Web));
}

/// <summary>The book of an order, as it was when ordered.</summary>
/// <param name="Pages">Pages with the family's shagun, which decide the price; <paramref name="PrintedPages"/> are all inside pages.</param>
public record OrderedBook(string Name, string NameHi, int Pages, int PrintedPages, int IncludedPages, decimal PriceInr, decimal ExtraPageInr);

/// <param name="Book">Null for cards.</param>
/// <param name="Tracking">The steps of a paid book. Needs the order's events to be loaded.</param>
public record PrintOrderDto(Guid Id, string Number, string DesignName, PrintFinish Finish, PrintOrderStatus Status,
    decimal SubtotalInr, decimal DeliveryInr, decimal GstPercent, bool PricesIncludeGst, decimal GstInr, decimal TotalInr,
    PrintDelivery Delivery, DateOnly WeddingDate, DateTime CreatedOn, DateTime? PaidOn, DateOnly? ExpectedOn,
    string? TrackingNumber, List<PrintItemDto> Items, PrintOrderKind Kind, OrderedBook? Book, BookTrackingDto? Tracking)
{
    public static PrintOrderDto From(PrintOrder o) => new(o.Id, o.Number, o.DesignName, o.Finish, o.Status, o.SubtotalInr,
        o.DeliveryInr, o.GstPercent, o.PricesIncludeGst, o.GstInr, o.TotalInr,
        PrintDelivery.From(o), o.WeddingDate, o.CreatedOn,
        o.PaidOn, o.ExpectedOn, o.Kind == PrintOrderKind.Book && o.Step < BookStep.Sent ? null : o.TrackingNumber, o.Items.OrderByDescending(i => i.Language).Select(PrintItemDto.From).ToList(), o.Kind,
        o.Kind == PrintOrderKind.Book ? new OrderedBook(o.EditionName ?? "", o.EditionNameHi ?? "", o.Pages, o.PrintedPages > 0 ? o.PrintedPages : o.Pages, o.IncludedPages, o.BookPriceInr, o.ExtraPageInr) : null,
        BookTracking.Of(o, PrintOrderService.Today));
}

/// <param name="PaymentUrl">The payment page; null when it couldn't be made, and the customer can try again.</param>
public record PlacedPrintOrder(PrintOrderDto Order, string? PaymentUrl);

public record PrintPdf(byte[] Content, string FileName);

// ───────────── Admin ─────────────

public record PrintPriceRow(PrintFinish Finish, int QuantityFrom, decimal PricePerCardInr, bool IsActive);

public record PrintSettingsInput(bool SellingOn, int MinQuantity, int QuantityStep, decimal DeliveryChargeInr, int DeliveryDays,
    bool PricesIncludeGst, decimal GstPercent, List<PrintPriceRow> Prices);

/// <param name="PaymentsReady">The Razorpay keys are set on the server; without them nobody can pay.</param>
public record PrintSettingsDto(bool SellingOn, int MinQuantity, int QuantityStep, decimal DeliveryChargeInr, int DeliveryDays,
    bool PricesIncludeGst, decimal GstPercent, List<PrintPriceRow> Prices, bool PaymentsReady, DateTime? UpdatedOn, string? UpdatedBy);

/// <param name="Urgent">Books that are late or have two days left.</param>
/// <param name="Problem">Orders with a problem the owner reported and nobody solved yet.</param>
public record PrintOrderListRequest(string? Search, PrintOrderStatus? Status, int Page = 1, int PageSize = 25, BookStep? Step = null,
    BookState? State = null, bool Urgent = false, PrintOrderKind? Kind = null, bool Problem = false);

/// <summary>One line of an order's history, with who did it.</summary>
public record AdminOrderEvent(OrderEventKind Kind, BookStep Step, BookState State, DateTime On, string By, string? Note, string? NoteHi,
    DateOnly? NewDate, DateReason? Reason);

public record AdminPrintFile(Guid ItemId, PrintFileKind Kind, string FileName);

public record AdminPrintOrder(PrintOrderDto Order, Guid WeddingId, string WeddingName, List<AdminPrintFile> Files,
    DateTime? StatusUpdatedOn, string? StatusUpdatedBy, List<AdminOrderEvent> History, Shipment? Shipment,
    List<AdminOrderProblem> Problems);

/// <param name="Photos">How many photos came with it.</param>
public record AdminOrderProblem(Guid Id, string Text, int Photos, DateTime On, DateTime? SolvedOn, string? SolvedBy);

/// <param name="ToPrint">Paid orders the admin hasn't sent to the printer yet.</param>
/// <param name="Urgent">Books that are late or have two days left.</param>
/// <param name="ToRefund">Cancelled or returned books whose money may have to be returned.</param>
public record AdminPrintOrderList(List<AdminPrintOrder> Items, int Total, int ToPrint, int Urgent, int ToRefund, int Problems);

public record PrintOrderUpdate(PrintOrderStatus Status, string? TrackingNumber);
