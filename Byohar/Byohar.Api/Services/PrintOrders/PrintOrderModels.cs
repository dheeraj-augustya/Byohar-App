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

public record PrintDelivery(string? Name, string? Mobile, string? Address, string? Pin);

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
public record PrintOrderDto(Guid Id, string Number, string DesignName, PrintFinish Finish, PrintOrderStatus Status,
    decimal SubtotalInr, decimal DeliveryInr, decimal GstPercent, bool PricesIncludeGst, decimal GstInr, decimal TotalInr,
    PrintDelivery Delivery, DateOnly WeddingDate, DateTime CreatedOn, DateTime? PaidOn, DateOnly? ExpectedOn,
    string? TrackingNumber, List<PrintItemDto> Items, PrintOrderKind Kind, OrderedBook? Book)
{
    public static PrintOrderDto From(PrintOrder o) => new(o.Id, o.Number, o.DesignName, o.Finish, o.Status, o.SubtotalInr,
        o.DeliveryInr, o.GstPercent, o.PricesIncludeGst, o.GstInr, o.TotalInr,
        new PrintDelivery(o.DeliveryName, o.DeliveryMobile, o.DeliveryAddress, o.DeliveryPin), o.WeddingDate, o.CreatedOn,
        o.PaidOn, o.ExpectedOn, o.TrackingNumber, o.Items.OrderByDescending(i => i.Language).Select(PrintItemDto.From).ToList(), o.Kind,
        o.Kind == PrintOrderKind.Book ? new OrderedBook(o.EditionName ?? "", o.EditionNameHi ?? "", o.Pages, o.PrintedPages > 0 ? o.PrintedPages : o.Pages, o.IncludedPages, o.BookPriceInr, o.ExtraPageInr) : null);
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

public record PrintOrderListRequest(string? Search, PrintOrderStatus? Status, int Page = 1, int PageSize = 25);

public record AdminPrintFile(Guid ItemId, PrintFileKind Kind, string FileName);

public record AdminPrintOrder(PrintOrderDto Order, Guid WeddingId, string WeddingName, List<AdminPrintFile> Files,
    DateTime? StatusUpdatedOn, string? StatusUpdatedBy);

/// <param name="ToPrint">Paid orders the admin hasn't sent to the printer yet.</param>
public record AdminPrintOrderList(List<AdminPrintOrder> Items, int Total, int ToPrint);

public record PrintOrderUpdate(PrintOrderStatus Status, string? TrackingNumber);
