using Byohar.Application.Features.PrintOrders;
using Byohar.Application.Interfaces.Payments;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.PrintOrders;

public record BookEditionInput(Guid Id, string NameEn, string NameHi, string DescriptionEn, string DescriptionHi, decimal PriceInr, int IncludedPages,
    decimal ExtraPageInr, decimal DeliveryInr, int DeliveryDays, decimal GstPercent, bool PricesIncludeGst, decimal? MyCostInr, decimal CommissionInr,
    bool IsActive, bool SelectedFirst, bool MostPopular, decimal CoverBleedMm);

public record BookPricesInput(bool SellingOn, decimal PaymentFeePercent, List<BookEditionInput> Editions, decimal BleedMm, decimal BindingMm, int PageMultiple);

public record BookPriceChange(DateTime On, string By, string What);

/// <param name="PaymentsReady">The Razorpay keys are set on the server; without them nobody can buy.</param>
public record BookPricesDto(bool SellingOn, decimal PaymentFeePercent, List<BookEditionInput> Editions, bool PaymentsReady, bool TestPayments,
    DateTime? UpdatedOn, string? UpdatedBy, List<BookPriceChange> History, decimal BleedMm, decimal BindingMm, int PageMultiple);

/// <summary>The admin's "Book prices" page. Platform admins only (checked by the controller).</summary>
public class BookAdminService(ApplicationDbContext db, IPaymentPages pages, IConfiguration config)
{
    public const string AuditAction = "book-prices.update";

    public async Task<BookPricesDto> GetAsync(CancellationToken ct)
    {
        var shop = await db.BookShop.AsNoTracking().FirstAsync(ct);
        var editions = await db.BookEditions.AsNoTracking().OrderBy(e => e.SortOrder).ToListAsync(ct);
        var history = await db.AdminAuditLogs.AsNoTracking().Where(a => a.Action == AuditAction).OrderByDescending(a => a.OccurredOn).Take(20)
            .Select(a => new BookPriceChange(a.OccurredOn, a.AdminEmail, a.Detail ?? "")).ToListAsync(ct);
        return new BookPricesDto(shop.SellingOn, shop.PaymentFeePercent, editions.Select(Row).ToList(), pages.IsConfigured,
            config["Razorpay:KeyId"]?.StartsWith("rzp_test_") == true, shop.UpdatedOn, shop.UpdatedBy, history,
            shop.BleedMm, shop.BindingMm, shop.PageMultiple);
    }

    private static BookEditionInput Row(BookEdition e) => new(e.Id, e.NameEn, e.NameHi, e.DescriptionEn, e.DescriptionHi, e.PriceInr, e.IncludedPages,
        e.ExtraPageInr, e.DeliveryInr, e.DeliveryDays, e.GstPercent, e.PricesIncludeGst, e.MyCostInr, e.CommissionInr, e.IsActive, e.SelectedFirst, e.MostPopular,
        e.CoverBleedMm);

    /// <summary>New orders use the new prices at once. Orders already made keep their own copy.</summary>
    /// <returns>What changed, one line per book, for the history.</returns>
    public async Task<Result<List<string>>> SaveAsync(BookPricesInput input, string admin, CancellationToken ct)
    {
        var shop = await db.BookShop.FirstAsync(ct);
        var editions = await db.BookEditions.OrderBy(e => e.SortOrder).ToListAsync(ct);
        var changes = new List<string>();
        if (shop.SellingOn != input.SellingOn) changes.Add($"Selling books: {OnOff(shop.SellingOn)} → {OnOff(input.SellingOn)}");
        if (shop.PaymentFeePercent != input.PaymentFeePercent) changes.Add($"Payment fee: {shop.PaymentFeePercent:0.##}% → {input.PaymentFeePercent:0.##}%");
        void Printer(string name, decimal old, decimal now, string unit)
        {
            if (old != now) changes.Add($"Printer, {name}: {old:0.##}{unit} → {now:0.##}{unit}");
        }
        Printer("cut allowance", shop.BleedMm, input.BleedMm, " mm");
        Printer("binding room", shop.BindingMm, input.BindingMm, " mm");
        Printer("pages in multiples of", shop.PageMultiple, input.PageMultiple, "");
        (shop.BleedMm, shop.BindingMm, shop.PageMultiple) = (input.BleedMm, input.BindingMm, input.PageMultiple);
        shop.SellingOn = input.SellingOn;
        shop.PaymentFeePercent = input.PaymentFeePercent;

        foreach (var row in input.Editions ?? [])
        {
            if (editions.FirstOrDefault(e => e.Id == row.Id) is not { } e) return Result<List<string>>.Fail("Book not found.");
            var now = row with
            {
                NameEn = row.NameEn?.Trim() ?? "", NameHi = row.NameHi?.Trim() ?? "",
                DescriptionEn = Lines(row.DescriptionEn), DescriptionHi = Lines(row.DescriptionHi),
            };
            var parts = Differences(Row(e), now);
            if (parts.Count > 0) changes.Add($"{e.NameEn}: {string.Join(", ", parts)}");
            (e.NameEn, e.NameHi, e.DescriptionEn, e.DescriptionHi) = (now.NameEn, now.NameHi, now.DescriptionEn, now.DescriptionHi);
            (e.PriceInr, e.IncludedPages, e.ExtraPageInr, e.DeliveryInr, e.DeliveryDays) = (now.PriceInr, now.IncludedPages, now.ExtraPageInr, now.DeliveryInr, now.DeliveryDays);
            (e.GstPercent, e.PricesIncludeGst, e.MyCostInr, e.CommissionInr) = (now.GstPercent, now.PricesIncludeGst, now.MyCostInr, now.CommissionInr);
            (e.IsActive, e.SelectedFirst, e.MostPopular) = (now.IsActive, now.SelectedFirst, now.MostPopular);
            e.CoverBleedMm = now.CoverBleedMm;
        }
        if (BookQuotes.Problems(shop, editions) is { Count: > 0 } problems) return Result<List<string>>.Fail(problems);
        if (changes.Count > 0)
        {
            shop.UpdatedOn = DateTime.UtcNow;
            shop.UpdatedBy = admin;
            await db.SaveChangesAsync(ct);
        }
        return Result<List<string>>.Success(changes);
    }

    private static string Lines(string? text) =>
        string.Join('\n', (text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

    private static string OnOff(bool on) => on ? "on" : "off";

    private static List<string> Differences(BookEditionInput old, BookEditionInput now)
    {
        var parts = new List<string>();
        void Add(string name, object? a, object? b)
        {
            if (Equals(a, b)) return;
            static string Say(object? v) => v switch { null => "empty", bool on => OnOff(on), decimal d => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), _ => $"{v}" };
            parts.Add($"{name} {Say(a)} → {Say(b)}");
        }
        Add("price", old.PriceInr, now.PriceInr);
        Add("extra page", old.ExtraPageInr, now.ExtraPageInr);
        Add("included pages", old.IncludedPages, now.IncludedPages);
        Add("cover cut allowance (mm)", old.CoverBleedMm, now.CoverBleedMm);
        Add("delivery", old.DeliveryInr, now.DeliveryInr);
        Add("delivery days", old.DeliveryDays, now.DeliveryDays);
        Add("GST", old.GstPercent, now.GstPercent);
        Add("price includes GST", old.PricesIncludeGst, now.PricesIncludeGst);
        Add("my cost", old.MyCostInr, now.MyCostInr);
        Add("commission", old.CommissionInr, now.CommissionInr);
        Add("on sale", old.IsActive, now.IsActive);
        Add("selected first", old.SelectedFirst, now.SelectedFirst);
        Add("most popular", old.MostPopular, now.MostPopular);
        Add("name", old.NameEn, now.NameEn);
        Add("Hindi name", old.NameHi, now.NameHi);
        if (old.DescriptionEn != now.DescriptionEn || old.DescriptionHi != now.DescriptionHi) parts.Add("description");
        return parts;
    }
}
