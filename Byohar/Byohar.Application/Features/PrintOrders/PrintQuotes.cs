using Byohar.Domain.Entities.PrintOrders;
using Byohar.Shared.Wrapper;

namespace Byohar.Application.Features.PrintOrders;

/// <summary>"Order 200 and pay ₹75 per card."</summary>
public sealed record NextPriceLevel(int Quantity, decimal PricePerCardInr);

public sealed record PrintQuoteLine(int Quantity, decimal PricePerCardInr, decimal AmountInr, NextPriceLevel? Next);

/// <param name="GstInr">The GST inside <paramref name="TotalInr"/>, whether it was included or added.</param>
public sealed record PrintQuote(List<PrintQuoteLine> Lines, decimal SubtotalInr, decimal DeliveryInr,
    decimal GstPercent, bool PricesIncludeGst, decimal GstInr, decimal TotalInr);

/// <summary>The only place where the price of printed cards is worked out. Every number comes from the admin's settings.</summary>
public static class PrintQuotes
{
    /// <summary>A typing slip ("20000") shouldn't become an order.</summary>
    public const int MaxQuantity = 10_000;

    /// <summary>The next price level is worth mentioning when it's this many quantity steps away or closer.</summary>
    private const int NearSteps = 2;

    /// <summary>Prices of one finish that are on, by quantity. Empty when it can't be bought at the minimum quantity.</summary>
    public static List<PrintPrice> Levels(PrintSettings settings, IEnumerable<PrintPrice> prices, PrintFinish finish)
    {
        var levels = prices.Where(p => p.IsActive && p.Finish == finish).OrderBy(p => p.QuantityFrom).ToList();
        return levels.Count > 0 && levels[0].QuantityFrom <= settings.MinQuantity ? levels : [];
    }

    /// <param name="quantities">One per language. Each has its own minimum and its own price level.</param>
    public static Result<PrintQuote> For(PrintSettings settings, IReadOnlyCollection<PrintPrice> prices, PrintFinish finish,
        IReadOnlyCollection<int> quantities)
    {
        var levels = Levels(settings, prices, finish);
        if (levels.Count == 0) return Result<PrintQuote>.Fail("This finish isn't available now. Please choose another.");
        if (quantities.Count == 0) return Result<PrintQuote>.Fail("Choose how many cards you want.");
        if (quantities.Any(q => q < settings.MinQuantity))
            return Result<PrintQuote>.Fail($"Order at least {settings.MinQuantity} cards in each language.");
        if (quantities.Any(q => q > MaxQuantity)) return Result<PrintQuote>.Fail($"Order at most {MaxQuantity} cards at a time.");
        if (quantities.Any(q => (q - settings.MinQuantity) % settings.QuantityStep != 0))
            return Result<PrintQuote>.Fail($"Change the quantity in steps of {settings.QuantityStep}.");

        var lines = quantities.Select(quantity =>
        {
            var level = levels.Last(l => l.QuantityFrom <= quantity);
            var next = levels.FirstOrDefault(l => l.QuantityFrom > quantity && l.PricePerCardInr < level.PricePerCardInr);
            var near = next != null && next.QuantityFrom - quantity <= NearSteps * settings.QuantityStep;
            return new PrintQuoteLine(quantity, level.PricePerCardInr, quantity * level.PricePerCardInr,
                near ? new NextPriceLevel(next!.QuantityFrom, next.PricePerCardInr) : null);
        }).ToList();

        var subtotal = lines.Sum(l => l.AmountInr);
        var before = subtotal + settings.DeliveryChargeInr;
        var gst = Round(settings.PricesIncludeGst
            ? before - before / (1 + settings.GstPercent / 100)
            : before * settings.GstPercent / 100);
        return Result<PrintQuote>.Success(new PrintQuote(lines, subtotal, settings.DeliveryChargeInr, settings.GstPercent,
            settings.PricesIncludeGst, gst, settings.PricesIncludeGst ? before : before + gst));
    }

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>What's wrong with the admin's settings; empty when they can be saved.</summary>
    public static List<string> Problems(PrintSettings s, IReadOnlyCollection<PrintPrice> prices)
    {
        var errors = new List<string>();
        if (s.MinQuantity is < 1 or > MaxQuantity) errors.Add($"The minimum quantity must be between 1 and {MaxQuantity}.");
        if (s.QuantityStep is < 1 or > MaxQuantity) errors.Add($"The quantity step must be between 1 and {MaxQuantity}.");
        if (s.DeliveryChargeInr is < 0 or > 100_000 || Paise(s.DeliveryChargeInr)) errors.Add("Enter a delivery charge between ₹0 and ₹1,00,000.");
        if (s.DeliveryDays is < 1 or > 120) errors.Add("The delivery time must be between 1 and 120 days.");
        if (s.GstPercent is < 0 or > 100 || Paise(s.GstPercent)) errors.Add("GST must be between 0% and 100%.");
        if (prices.Any(p => !Enum.IsDefined(p.Finish))) errors.Add("Choose a finish for every price.");
        if (prices.Any(p => p.QuantityFrom is < 1 or > MaxQuantity)) errors.Add($"\"Quantity from\" must be between 1 and {MaxQuantity}.");
        if (prices.Any(p => p.PricePerCardInr is <= 0 or > 100_000 || Paise(p.PricePerCardInr))) errors.Add("Every price per card must be more than ₹0, with at most two decimals.");
        if (prices.GroupBy(p => (p.Finish, p.QuantityFrom)).Any(g => g.Count() > 1)) errors.Add("Two prices have the same finish and quantity.");
        if (s.SellingOn && Enum.GetValues<PrintFinish>().All(f => Levels(s, prices, f).Count == 0))
            errors.Add($"To sell printed cards, switch on at least one price that starts at {s.MinQuantity} cards or fewer.");
        return errors;
    }

    private static bool Paise(decimal amount) => decimal.Round(amount, 2) != amount;
}
