using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Api.Services.Addresses;
using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Features.Notifications;
using Byohar.Application.Features.PrintOrders;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Application.Interfaces.Payments;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.Printing;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Api.Services.PrintOrders;

/// <summary>
/// The owner buying printed cards. Every method takes the signed-in owner's wedding and only ever
/// reads or writes that wedding's orders.
/// </summary>
public partial class PrintOrderService
{
    /// <summary>Cards should arrive this long before the first function, or the customer is warned.</summary>
    private const int DaysToHandOut = 15;

    /// <summary>How long a payment page takes money. After that the order stays, and a new page is made.</summary>
    private static readonly TimeSpan PageLife = TimeSpan.FromHours(24);

    /// <summary>A page about to expire isn't worth opening.</summary>
    private static readonly TimeSpan PageMargin = TimeSpan.FromMinutes(5);

    private const string NotSold = "Printed cards aren't available right now.";
    private const string NoPayments = "Online payment isn't set up yet. Please contact Shagun support.";
    private const string NotFound = "Order not found.";
    private const string PaymentDown = "Couldn't reach the payment service. Your order is saved. Please try again.";

    private readonly ApplicationDbContext _db;
    private readonly IUnitOfWork _uow;
    private readonly IPrintPdfRenderer _renderer;
    private readonly IPaymentPages _pages;
    private readonly IInvitationLinks _links;
    private readonly ILogger<PrintOrderService> _logger;
    private readonly IDesignFiles _files;
    private readonly PrintPaymentService _payments;

    public PrintOrderService(ApplicationDbContext db, IUnitOfWork uow, IPrintPdfRenderer renderer, IPaymentPages pages,
        IInvitationLinks links, ILogger<PrintOrderService> logger, IDesignFiles files, PrintPaymentService payments)
    {
        _payments = payments;
        _files = files;
        _links = links;
        _db = db;
        _uow = uow;
        _renderer = renderer;
        _pages = pages;
        _logger = logger;
    }

    private static DateTime Now => DateTime.UtcNow;
    internal static DateOnly Today => DateOnly.FromDateTime(WeddingClock.TodayAsStoredDate);

    [GeneratedRegex(@"^[6-9]\d{9}$")]
    private static partial Regex IndianMobile();

    [GeneratedRegex(@"^[1-9]\d{5}$")]
    private static partial Regex PinCode();

    // ───────────── What's on sale ─────────────

    private sealed record Shop(PrintSettings Settings, List<PrintPrice> Prices, TenantEntity Wedding, InvitationTemplate Design)
    {
        public List<PrintFinishDto> Finishes => Enum.GetValues<PrintFinish>()
            .Select(f => new PrintFinishDto(f, PrintQuotes.Levels(Settings, Prices, f)
                .Select(l => new PrintLevelDto(l.QuantityFrom, l.PricePerCardInr)).ToList()))
            .Where(f => f.Levels.Count > 0).ToList();
    }

    /// <summary>Null when selling is off, nothing has a price, or the chosen design can't be printed.</summary>
    private async Task<Shop?> ShopAsync(Guid tenantId, CancellationToken ct)
    {
        var settings = await _db.PrintSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (settings is not { SellingOn: true }) return null;
        var wedding = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (wedding == null) return null;
        var design = await InvitationComposer.DesignFor(_uow, wedding.InvitationTemplateId, ct);
        if (design == null || string.IsNullOrWhiteSpace(design.PrintHtml)) return null;
        var shop = new Shop(settings, await _db.PrintPrices.AsNoTracking().ToListAsync(ct), wedding, design);
        return shop.Finishes.Count > 0 ? shop : null;
    }

    private Task<List<Event>> EventsAsync(Guid tenantId, CancellationToken ct) =>
        _db.Events.Where(e => e.TenantId == tenantId && e.IsActive).ToListAsync(ct);

    public async Task<PrintOffer> OfferAsync(Guid tenantId, CancellationToken ct)
    {
        var orders = await _db.PrintOrders.CountAsync(o => o.TenantId == tenantId && o.Status != PrintOrderStatus.Cancelled, ct);
        return await ShopAsync(tenantId, ct) is { } shop
            ? new PrintOffer(true, shop.Finishes.Min(f => f.Levels.Min(l => l.PricePerCardInr)), shop.Settings.MinQuantity, orders)
            : new PrintOffer(false, 0, 0, orders);
    }

    public async Task<Result<PrintStart>> StartAsync(Guid tenantId, Guid userId, CancellationToken ct)
    {
        if (await ShopAsync(tenantId, ct) is not { } shop) return Result<PrintStart>.Fail(NotSold);
        var texts = await CardTexts.LoadAsync(_uow, ct);
        var events = await EventsAsync(tenantId, ct);
        async Task<PrintCardDetails> Filled(CardLanguage language) => PrintCardDetails.From(shop.Wedding, events, language, texts, Today,
            await CardTopChoice.Of(shop.Wedding).HeadAsync(_uow, language, texts, ct));

        return Result<PrintStart>.Success(new PrintStart(shop.Design.Id, shop.Design.Version, shop.Design.Name, shop.Wedding.CardLanguage,
            shop.Settings.MinQuantity, shop.Settings.QuantityStep, PrintCardDetails.MaxFunctions, shop.Finishes,
            await Filled(CardLanguage.English), await Filled(CardLanguage.Hindi), await DeliveryAsync(tenantId, userId, ct),
            await CardTopOptions.LoadAsync(_uow, _links, shop.Wedding, shop.Design, texts, ct)));
    }

    /// <summary>The last address they used, else the account's name and number.</summary>
    internal async Task<PrintDelivery> DeliveryAsync(Guid tenantId, Guid userId, CancellationToken ct)
    {
        var last = await _db.PrintOrders.AsNoTracking().Where(o => o.TenantId == tenantId).OrderByDescending(o => o.CreatedOn)
            .Select(o => new PrintDelivery(o.DeliveryName, o.DeliveryMobile, o.DeliveryAddress, o.DeliveryPin, o.DeliveryHouse, o.DeliveryArea,
                o.DeliveryLandmark, o.DeliveryCity, o.DeliveryState)).FirstOrDefaultAsync(ct);
        if (last == null)
        {
            var user = await _db.Users.AsNoTracking().Where(u => u.Id == userId)
                .Select(u => new { u.FirstName, u.LastName, u.PhoneNumber }).FirstOrDefaultAsync(ct);
            last = new PrintDelivery(TextTidy.LineOrNull($"{user?.FirstName} {user?.LastName}"), Mobile(user?.PhoneNumber), null, null);
        }
        return last;
    }

    /// <summary>
    /// Checks the card's chosen top and returns the symbol's markup. Fills in what an older app doesn't send.
    /// </summary>
    private async Task<(string? Symbol, string? Problem)> TopAsync(Shop shop, PrintCardDetails details, CardLanguage language, CardTexts texts,
        CancellationToken ct)
    {
        details.SymbolName = null;
        if (details.Top == null && shop.Wedding.CardTop != null)
        {
            details.Top = shop.Wedding.CardTop;
            details.SymbolId = shop.Wedding.CardSymbolId;
            details.Line = (await CardTopChoice.Of(shop.Wedding).HeadAsync(_uow, language, texts, ct))!.Line;
        }
        if (details.Top is not { } top) return (null, null);
        if (await CardTopChoice.ProblemAsync(_uow, top, details.SymbolId, shop.Wedding, shop.Design, ct) is { } problem) return (null, problem);
        if (top != CardTop.Symbol) return (null, null);
        var symbol = await _db.CardSymbols.AsNoTracking().FirstAsync(s => s.Id == details.SymbolId, ct);
        details.SymbolName = language == CardLanguage.Hindi ? symbol.NameHi : symbol.NameEn;
        return (CardHead.Of(symbol, language).Symbol, null);
    }

    // ───────────── Preview and price ─────────────

    public async Task<Result<PrintPreview>> PreviewAsync(Guid tenantId, PrintPreviewRequest request, CancellationToken ct)
    {
        if (await ShopAsync(tenantId, ct) is not { } shop) return Result<PrintPreview>.Fail(NotSold);
        if (request.Details == null || !Enum.IsDefined(request.Language)) return Result<PrintPreview>.Fail("Choose English or Hindi.");
        var details = request.Details.Tidy();
        if (details.Problems(Today) is { Count: > 0 } problems) return Result<PrintPreview>.Fail(problems);

        var texts = await CardTexts.LoadAsync(_uow, ct);
        var (symbol, topProblem) = await TopAsync(shop, details, request.Language, texts, ct);
        if (topProblem != null) return Result<PrintPreview>.Fail(topProblem);
        var pages = await _renderer.PicturesAsync(Page(shop.Design, details, symbol, request.Language, texts, PrintFileKind.Card), ct);
        return pages.Succeeded ? Result<PrintPreview>.Success(new PrintPreview(pages.Data)) : Result<PrintPreview>.Fail(NotDrawn(shop.Design, pages.Messages));
    }

    /// <summary>The customer can shorten a card that is too full; anything else is for us to fix.</summary>
    private string NotDrawn(InvitationTemplate design, List<string> reasons)
    {
        if (reasons.Contains(PrintCardDocument.TooLongMessage)) return "There is too much text for one card. Print fewer functions or make the text shorter.";
        _logger.LogError("Design {Design} could not be printed for a customer: {Reasons}", design.Id, string.Join(" ", reasons));
        return "Couldn't make your card. Please try again, or contact Shagun support.";
    }

    private string Page(InvitationTemplate design, PrintCardDetails details, string? symbol, CardLanguage language, CardTexts texts, PrintFileKind kind)
    {
        var look = kind switch { PrintFileKind.Colour => "nofoil", PrintFileKind.Foil => "foilonly", _ => null };
        return PrintCardDocument.Page(design.PrintHtml!, design.PrintCss ?? "", details.ToModel(language, texts, symbol),
            _renderer.FontBaseUrl, preview: false, bodyClass: string.Join(' ', new[] { look, details.GuestLine ? null : PrintCardDocument.NoGuestLine }.Where(c => c != null)),
            look: DesignTheme.Read(design.Theme)?.Print, files: DesignFiles.Embedded(_files));
    }

    public async Task<Result<PrintQuoteDto>> QuoteAsync(Guid tenantId, PrintQuoteRequest request, CancellationToken ct)
    {
        if (await ShopAsync(tenantId, ct) is not { } shop) return Result<PrintQuoteDto>.Fail(NotSold);
        var quote = PrintQuotes.For(shop.Settings, shop.Prices, request.Finish, request.Quantities ?? []);
        if (!quote.Succeeded) return Result<PrintQuoteDto>.Fail(quote.Messages);
        var expected = Today.AddDays(shop.Settings.DeliveryDays);
        return Result<PrintQuoteDto>.Success(new PrintQuoteDto(quote.Data, expected,
            request.FirstDate is { } first && expected.AddDays(DaysToHandOut) > first));
    }

    // ───────────── Ordering ─────────────

    /// <summary>
    /// Locks a copy of everything (details, prices, PDFs) as an unpaid order and makes its payment page.
    /// Nothing in the request about money is believed.
    /// </summary>
    public async Task<Result<PlacedPrintOrder>> PlaceAsync(Guid tenantId, PlacePrintOrder request, CancellationToken ct)
    {
        if (request.RequestId == Guid.Empty) return Result<PlacedPrintOrder>.Fail("Something is missing in this order. Please try again.");
        if (await RepeatedAsync(tenantId, request.RequestId, ct) is { } repeated) return await PayAsync(tenantId, repeated, ct);

        if (await ShopAsync(tenantId, ct) is not { } shop) return Result<PlacedPrintOrder>.Fail(NotSold);
        if (!_pages.IsConfigured) return Result<PlacedPrintOrder>.Fail(NoPayments);
        if (shop.Design.Id != request.DesignId || request.DesignVersion is { } seen && seen != shop.Design.Version)
            return Result<PlacedPrintOrder>.Fail("Your card design has changed. Please check the preview again.");
        if (!request.DetailsChecked || !request.NoCancelAccepted) return Result<PlacedPrintOrder>.Fail("Please tick both boxes first.");

        var items = request.Items ?? [];
        if (items.Count is 0 or > 2 || items.Any(i => i.Details == null || !Enum.IsDefined(i.Language))
            || items.DistinctBy(i => i.Language).Count() != items.Count)
            return Result<PlacedPrintOrder>.Fail("Choose English or Hindi.");
        var problems = items.SelectMany(i => i.Details.Tidy().Problems(Today)).Distinct().ToList();
        var (delivery, deliveryProblems) = Check(request.Delivery);
        problems.AddRange(deliveryProblems);
        if (problems.Count > 0) return Result<PlacedPrintOrder>.Fail(problems);

        var quoted = PrintQuotes.For(shop.Settings, shop.Prices, request.Finish, items.Select(i => i.Quantity).ToList());
        if (!quoted.Succeeded) return Result<PlacedPrintOrder>.Fail(quoted.Messages);
        var quote = quoted.Data;
        if (quote.TotalInr != request.ShownTotalInr)
            return Result<PlacedPrintOrder>.Fail("The price has changed. Please check the new total.");

        var texts = await CardTexts.LoadAsync(_uow, ct);
        var symbols = new Dictionary<CardLanguage, string?>();
        foreach (var item in items)
        {
            var (symbol, topProblem) = await TopAsync(shop, item.Details, item.Language, texts, ct);
            if (topProblem != null) return Result<PlacedPrintOrder>.Fail(topProblem);
            symbols[item.Language] = symbol;
        }
        PrintFileKind[] kinds = request.Finish == PrintFinish.GoldFoil
            ? [PrintFileKind.Card, PrintFileKind.Colour, PrintFileKind.Foil]
            : [PrintFileKind.Card];
        // The renderer decides how many run at once.
        var made = await Task.WhenAll(items.SelectMany(i => kinds.Select(async kind =>
            (i.Language, kind, Pdf: await _renderer.RenderAsync(Page(shop.Design, i.Details, symbols[i.Language], i.Language, texts, kind), ct)))));
        if (made.FirstOrDefault(m => !m.Pdf.Succeeded).Pdf is { } failed) return Result<PlacedPrintOrder>.Fail(NotDrawn(shop.Design, failed.Messages));

        if (await CloseUnpaidAsync(tenantId, PrintOrderKind.Cards, request.RequestId, ct) is { } stop) return Result<PlacedPrintOrder>.Fail(stop);

        var order = new PrintOrder
        {
            Id = Guid.NewGuid(), TenantId = tenantId, RequestId = request.RequestId, WeddingName = shop.Wedding.Name,
            DesignId = shop.Design.Id, DesignName = shop.Design.Name, DesignVersion = shop.Design.Version, Finish = request.Finish, Status = PrintOrderStatus.AwaitingPayment,
            SubtotalInr = quote.SubtotalInr, DeliveryInr = quote.DeliveryInr, GstPercent = quote.GstPercent,
            PricesIncludeGst = quote.PricesIncludeGst, GstInr = quote.GstInr, TotalInr = quote.TotalInr,
            DeliveryDays = shop.Settings.DeliveryDays, WeddingDate = items[0].Details.MainDate!.Value, CreatedOn = Now,
            Items = items.Select((item, n) => new PrintOrderItem
            {
                Id = Guid.NewGuid(), Language = item.Language, Quantity = item.Quantity,
                PricePerCardInr = quote.Lines[n].PricePerCardInr, AmountInr = quote.Lines[n].AmountInr,
                DetailsJson = JsonSerializer.Serialize(item.Details, JsonSerializerOptions.Web), SymbolId = item.Details.SymbolId,
                Files = made.Where(m => m.Language == item.Language)
                    .Select(m => new PrintOrderFile { Id = Guid.NewGuid(), Kind = m.kind, Content = m.Pdf.Data }).ToList(),
            }).ToList(),
        };
        delivery.CopyTo(order);

        await using (await _db.LockWeddingAsync(tenantId, ct))
        {
            if (await RepeatedAsync(tenantId, request.RequestId, ct) == null)
            {
                _db.PrintOrders.Add(order);
                if (request.UpdateWedding) await UpdateWeddingAsync(tenantId, items, texts, ct);
                await _db.SaveChangesAsync(ct);
            }
        }
        return await PayAsync(tenantId, (await RepeatedAsync(tenantId, request.RequestId, ct))!.Value, ct);
    }

    internal async Task<Guid?> RepeatedAsync(Guid tenantId, Guid requestId, CancellationToken ct) =>
        await _db.PrintOrders.Where(o => o.TenantId == tenantId && o.RequestId == requestId).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(ct);

    /// <summary>
    /// The customer went back and changed something after an unpaid order. The old payment page must stop
    /// working first, or they could pay for both. Returns why the new order can't go on, or null.
    /// </summary>
    internal async Task<string?> CloseUnpaidAsync(Guid tenantId, PrintOrderKind kind, Guid newRequestId, CancellationToken ct)
    {
        var unpaid = await _db.PrintOrders.Include(o => o.Payments)
            .Where(o => o.TenantId == tenantId && o.Kind == kind && o.Status == PrintOrderStatus.AwaitingPayment && o.RequestId != newRequestId).ToListAsync(ct);
        foreach (var order in unpaid)
        {
            foreach (var page in order.Payments.Where(p => p.ExpiresOn > Now))
            {
                if (await _pages.CloseAsync(page.LinkId, ct)) continue;
                if (await _pages.StateAsync(page.LinkId, ct) != PaymentPageState.Paid) return "Couldn't reach the payment service. Please try again.";
                await _payments.CheckAsync(order.Id, ct);
                return $"Order {order.Number} is already paid. Please look at it in \"My orders\" first.";
            }
            // Not a plain save: a payment message may be marking it as paid right now, and that must win.
            await _db.PrintOrders.Where(o => o.Id == order.Id && o.Status == PrintOrderStatus.AwaitingPayment)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, PrintOrderStatus.Cancelled), ct);
            _db.Entry(order).State = EntityState.Detached;
        }
        return null;
    }

    private async Task UpdateWeddingAsync(Guid tenantId, List<PlacePrintItem> items, CardTexts texts, CancellationToken ct)
    {
        var wedding = await _db.Tenants.FirstAsync(t => t.Id == tenantId, ct);
        var events = await EventsAsync(tenantId, ct);
        // Both "before" copies first: applying one language changes shared fields such as the date.
        var before = items.Select(i => PrintCardDetails.From(wedding, events, i.Language, texts, Today).Tidy()).ToList();
        for (var n = 0; n < items.Count; n++) items[n].Details.ApplyTo(wedding, events, before[n], items[n].Language);
    }

    private static string? Mobile(string? typed)
    {
        var digits = new string((typed ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.Length > 10 && (digits.StartsWith("91") || digits.StartsWith('0'))) digits = digits[^10..];
        return IndianMobile().IsMatch(digits) ? digits : null;
    }

    internal static (PrintDelivery Delivery, List<string> Problems) Check(PrintDelivery? typed)
    {
        var tidy = new PrintDelivery(TextTidy.LineOrNull(typed?.Name), Mobile(typed?.Mobile), TextTidy.LineOrNull(typed?.Address),
            TextTidy.LineOrNull(typed?.Pin)?.Replace(" ", ""));
        var errors = new List<string>();
        if (tidy.Name == null || tidy.Name.Length > 100) errors.Add("Enter the name for delivery.");
        if (tidy.Mobile == null) errors.Add("Enter a 10-digit Indian mobile number for delivery.");
        // An app with one address box sends none of the parts.
        if (new[] { typed?.House, typed?.Area, typed?.City, typed?.State }.All(p => p == null))
        {
            if (tidy.Address == null || tidy.Address.Length is < 10 or > 500) errors.Add("Enter the full delivery address.");
        }
        else
        {
            tidy = tidy with
            {
                House = TextTidy.LineOrNull(typed!.House), Area = TextTidy.LineOrNull(typed.Area), Landmark = TextTidy.LineOrNull(typed.Landmark),
                City = TextTidy.LineOrNull(typed.City), State = IndianStates.Find(typed.State),
            };
            if (tidy.House == null || tidy.House.Length > 100) errors.Add("Enter the house or flat number.");
            if (tidy.Area == null || tidy.Area.Length > 180) errors.Add("Enter the street or area.");
            if (tidy.Landmark?.Length > 80) errors.Add("The landmark is too long (80 characters max).");
            if (tidy.City == null || tidy.City.Length > 80) errors.Add("Enter the city or village.");
            if (tidy.State == null) errors.Add("Choose the state.");
            tidy = tidy with { Address = string.Join(", ", new[] { tidy.House, tidy.Area, tidy.Landmark, tidy.City, tidy.State }.Where(p => p != null)) };
        }
        if (!PinCode().IsMatch(tidy.Pin ?? "")) errors.Add("Enter a 6-digit PIN code.");
        return (tidy, errors);
    }

    // ───────────── Paying ─────────────

    /// <summary>The order's payment page: the last one while it works, else a new one for the same locked amount.</summary>
    public async Task<Result<PlacedPrintOrder>> PayAsync(Guid tenantId, Guid orderId, CancellationToken ct)
    {
        await using var _ = await _db.LockWeddingAsync(tenantId, ct);
        var order = await Orders(tenantId).Include(o => o.Payments).AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order == null) return Result<PlacedPrintOrder>.Fail(NotFound);
        var shown = PrintOrderDto.From(order);
        if (order.Status == PrintOrderStatus.Cancelled) return Result<PlacedPrintOrder>.Fail("This order was replaced by a newer one.");
        if (order.Status != PrintOrderStatus.AwaitingPayment) return Result<PlacedPrintOrder>.Success(new PlacedPrintOrder(shown, null));
        if (!_pages.IsConfigured) return Result<PlacedPrintOrder>.Fail(NoPayments);

        var last = order.Payments.MaxBy(p => p.CreatedOn);
        if (last != null && last.ExpiresOn > Now + PageMargin)
            return Result<PlacedPrintOrder>.Success(new PlacedPrintOrder(shown, last.Url));
        // Paid just before it expired, with the message still on its way: don't ask for the money twice.
        if (last != null)
            switch (await _pages.StateAsync(last.LinkId, ct))
            {
                case null: return Result<PlacedPrintOrder>.Success(new PlacedPrintOrder(shown, null), PaymentDown);
                case PaymentPageState.Paid:
                    await _payments.CheckAsync(orderId, ct);
                    if (await Orders(tenantId).AsNoTracking().FirstAsync(o => o.Id == orderId, ct) is { Status: >= PrintOrderStatus.Paid } paid)
                        return Result<PlacedPrintOrder>.Success(new PlacedPrintOrder(PrintOrderDto.From(paid), null));
                    return Result<PlacedPrintOrder>.Success(new PlacedPrintOrder(shown, null), "Your payment is being confirmed. Please check again in a few minutes.");
                case PaymentPageState.Open when !await _pages.CloseAsync(last.LinkId, ct):
                    return Result<PlacedPrintOrder>.Success(new PlacedPrintOrder(shown, null), PaymentDown);
            }

        var payment = new PrintPayment
        {
            Id = Guid.NewGuid(), OrderId = order.Id, AmountPaise = (long)(order.TotalInr * 100), CreatedOn = Now, ExpiresOn = Now + PageLife,
        };
        var page = await _pages.CreateAsync(payment.Id, payment.AmountPaise, $"{(order.Kind == PrintOrderKind.Book ? "Printed Shagun book" : "Printed wedding cards")}, order {order.Number}",
            order.DeliveryName, order.DeliveryMobile, payment.ExpiresOn, ct);
        if (page == null) return Result<PlacedPrintOrder>.Success(new PlacedPrintOrder(shown, null), PaymentDown);
        payment.LinkId = page.Id;
        payment.Url = page.Url;
        _db.PrintPayments.Add(payment);
        await _db.SaveChangesAsync(ct);
        return Result<PlacedPrintOrder>.Success(new PlacedPrintOrder(shown, page.Url));
    }

    // ───────────── Orders ─────────────

    private IQueryable<PrintOrder> Orders(Guid tenantId) => _db.PrintOrders.Include(o => o.Items).Include(o => o.Events).Include(o => o.Problems).AsSplitQuery().Where(o => o.TenantId == tenantId);

    public async Task<List<PrintOrderDto>> ListAsync(Guid tenantId, CancellationToken ct) =>
        (await Orders(tenantId).AsNoTracking().Where(o => o.Status != PrintOrderStatus.Cancelled || o.PaidOn != null)
            .OrderByDescending(o => o.CreatedOn).ToListAsync(ct)).Select(PrintOrderDto.From).ToList();

    public async Task<Result<PrintOrderDto>> GetAsync(Guid tenantId, Guid orderId, CancellationToken ct)
    {
        if (await _db.PrintOrders.AnyAsync(o => o.Id == orderId && o.TenantId == tenantId && o.Status == PrintOrderStatus.AwaitingPayment, ct))
            await _payments.CheckAsync(orderId, ct);
        return await Orders(tenantId).AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct) is { } order
            ? Result<PrintOrderDto>.Success(PrintOrderDto.From(order))
            : Result<PrintOrderDto>.Fail(NotFound);
    }

    /// <summary>The owner's locked card, once it's paid for. Null for anyone else's order.</summary>
    public async Task<PrintPdf?> PdfAsync(Guid tenantId, Guid orderId, Guid itemId, CancellationToken ct)
    {
        var order = await Orders(tenantId).AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && o.Status >= PrintOrderStatus.Paid, ct);
        return order?.Items.FirstOrDefault(i => i.Id == itemId) is { } item
            ? await FileAsync(_db, order, item, order.Kind != PrintOrderKind.Book ? PrintFileKind.Card
                : order.PrintedPages > 0 ? PrintFileKind.BookInside : PrintFileKind.Book, ct) : null;
    }

    /// <summary>The front cover of an ordered book. Null for cards and for orders made before pictures were kept.</summary>
    public async Task<byte[]?> PhotoAsync(Guid tenantId, Guid orderId, CancellationToken ct) =>
        await _db.PrintOrders.Where(o => o.Id == orderId && o.TenantId == tenantId).SelectMany(o => o.Items).SelectMany(i => i.Files)
            .Where(f => f.Kind == PrintFileKind.BookPhoto).Select(f => f.Content).FirstOrDefaultAsync(ct);

    /// <summary>The payment receipt. Null for anyone else's order, or one that isn't paid.</summary>
    public async Task<Result<PrintPdf>?> ReceiptAsync(Guid tenantId, Guid orderId, bool hindi, CancellationToken ct)
    {
        var order = await _db.PrintOrders.AsNoTracking().Include(o => o.Items).Include(o => o.Payments)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.TenantId == tenantId && o.PaidOn != null, ct);
        if (order == null) return null;
        var made = await _renderer.RenderBookAsync(OrderReceipt.Html(order, order.Payments.FirstOrDefault(p => p.PaidOn != null)?.PaymentId, hindi), ct);
        if (made.Succeeded) return Result<PrintPdf>.Success(new PrintPdf(made.Data, $"{order.Number}-receipt.pdf"));
        _logger.LogError("No receipt for order {Order}: {Why}", order.Number, string.Join(" ", made.Messages));
        return Result<PrintPdf>.Fail("Couldn't make the receipt. Please try again.");
    }

    internal static async Task<PrintPdf?> FileAsync(ApplicationDbContext db, PrintOrder order, PrintOrderItem item, PrintFileKind kind, CancellationToken ct) =>
        await db.PrintOrderFiles.AsNoTracking().Where(f => f.ItemId == item.Id && f.Kind == kind).Select(f => f.Content).FirstOrDefaultAsync(ct) is { } pdf
            ? new PrintPdf(pdf, FileName(order, item, kind))
            : null;

    /// <summary>"SH10001-Hindi-100-foil.pdf", "SH10002-Hindi-1-inside.pdf".</summary>
    internal static string FileName(PrintOrder order, PrintOrderItem item, PrintFileKind kind) =>
        $"{order.Number}-{item.Language}-{item.Quantity}{kind switch
        {
            PrintFileKind.Card => "", PrintFileKind.BookInside => "-inside", PrintFileKind.BookCover => "-cover", _ => "-" + kind.ToString().ToLowerInvariant(),
        }}.pdf";
}
