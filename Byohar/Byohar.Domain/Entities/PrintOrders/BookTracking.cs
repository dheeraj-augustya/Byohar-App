namespace Byohar.Domain.Entities.PrintOrders;

/// <summary>How far a printed book is. A step is reached only when somebody or the payment says so, never because days passed.</summary>
public enum BookStep
{
    /// <summary>Not paid yet, or an order of cards.</summary>
    None = 0,

    Placed = 1,
    Checked = 2,
    Printing = 3,
    Packed = 4,
    Sent = 5,
    OutForDelivery = 6,
    Delivered = 7,
}

public enum BookState
{
    /// <summary>On its way through the steps.</summary>
    Normal = 0,

    /// <summary>Cancelled after payment. The money isn't returned yet.</summary>
    Cancelled = 1,

    /// <summary>The admin has returned the money at the payment company.</summary>
    Refunded = 2,

    DeliveryFailed = 3,
    Returned = 4,
}

public enum DateReason
{
    Printing = 1,
    Courier = 2,
    Address = 3,
    Other = 4,
}

public enum OrderEventKind
{
    Step = 0,

    /// <summary>Moved back to an earlier step, with the reason in the note.</summary>
    Correction = 1,

    /// <summary>Where the parcel is.</summary>
    Place = 2,

    NewDate = 3,
    State = 4,

    /// <summary>The courier or tracking number was corrected.</summary>
    Courier = 5,
}

/// <summary>One thing that happened to a book order. Rows are only added, never changed.</summary>
public class PrintOrderEvent
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public OrderEventKind Kind { get; set; }

    /// <summary>The order's step after this.</summary>
    public BookStep Step { get; set; }

    /// <summary>The order's state after this.</summary>
    public BookState State { get; set; }

    public DateTime OccurredOn { get; set; }

    /// <summary>The admin's email, "owner" or "payment". Never shown to the owner.</summary>
    public string By { get; set; } = string.Empty;

    public string? Note { get; set; }
    public string? NoteHi { get; set; }
    public DateOnly? NewDate { get; set; }
    public DateReason? Reason { get; set; }
}

/// <summary>The promise to book customers. One row, changed on the admin's "Delivery" page; an order keeps the plan it was bought with.</summary>
public class DeliveryPlan
{
    public const int OnlyId = 1;

    public int Id { get; set; } = OnlyId;

    /// <summary>Days after payment for steps 1 to 7, e.g. "0,1,2,5,6,9,10". The last one is the promise.</summary>
    public string StepDays { get; set; } = "0,1,2,5,6,9,10";

    public DateTime? UpdatedOn { get; set; }
    public string? UpdatedBy { get; set; }
}
