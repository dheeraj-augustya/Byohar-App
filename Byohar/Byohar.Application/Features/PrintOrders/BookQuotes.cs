using Byohar.Domain.Entities.PrintOrders;
using Byohar.Shared.Wrapper;

namespace Byohar.Application.Features.PrintOrders;

/// <param name="Pages">Inside pages with this family's shagun; covers, photos and lined pages are never counted.</param>
/// <param name="EachInr">One book with its extra pages.</param>
/// <param name="GstInr">The GST inside <paramref name="TotalInr"/>, whether it was included or added.</param>
public sealed record BookQuote(int Copies, int Pages, int IncludedPages, int ExtraPages, decimal PriceInr, decimal ExtraPageInr,
    decimal EachInr, decimal SubtotalInr, decimal DeliveryInr, decimal GstPercent, bool PricesIncludeGst, decimal GstInr, decimal TotalInr);

/// <summary>The only place where the price of a printed book is worked out. Every number comes from the admin's page.</summary>
public static class BookQuotes
{
    public const int MaxCopies = 50;

    public static Result<BookQuote> For(BookEdition e, int pages, int copies)
    {
        if (copies is < 1 or > MaxCopies) return Result<BookQuote>.Fail($"Choose between 1 and {MaxCopies} copies.");
        var extra = Math.Max(0, pages - e.IncludedPages);
        var each = e.PriceInr + extra * e.ExtraPageInr;
        var before = each * copies + e.DeliveryInr;
        var gst = Math.Round(e.PricesIncludeGst ? before - before / (1 + e.GstPercent / 100) : before * e.GstPercent / 100, 2, MidpointRounding.AwayFromZero);
        return Result<BookQuote>.Success(new BookQuote(copies, pages, e.IncludedPages, extra, e.PriceInr, e.ExtraPageInr, each, each * copies,
            e.DeliveryInr, e.GstPercent, e.PricesIncludeGst, gst, e.PricesIncludeGst ? before : before + gst));
    }

    /// <summary>What's wrong with the admin's page; empty when it can be saved.</summary>
    public static List<string> Problems(BookShop shop, IReadOnlyCollection<BookEdition> editions)
    {
        var errors = new List<string>();
        void Check(BookEdition e, bool ok, string text)
        {
            if (!ok) errors.Add($"{(e.NameEn.Length > 0 ? e.NameEn : "Book")}: {text}");
        }
        static bool Money(decimal v, decimal from, decimal to) => v >= from && v <= to && decimal.Round(v, 2) == v;
        if (!Money(shop.PaymentFeePercent, 0, 20)) errors.Add("The payment fee must be between 0% and 20%.");
        if (!Money(shop.BleedMm, 0, 20)) errors.Add("The cut allowance must be between 0 and 20 mm.");
        if (!Money(shop.BindingMm, 0, 30)) errors.Add("The binding room must be between 0 and 30 mm.");
        if (shop.PageMultiple is < 1 or > 32) errors.Add("Pages must come in multiples between 1 and 32.");
        foreach (var e in editions)
        {
            Check(e, Money(e.CoverBleedMm, 0, 40), "the cover's cut allowance must be between 0 and 40 mm.");
            Check(e, e.NameEn.Length is > 0 and <= 80 && e.NameHi.Length is > 0 and <= 80, "write the name in English and Hindi, up to 80 letters.");
            Check(e, e.DescriptionEn.Length <= 500 && e.DescriptionHi.Length <= 500, "the description can have up to 500 letters.");
            Check(e, Money(e.PriceInr, 1, 200_000), "the price must be between ₹1 and ₹2,00,000.");
            Check(e, e.IncludedPages is >= 1 and <= 200, "included pages must be between 1 and 200.");
            Check(e, Money(e.ExtraPageInr, 0, 10_000), "the extra page price must be between ₹0 and ₹10,000.");
            Check(e, Money(e.DeliveryInr, 0, 100_000), "the delivery charge must be between ₹0 and ₹1,00,000.");
            Check(e, e.DeliveryDays is >= 1 and <= 120, "delivery must be between 1 and 120 days.");
            Check(e, Money(e.GstPercent, 0, 100), "GST must be between 0% and 100%.");
            Check(e, e.MyCostInr is not { } cost || Money(cost, 0, 200_000), "my cost must be between ₹0 and ₹2,00,000.");
            Check(e, Money(e.CommissionInr, 0, 200_000), "the commission must be between ₹0 and ₹2,00,000.");
        }
        if (editions.Count(e => e.SelectedFirst) > 1) errors.Add("Only one book can be selected first.");
        if (shop.SellingOn && !editions.Any(e => e.IsActive)) errors.Add("Switch on at least one book to sell books.");
        return errors;
    }
}
