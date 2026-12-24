namespace Byohar.Domain.Entities.PrintOrders;

/// <summary>How printed Shagun books are sold. One row, changed on the admin's "Book prices" page.</summary>
public class BookShop
{
    public const int OnlyId = 1;

    public int Id { get; set; } = OnlyId;
    public bool SellingOn { get; set; }

    /// <summary>What the payment company keeps. Only used to show the admin the profit.</summary>
    public decimal PaymentFeePercent { get; set; }

    /// <summary>How far an inside page's background goes past the cut line.</summary>
    public decimal BleedMm { get; set; } = 3;

    /// <summary>Extra room on the side where the pages are bound.</summary>
    public decimal BindingMm { get; set; } = 10;

    /// <summary>The number of inside pages is rounded up to a multiple of this. The customer doesn't pay for the pages added.</summary>
    public int PageMultiple { get; set; } = 4;

    public DateTime? UpdatedOn { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>One kind of printed book, e.g. "Premium hardcover".</summary>
public class BookEdition
{
    public Guid Id { get; set; }
    public int SortOrder { get; set; }
    public string NameEn { get; set; } = string.Empty;
    public string NameHi { get; set; } = string.Empty;

    /// <summary>What the customer gets, one line each.</summary>
    public string DescriptionEn { get; set; } = string.Empty;

    public string DescriptionHi { get; set; } = string.Empty;
    public decimal PriceInr { get; set; }
    public int IncludedPages { get; set; }
    public decimal ExtraPageInr { get; set; }

    /// <summary>How far the cover's background goes past the cut line. A hard cover is folded over its board and needs more.</summary>
    public decimal CoverBleedMm { get; set; } = 3;

    /// <summary>Charged once per order.</summary>
    public decimal DeliveryInr { get; set; }

    public int DeliveryDays { get; set; }
    public decimal GstPercent { get; set; }

    /// <summary>True: GST is already inside the prices. False: it is added on top.</summary>
    public bool PricesIncludeGst { get; set; }

    /// <summary>What one book costs us; null until the admin fills it in. Never sent to customers.</summary>
    public decimal? MyCostInr { get; set; }

    /// <summary>The partner's share. Never sent to customers.</summary>
    public decimal CommissionInr { get; set; }

    public bool IsActive { get; set; }

    /// <summary>Chosen when the customer opens the page. At most one.</summary>
    public bool SelectedFirst { get; set; }

    public bool MostPopular { get; set; }
}
