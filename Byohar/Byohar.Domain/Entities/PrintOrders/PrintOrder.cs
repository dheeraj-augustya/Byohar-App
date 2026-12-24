using Byohar.Domain.Entities.Invitations;

namespace Byohar.Domain.Entities.PrintOrders;

public enum PrintOrderStatus
{
    AwaitingPayment = 0,

    /// <summary>Never paid and replaced by a newer order; or, with <see cref="PrintOrder.PaidOn"/>, a book cancelled after payment.</summary>
    Cancelled = 1,

    Paid = 2,
    Printing = 3,
    Shipped = 4,
    Delivered = 5,
}

public enum PrintOrderKind
{
    Cards = 0,
    Book = 1,
}

/// <summary>
/// An order for paper cards or a printed Shagun book. Everything about it (texts, prices, address, PDFs) is a copy made when the
/// owner confirmed, so later changes to the wedding, the design or the prices never reach it.
/// </summary>
public class PrintOrder
{
    public Guid Id { get; set; }

    /// <summary>Counted by the database; see <see cref="Number"/>.</summary>
    public int Sequence { get; set; }

    /// <summary>What the customer and the printer see, e.g. "SH10001".</summary>
    public string Number => $"SH{10000 + Sequence}";

    public PrintOrderKind Kind { get; set; }
    public Guid TenantId { get; set; }

    /// <summary>Made by the app for each confirmation, so a double tap can't create two orders.</summary>
    public Guid RequestId { get; set; }

    public string WeddingName { get; set; } = string.Empty;
    public Guid DesignId { get; set; }
    public string DesignName { get; set; } = string.Empty;

    /// <summary>The published version of the design that was bought. The PDFs themselves are locked too.</summary>
    public int DesignVersion { get; set; }
    public PrintFinish Finish { get; set; }

    // Books only: the edition as it was when ordered.
    public string? EditionName { get; set; }
    public string? EditionNameHi { get; set; }

    /// <summary>Inside pages with the family's shagun, without the covers. These decide the price.</summary>
    public int Pages { get; set; }

    /// <summary>All inside pages of the printed book, with photos and lined pages. 0: ordered before books were filled up.</summary>
    public int PrintedPages { get; set; }

    public int IncludedPages { get; set; }
    public decimal BookPriceInr { get; set; }
    public decimal ExtraPageInr { get; set; }
    public PrintOrderStatus Status { get; set; }

    public decimal SubtotalInr { get; set; }
    public decimal DeliveryInr { get; set; }
    public decimal GstPercent { get; set; }
    public bool PricesIncludeGst { get; set; }

    /// <summary>The GST inside <see cref="TotalInr"/>.</summary>
    public decimal GstInr { get; set; }

    public decimal TotalInr { get; set; }
    public int DeliveryDays { get; set; }

    public string DeliveryName { get; set; } = string.Empty;
    public string DeliveryMobile { get; set; } = string.Empty;
    public string DeliveryAddress { get; set; } = string.Empty;
    public string DeliveryPin { get; set; } = string.Empty;

    // The parts of DeliveryAddress, as couriers ask for them. Null: ordered with an app that had one address box.
    public string? DeliveryHouse { get; set; }
    public string? DeliveryArea { get; set; }
    public string? DeliveryLandmark { get; set; }
    public string? DeliveryCity { get; set; }
    public string? DeliveryState { get; set; }

    /// <summary>The main date on the cards.</summary>
    public DateOnly WeddingDate { get; set; }

    public DateTime CreatedOn { get; set; }

    /// <summary>Set only by a payment message whose signature the server verified.</summary>
    public DateTime? PaidOn { get; set; }

    /// <summary>Promised first from the day of payment; the admin can give a new date with a reason.</summary>
    public DateOnly? ExpectedOn { get; set; }

    // Books only. Status follows these for older apps.
    public BookStep Step { get; set; }
    public BookState State { get; set; }

    /// <summary>The delivery plan the book was bought with (<see cref="DeliveryPlan.StepDays"/>). Null: ordered before there was one.</summary>
    public string? StepDays { get; set; }

    public string? CourierName { get; set; }
    public string? TrackingNumber { get; set; }
    public string? TrackingUrl { get; set; }
    public DateTime? StatusUpdatedOn { get; set; }
    public string? StatusUpdatedBy { get; set; }

    public List<PrintOrderItem> Items { get; set; } = new();
    public List<PrintPayment> Payments { get; set; } = new();
    public List<PrintOrderEvent> Events { get; set; } = new();
    public List<OrderProblem> Problems { get; set; } = new();
}

/// <summary>The cards, or the copies of the book, of one language in an order.</summary>
public class PrintOrderItem
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public CardLanguage Language { get; set; }
    public int Quantity { get; set; }
    public decimal PricePerCardInr { get; set; }
    public decimal AmountInr { get; set; }

    /// <summary>Exactly what was printed on the card (PrintCardDetails as JSON).</summary>
    public string DetailsJson { get; set; } = string.Empty;

    /// <summary>The symbol on the card. Its drawing is locked in the PDFs; this keeps it from being deleted.</summary>
    public Guid? SymbolId { get; set; }

    public List<PrintOrderFile> Files { get; set; } = new();
}

public enum PrintFileKind
{
    /// <summary>The whole card.</summary>
    Card = 0,

    /// <summary>Gold foil orders: everything except the foil.</summary>
    Colour = 1,

    /// <summary>Gold foil orders: the foil areas in black.</summary>
    Foil = 2,

    /// <summary>The whole Shagun book in one A4 file: only in the first orders.</summary>
    Book = 3,

    /// <summary>The inside pages of a Shagun book, with bleed and binding room.</summary>
    BookInside = 4,

    /// <summary>The front and back cover of a Shagun book, with bleed.</summary>
    BookCover = 5,

    /// <summary>A JPEG of the front cover, for the owner's list of orders. Older orders have none.</summary>
    BookPhoto = 6,
}

/// <summary>A locked PDF. Written once with the order and never changed.</summary>
public class PrintOrderFile
{
    public Guid Id { get; set; }
    public Guid ItemId { get; set; }
    public PrintFileKind Kind { get; set; }
    public byte[] Content { get; set; } = [];
}

/// <summary>One payment page made for an order. A new one is made when the last has expired.</summary>
public class PrintPayment
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public PrintOrder? Order { get; set; }

    /// <summary>The payment company's id for the page.</summary>
    public string LinkId { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;
    public long AmountPaise { get; set; }
    public DateTime CreatedOn { get; set; }
    public DateTime ExpiresOn { get; set; }

    /// <summary>The payment company's id for the money received.</summary>
    public string? PaymentId { get; set; }

    public DateTime? PaidOn { get; set; }
}
