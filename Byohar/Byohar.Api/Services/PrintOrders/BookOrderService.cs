using Byohar.Api.Services.ShagunBook;
using Byohar.Application.Features.PrintOrders;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.Billing;
using Byohar.Application.Interfaces.Gallery;
using Byohar.Application.Interfaces.Payments;
using Byohar.Application.Interfaces.Printing;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.PrintOrders;

/// <param name="Ready">Books can be bought now. <paramref name="Entries"/> can still be 0, and the app says why it can't go on.</param>
/// <param name="Orders">Orders of any kind already made.</param>
/// <param name="FunctionsOver">The last function is over, so the book is complete.</param>
public record BookOffer(bool Ready, int Entries, decimal FromPriceInr, int Orders, bool FunctionsOver);

/// <summary>What a customer sees of an edition. The admin's cost and commission are never here.</summary>
public record BookEditionDto(Guid Id, string NameEn, string NameHi, string DescriptionEn, string DescriptionHi, decimal PriceInr,
    int IncludedPages, decimal ExtraPageInr, decimal DeliveryInr, int DeliveryDays, bool SelectedFirst, bool MostPopular);

public record BookStart(List<BookEditionDto> Editions, CardLanguage Language, Guid? DesignId, PrintDelivery Delivery, bool FunctionsToCome, int MaxCopies);

/// <param name="EditionId">Decides how many pages the book is filled to. Null: the edition selected first.</param>
/// <param name="PhotoIds">The photos the owner chose; null: the owner's own photos, without those of guests.</param>
public record BookPreviewRequest(Guid? DesignId, CardLanguage Language, Guid? EditionId = null, List<Guid>? PhotoIds = null);

/// <param name="Version">Which book this is. The order must name it, so nobody pays for a book they haven't seen.</param>
/// <param name="Pages">Inside pages with the family's shagun; these decide the price.</param>
/// <param name="PrintedPages">All inside pages of the printed book.</param>
/// <param name="Photos">The photos that are in the book.</param>
/// <param name="PhotoRoom">The most photos that fit.</param>
public record BookPreviewDto(string Version, int Pictures, int Pages, int PrintedPages, List<Guid> Photos, int PhotoRoom, Dictionary<Guid, BookQuote> Prices);

public record BookQuoteRequest(Guid EditionId, string Version, int Copies);

public record BookQuoteDto(BookQuote Quote, DateOnly ExpectedOn);

/// <param name="ShownTotalInr">The total on the customer's screen. Never used as the price: if it differs from ours, nothing is ordered.</param>
public record PlaceBookOrder(Guid RequestId, Guid EditionId, Guid? DesignId, CardLanguage Language, string Version, int Copies,
    PrintDelivery Delivery, bool Checked, decimal ShownTotalInr, List<Guid>? PhotoIds = null);

/// <summary>
/// The owner buying their printed Shagun book. Every method takes the signed-in owner's wedding. The order itself,
/// its payment and its tracking are the same as for printed cards.
/// </summary>
public class BookOrderService(ApplicationDbContext db, ShagunBookService books, BookPreviews previews, IPrintPdfRenderer renderer,
    IPaymentPages pages, PrintOrderService orders, IWeddingFeatures features, IPhotoStorage storage)
{
    /// <summary>Two on each of 36 pages: more than a book of 40 pages has room for.</summary>
    private const int MaxPhotos = 72;

    private const string NotSold = "Printed books aren't available right now.";
    private const string NoEntries = "Record at least one shagun first. The book is made from your entries.";
    private const string LookAgain = "The book has changed since you saw it. Please look at the preview again.";

    private async Task<List<BookEdition>> EditionsAsync(CancellationToken ct) =>
        pages.IsConfigured && await db.BookShop.AnyAsync(s => s.SellingOn, ct)
            ? await db.BookEditions.AsNoTracking().Where(e => e.IsActive).OrderBy(e => e.SortOrder).ToListAsync(ct) : [];

    private Task<int> EntriesAsync(Guid tenantId, CancellationToken ct) =>
        db.ShagunEntries.CountAsync(s => s.TenantId == tenantId && !s.IsDeleted, ct);

    private async Task<DateTime?> LastFunctionAsync(Guid tenantId, CancellationToken ct) =>
        await db.Events.Where(e => e.TenantId == tenantId && e.IsActive).MaxAsync(e => (DateTime?)e.Date, ct);

    private Task<string> StepDaysAsync(CancellationToken ct) => db.DeliveryPlans.Select(p => p.StepDays).FirstAsync(ct);
    private async Task<int> PromiseAsync(CancellationToken ct) => BookTracking.Days(await StepDaysAsync(ct))[^1];

    private static DateTime Today => PrintOrderService.Today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public async Task<BookOffer> OfferAsync(Guid tenantId, CancellationToken ct)
    {
        var editions = await features.BlockedAsync(tenantId, WeddingFeatures.ShagunBook, ct) == null ? await EditionsAsync(ct) : [];
        return new BookOffer(editions.Count > 0, await EntriesAsync(tenantId, ct), editions.Count > 0 ? editions.Min(e => e.PriceInr) : 0,
            await db.PrintOrders.CountAsync(o => o.TenantId == tenantId && o.Status != PrintOrderStatus.Cancelled, ct),
            await LastFunctionAsync(tenantId, ct) is { } last && last.Date < Today);
    }

    public async Task<Result<BookStart>> StartAsync(Guid tenantId, Guid userId, CancellationToken ct)
    {
        if (await features.BlockedAsync(tenantId, WeddingFeatures.ShagunBook, ct) is { } off) return Result<BookStart>.Fail(off);
        var editions = await EditionsAsync(ct);
        if (editions.Count == 0) return Result<BookStart>.Fail(NotSold);
        if (await EntriesAsync(tenantId, ct) == 0) return Result<BookStart>.Fail(NoEntries);
        var wedding = await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == tenantId, ct);
        var promise = await PromiseAsync(ct);
        return Result<BookStart>.Success(new BookStart(
            editions.Select(e => new BookEditionDto(e.Id, e.NameEn, e.NameHi, e.DescriptionEn, e.DescriptionHi, e.PriceInr, e.IncludedPages,
                e.ExtraPageInr, e.DeliveryInr, promise, e.SelectedFirst, e.MostPopular)).ToList(),
            wedding.ShagunBookLanguage ?? wedding.CardLanguage, wedding.ShagunBookTemplateId, await orders.DeliveryAsync(tenantId, userId, ct),
            await LastFunctionAsync(tenantId, ct) is { } last && last.Date >= Today, BookQuotes.MaxCopies));
    }

    // ───────────── The family's own book ─────────────

    /// <summary>Draws the very pages that will be printed, and says how many there are and what each edition costs with them.</summary>
    public async Task<Result<BookPreviewDto>> PreviewAsync(Guid tenantId, BookPreviewRequest request, CancellationToken ct)
    {
        var editions = await EditionsAsync(ct);
        if (editions.Count == 0) return Result<BookPreviewDto>.Fail(NotSold);
        var edition = request.EditionId is { } id ? editions.FirstOrDefault(e => e.Id == id) : editions.FirstOrDefault(e => e.SelectedFirst) ?? editions[0];
        if (edition == null) return Result<BookPreviewDto>.Fail(NotSold);
        var press = await PressAsync(tenantId, edition, request.PhotoIds, ct);
        var drawn = await DrawAsync(tenantId, request.DesignId, request.Language, press, null, ct);
        if (!drawn.Succeeded) return Result<BookPreviewDto>.Fail(drawn.Messages);
        var (_, version, book) = drawn.Data;
        return Result<BookPreviewDto>.Success(new BookPreviewDto(version, book.Pages.Count, book.OwnPages, book.PrintedPages,
            press.Photos.Take(book.Photos).Select(p => p.Id).ToList(), book.PhotoRoom,
            editions.ToDictionary(e => e.Id, e => BookQuotes.For(e, book.OwnPages, 1).Data)));
    }

    /// <summary>The admin's printer settings for this edition, with this wedding's own photos and nobody else's.</summary>
    private async Task<BookPress> PressAsync(Guid tenantId, BookEdition edition, List<Guid>? chosen, CancellationToken ct)
    {
        var shop = await db.BookShop.AsNoTracking().FirstAsync(ct);
        var photos = db.GalleryPhotos.AsNoTracking().Where(p => p.TenantId == tenantId && !p.IsDeleted && p.Width > 0 && p.Height > 0);
        photos = chosen == null ? photos.Where(p => p.UploadedByGuestId == null) : photos.Where(p => chosen.Contains(p.Id));
        var rows = await photos.OrderBy(p => p.Album).ThenBy(p => p.CreatedOn).ThenBy(p => p.Id).Take(MaxPhotos)
            .Select(p => new BookPhoto(p.Id, p.FileName, p.Width, p.Height, p.Caption)).ToListAsync(ct);
        bool Stored(BookPhoto photo)
        {
            using var file = storage.Open(tenantId, photo.File);
            return file != null;
        }
        return new BookPress(shop.BleedMm, shop.BindingMm, edition.CoverBleedMm, shop.PageMultiple, edition.IncludedPages, rows.Where(Stored).ToList());
    }

    private byte[]? Photo(Guid tenantId, string name)
    {
        using var file = storage.Open(tenantId, name);
        if (file == null) return null;
        using var bytes = new MemoryStream();
        file.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <param name="expected">The version the customer saw; any other book is refused.</param>
    private async Task<Result<(BookToPrint Book, string Version, BookDrawing Drawing)>> DrawAsync(Guid tenantId, Guid? designId,
        CardLanguage language, BookPress press, string? expected, CancellationToken ct)
    {
        static Result<(BookToPrint, string, BookDrawing)> No(params string[] why) => Result<(BookToPrint, string, BookDrawing)>.Fail(why.ToList());
        if (!Enum.IsDefined(language)) return No("Choose English or Hindi.");
        var made = await books.ToPrintAsync(tenantId, designId, language, press, ct);
        if (!made.Succeeded) return No([.. made.Messages]);
        if (!made.Data.HasEntries) return No(NoEntries);
        var version = BookPreviews.VersionOf(made.Data.Html);
        if (expected != null && expected != version) return No(LookAgain);
        if (previews.Find(tenantId, version) is not { } drawing)
        {
            var drawn = await renderer.DrawBookAsync(made.Data.Html, press, name => Photo(tenantId, name), ct);
            if (!drawn.Succeeded) return No([.. drawn.Messages]);
            previews.Keep(tenantId, version, drawing = drawn.Data);
        }
        return Result<(BookToPrint, string, BookDrawing)>.Success((made.Data, version, drawing));
    }

    /// <summary>One page of a book this wedding has just previewed.</summary>
    public byte[]? Page(Guid tenantId, string version, int number) =>
        previews.Find(tenantId, version)?.Pages.ElementAtOrDefault(number);

    public async Task<Result<BookQuoteDto>> QuoteAsync(Guid tenantId, BookQuoteRequest request, CancellationToken ct)
    {
        if ((await EditionsAsync(ct)).FirstOrDefault(e => e.Id == request.EditionId) is not { } edition) return Result<BookQuoteDto>.Fail(NotSold);
        if (previews.Find(tenantId, request.Version) is not { } book) return Result<BookQuoteDto>.Fail(LookAgain);
        var quote = BookQuotes.For(edition, book.OwnPages, request.Copies);
        return quote.Succeeded
            ? Result<BookQuoteDto>.Success(new BookQuoteDto(quote.Data, PrintOrderService.Today.AddDays(await PromiseAsync(ct))))
            : Result<BookQuoteDto>.Fail(quote.Messages);
    }

    // ───────────── Ordering ─────────────

    /// <summary>Locks the book the customer saw as an unpaid order and makes its payment page. Nothing in the request about money is believed.</summary>
    public async Task<Result<PlacedPrintOrder>> PlaceAsync(Guid tenantId, PlaceBookOrder request, CancellationToken ct)
    {
        if (request.RequestId == Guid.Empty || string.IsNullOrEmpty(request.Version))
            return Result<PlacedPrintOrder>.Fail("Something is missing in this order. Please try again.");
        if (await orders.RepeatedAsync(tenantId, request.RequestId, ct) is { } repeated) return await orders.PayAsync(tenantId, repeated, ct);

        if ((await EditionsAsync(ct)).FirstOrDefault(e => e.Id == request.EditionId) is not { } edition) return Result<PlacedPrintOrder>.Fail(NotSold);
        if (!request.Checked) return Result<PlacedPrintOrder>.Fail("Please check all names and amounts, and tick the box.");
        var (delivery, problems) = PrintOrderService.Check(request.Delivery);
        if (problems.Count > 0) return Result<PlacedPrintOrder>.Fail(problems);

        var press = await PressAsync(tenantId, edition, request.PhotoIds, ct);
        var drawn = await DrawAsync(tenantId, request.DesignId, request.Language, press, request.Version, ct);
        if (!drawn.Succeeded) return Result<PlacedPrintOrder>.Fail(drawn.Messages);
        var (book, _, drawing) = drawn.Data;
        var quoted = BookQuotes.For(edition, drawing.OwnPages, request.Copies);
        if (!quoted.Succeeded) return Result<PlacedPrintOrder>.Fail(quoted.Messages);
        var quote = quoted.Data;
        if (quote.TotalInr != request.ShownTotalInr) return Result<PlacedPrintOrder>.Fail("The price has changed. Please check the new total.");

        if (await orders.CloseUnpaidAsync(tenantId, PrintOrderKind.Book, request.RequestId, ct) is { } stop) return Result<PlacedPrintOrder>.Fail(stop);

        var plan = await StepDaysAsync(ct);
        var order = new PrintOrder
        {
            Id = Guid.NewGuid(), Kind = PrintOrderKind.Book, TenantId = tenantId, RequestId = request.RequestId, WeddingName = book.Wedding.Name,
            DesignId = book.Design.Id, DesignName = book.Design.Name, DesignVersion = book.Design.Version, Status = PrintOrderStatus.AwaitingPayment,
            EditionName = edition.NameEn, EditionNameHi = edition.NameHi, Pages = quote.Pages, PrintedPages = drawing.PrintedPages, IncludedPages = quote.IncludedPages,
            BookPriceInr = quote.PriceInr, ExtraPageInr = quote.ExtraPageInr, SubtotalInr = quote.SubtotalInr, DeliveryInr = quote.DeliveryInr,
            GstPercent = quote.GstPercent, PricesIncludeGst = quote.PricesIncludeGst, GstInr = quote.GstInr, TotalInr = quote.TotalInr,
            DeliveryDays = BookTracking.Days(plan)[^1], StepDays = plan, WeddingDate = DateOnly.FromDateTime(await LastFunctionAsync(tenantId, ct) ?? Today), CreatedOn = DateTime.UtcNow,
            Items =
            [
                new PrintOrderItem
                {
                    Id = Guid.NewGuid(), Language = request.Language, Quantity = quote.Copies, PricePerCardInr = quote.EachInr, AmountInr = quote.SubtotalInr,
                    Files =
                    [
                        new PrintOrderFile { Id = Guid.NewGuid(), Kind = PrintFileKind.BookInside, Content = drawing.Inside },
                        new PrintOrderFile { Id = Guid.NewGuid(), Kind = PrintFileKind.BookCover, Content = drawing.Cover },
                        new PrintOrderFile { Id = Guid.NewGuid(), Kind = PrintFileKind.BookPhoto, Content = drawing.Pages[0] },
                    ],
                },
            ],
        };
        delivery.CopyTo(order);
        await using (await db.LockWeddingAsync(tenantId, ct))
        {
            if (await orders.RepeatedAsync(tenantId, request.RequestId, ct) == null)
            {
                db.PrintOrders.Add(order);
                await db.SaveChangesAsync(ct);
            }
        }
        return await orders.PayAsync(tenantId, (await orders.RepeatedAsync(tenantId, request.RequestId, ct))!.Value, ct);
    }
}
