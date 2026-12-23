namespace Byohar.Domain.Entities.PrintOrders;

public enum PrintFinish
{
    Standard = 0,
    GoldFoil = 1,
}

/// <summary>How printed cards are sold. One row, changed on the admin's "Print prices" page.</summary>
public class PrintSettings
{
    public const int OnlyId = 1;

    public int Id { get; set; } = OnlyId;

    /// <summary>Owners see the "Buy printed cards" box only when this is on.</summary>
    public bool SellingOn { get; set; }

    public int MinQuantity { get; set; }
    public int QuantityStep { get; set; }
    public decimal DeliveryChargeInr { get; set; }
    public int DeliveryDays { get; set; }

    /// <summary>True: GST is already inside the prices. False: it is added on top.</summary>
    public bool PricesIncludeGst { get; set; }

    public decimal GstPercent { get; set; }
    public DateTime? UpdatedOn { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>The price of one card from a quantity up, for one finish.</summary>
public class PrintPrice
{
    public Guid Id { get; set; }
    public PrintFinish Finish { get; set; }
    public int QuantityFrom { get; set; }
    public decimal PricePerCardInr { get; set; }
    public bool IsActive { get; set; } = true;
}
