using System.Net;
using System.Reflection;
using System.Text;
using Byohar.Api.Services.Payments;
using Byohar.Api.Services.PrintOrders;
using Byohar.Api.Services.ShagunBook;
using Byohar.Application.Features.PrintOrders;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.Billing;
using Byohar.Application.Interfaces.Common;
using Byohar.Application.Interfaces.Email;
using Byohar.Application.Interfaces.Gallery;
using Byohar.Application.Interfaces.Invitations;
using Byohar.Application.Interfaces.Payments;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.Printing;
using Byohar.Application.Interfaces.User;
using Byohar.Application.Models.Email;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Gallery;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Domain.Entities.Shagun;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Infrastructure.Repositories;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Byohar.Tests;

/// <summary>The price of a printed book.</summary>
public class BookQuoteTests
{
    private static BookEdition Premium(bool gstInside = true, decimal delivery = 0) => new()
    {
        NameEn = "Premium", NameHi = "प्रीमियम", PriceInr = 1999, IncludedPages = 40, ExtraPageInr = 15, DeliveryInr = delivery, DeliveryDays = 10,
        GstPercent = 18, PricesIncludeGst = gstInside, IsActive = true,
    };

    [Theory]
    [InlineData(46, 1, 2089)] // the example: ₹1,999 + 6 × ₹15
    [InlineData(40, 1, 1999)]
    [InlineData(5, 1, 1999)]
    [InlineData(46, 3, 6267)]
    public void ExtraPagesAndCopies(int pages, int copies, decimal total) => Assert.Equal(total, BookQuotes.For(Premium(), pages, copies).Data.TotalInr);

    [Fact]
    public void DeliveryOnceAndGst()
    {
        Assert.Equal((4098m, 625.12m), Of(BookQuotes.For(Premium(delivery: 100), 40, 2).Data));
        Assert.Equal((2358.82m, 359.82m), Of(BookQuotes.For(Premium(gstInside: false), 40, 1).Data));
        static (decimal, decimal) Of(BookQuote q) => (q.TotalInr, q.GstInr);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(51)]
    public void OddCopiesAreRefused(int copies) => Assert.False(BookQuotes.For(Premium(), 40, copies).Succeeded);

    [Fact]
    public void WrongPricesCannotBeSaved()
    {
        var shop = new BookShop { SellingOn = true };
        Assert.Empty(BookQuotes.Problems(shop, [Premium()]));
        var free = Premium();
        free.PriceInr = 0;
        var off = Premium();
        off.IsActive = false;
        var (one, two) = (Premium(), Premium());
        one.SelectedFirst = two.SelectedFirst = true;
        Assert.NotEmpty(BookQuotes.Problems(shop, [free]));
        Assert.NotEmpty(BookQuotes.Problems(shop, [off]));
        Assert.NotEmpty(BookQuotes.Problems(shop, [one, two]));
    }
}

/// <summary>A real database on this PC, made for these tests and removed after them.</summary>
public sealed class BookDb : IAsyncLifetime
{
    private readonly string _name = $"ByoharTest_{Guid.NewGuid():N}";
    public ServiceProvider Services { get; private set; } = null!;
    public FakePayments Payments { get; } = new();
    public FakeRenderer Renderer { get; private set; } = null!;

    public sealed class FakePayments : IPaymentPages
    {
        public Dictionary<string, (long Paise, PaymentPageState State)> Pages { get; } = [];
        public DateTime? PaidOn { get; set; }
        public bool IsConfigured => true;
        public Task<PaymentPage?> CreateAsync(Guid reference, long amountPaise, string description, string name, string mobile, DateTime expiresOn, CancellationToken ct)
        {
            var id = $"plink_{reference:N}";
            lock (Pages) Pages[id] = (amountPaise, PaymentPageState.Open);
            return Task.FromResult<PaymentPage?>(new PaymentPage(id, $"https://rzp.io/{id}"));
        }
        public Task<PaymentPageState?> StateAsync(string pageId, CancellationToken ct) => Task.FromResult<PaymentPageState?>(Pages[pageId].State);
        public Task<ReceivedPayment?> PaidAsync(string pageId, CancellationToken ct) => Task.FromResult(
            Pages[pageId].State == PaymentPageState.Paid ? new ReceivedPayment(pageId, "pay_" + pageId, Pages[pageId].Paise, "INR", PaidOn) : null);
        public Task<bool> CloseAsync(string pageId, CancellationToken ct)
        {
            if (Pages[pageId].State == PaymentPageState.Open) Pages[pageId] = Pages[pageId] with { State = PaymentPageState.Closed };
            return Task.FromResult(Pages[pageId].State == PaymentPageState.Closed);
        }
        public bool IsGenuine(byte[] body, string? signature) => false;
        public ReceivedPayment? Read(byte[] body) => null;
        public void Pay(string url) => Pages[url.Split('/')[^1]] = Pages[url.Split('/')[^1]] with { State = PaymentPageState.Paid };
    }

    /// <summary>Every photo is there except "gone.jpg".</summary>
    public class FakePhotos : GoogleDb.Quiet
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m!.Name switch
            {
                nameof(IPhotoStorage.Open) => args![1] is "gone.jpg" ? null : new MemoryStream([1]),
                // Anything longer than one byte is a picture.
                nameof(IPhotoStorage.SaveAsync) => Task.FromResult(((Stream)args![1]!).Length > 1 ? new StoredPhoto($"{Guid.NewGuid():N}.jpg", "t.jpg", 1, 1) : null),
                _ => base.Invoke(m, args),
            };
    }

    /// <summary>Draws 50 pages: 46 with shagun, 2 more and two covers.</summary>
    public class FakeRenderer : GoogleDb.Quiet
    {
        public int Drawn;
        public BookPress Press = null!;
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            if (m!.Name == nameof(IPrintPdfRenderer.RenderBookAsync)) return Task.FromResult(Result<byte[]>.Success(Encoding.UTF8.GetBytes((string)args![0]!)));
            if (m!.Name != nameof(IPrintPdfRenderer.DrawBookAsync)) return base.Invoke(m, args);
            Interlocked.Increment(ref Drawn);
            Press = (BookPress)args![1]!;
            return Task.FromResult(Result<BookDrawing>.Success(new BookDrawing("%PDF inside"u8.ToArray(), "%PDF cover"u8.ToArray(),
                Enumerable.Range(0, 50).Select(n => new[] { (byte)n }).ToList(), 46, 48, Math.Min(4, Press.Photos.Count), 4)));
        }
    }

    /// <summary>The database writes a wedding's entries only for its signed-in owner.</summary>
    public void SignIn(Guid wedding) => Services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
    {
        Items = { ["TenantId"] = wedding },
    };

    private static T Nothing<T>() where T : class => DispatchProxy.Create<T, GoogleDb.Quiet>();

    public async Task InitializeAsync()
    {
        var s = new ServiceCollection();
        s.AddLogging().AddDataProtection();
        s.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()).AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        s.AddSingleton(Nothing<ICurrentUserService>()).AddSingleton(Nothing<IDateTimeService>()).AddSingleton(Nothing<ITenantCache>());
        s.AddDbContext<ApplicationDbContext>(o => o.UseSqlServer(
            $@"Server=(localdb)\MSSQLLocalDB;Database={_name};Trusted_Connection=True;Encrypt=False"));
        var renderer = DispatchProxy.Create<IPrintPdfRenderer, FakeRenderer>();
        Renderer = (FakeRenderer)(object)renderer;
        s.AddSingleton(DispatchProxy.Create<IPhotoStorage, FakePhotos>());
        s.AddSingleton(renderer).AddSingleton<IPaymentPages>(Payments).AddSingleton<BookPreviews>();
        s.AddSingleton(Nothing<IWeddingFeatures>()).AddSingleton(Nothing<IEmailSender>()).AddSingleton(Options.Create(new EmailSettings()));
        s.AddScoped<IUnitOfWork>(p => new UnitOfWork(p.GetRequiredService<ApplicationDbContext>(), p.GetRequiredService<IHttpContextAccessor>()));
        s.AddSingleton(_ => Nothing<Byohar.Application.Interfaces.Messaging.IInvitationLinks>());
        s.AddSingleton(_ => Nothing<Byohar.Application.Features.Invitations.Themes.IDesignFiles>());
        s.AddScoped<ShagunBookService>().AddScoped<PrintPaymentService>().AddScoped<PrintOrderService>().AddScoped<BookOrderService>().AddScoped<BookAdminService>();
        s.AddScoped<PrintAdminService>().AddScoped<BookTrackingService>().AddScoped<OrderProblemService>().AddSingleton<IBookCourier, ManualCourier>();
        Services = s.BuildServiceProvider();
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.InvitationTemplates.Add(new InvitationTemplate
        {
            Id = Guid.NewGuid(), Name = "Royal", Kind = DesignKind.ShagunBook, IsActive = true, IsDefault = true, AccentColor = "#6E1423",
            Html = "<section class=\"sheet\">{{wedding.name}} {{totals.cash}}</section>", Css = "", CompiledScript = "",
        });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using (var scope = Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync();
        await Services.DisposeAsync();
    }
}

public class BookOrderTests(BookDb fixture) : IClassFixture<BookDb>
{
    private static readonly Guid Premium = new("7c1d0000-0000-4000-8000-000000000102");
    private static readonly PrintDelivery Home = new("Asha", "9876543210", "12 MG Road, Noida", "110001");

    private async Task<T> Run<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> Books<T>(Func<BookOrderService, Task<T>> action) => Run(s => action(s.GetRequiredService<BookOrderService>()));
    private Task<T> Orders<T>(Func<PrintOrderService, Task<T>> action) => Run(s => action(s.GetRequiredService<PrintOrderService>()));
    private Task<T> Db<T>(Func<ApplicationDbContext, Task<T>> action) => Run(s => action(s.GetRequiredService<ApplicationDbContext>()));

    private Task<Guid> Wedding(int entries = 1, int functionInDays = -3) => Db(async db =>
    {
        var wedding = new Tenant { Id = Guid.NewGuid(), Name = $"Asha & Ravi {Guid.NewGuid():N}" };
        var function = new Event { Id = Guid.NewGuid(), TenantId = wedding.Id, Title = "Shaadi", Date = DateTime.UtcNow.Date.AddDays(functionInDays), IsActive = true };
        db.Add(wedding);
        await db.SaveChangesAsync();
        fixture.SignIn(wedding.Id);
        db.Add(function);
        await db.SaveChangesAsync();
        for (var i = 0; i < entries; i++) await AddShagun(db, wedding.Id, function.Id);
        return wedding.Id;
    });

    private static async Task<int> AddShagun(ApplicationDbContext db, Guid wedding, Guid function)
    {
        var guest = new Guest { Id = Guid.NewGuid(), TenantId = wedding, FirstName = "Guest", LastName = "One", MobileNumber = $"9{Random.Shared.Next(100000000, 999999999)}", EventId = function };
        db.AddRange(guest, new ShagunEntry { Id = Guid.NewGuid(), TenantId = wedding, GuestId = guest.Id, ReceiptEventId = function, CashAmount = 501 });
        return await db.SaveChangesAsync();
    }

    private async Task<string> Preview(Guid wedding, CardLanguage language = CardLanguage.English)
    {
        var seen = await Books(b => b.PreviewAsync(wedding, new BookPreviewRequest(null, language), default));
        Assert.True(seen.Succeeded, string.Join(" ", seen.Messages ?? []));
        Assert.Equal((50, 46, 48, 2089m), (seen.Data.Pictures, seen.Data.Pages, seen.Data.PrintedPages, seen.Data.Prices[Premium].TotalInr));
        return seen.Data.Version;
    }

    private static PlaceBookOrder Order(string version, decimal shown = 2089, int copies = 1, Guid? request = null, bool ticked = true) =>
        new(request ?? Guid.NewGuid(), Premium, null, CardLanguage.English, version, copies, Home, ticked, shown);

    private Task<Result<PlacedPrintOrder>> Place(Guid wedding, PlaceBookOrder order) => Books(b => b.PlaceAsync(wedding, order, default));

    [Fact]
    public async Task AnOrderIsPaidOnlyWhenThePaymentCompanySaysSo()
    {
        var wedding = await Wedding();
        var placed = await Place(wedding, Order(await Preview(wedding)));
        Assert.True(placed.Succeeded, string.Join(" ", placed.Messages ?? []));
        var order = placed.Data.Order;
        Assert.Equal((PrintOrderKind.Book, 46, 48, "Premium hardcover", 2089m), (order.Kind, order.Book!.Pages, order.Book.PrintedPages, order.Book.Name, order.TotalInr));
        Assert.Equal(PrintOrderStatus.AwaitingPayment, (await Orders(o => o.GetAsync(wedding, order.Id, default))).Data.Status);
        Assert.Null(await Orders(o => o.PdfAsync(wedding, order.Id, order.Items[0].Id, default)));

        fixture.Payments.Pay(placed.Data.PaymentUrl!);
        var paid = (await Orders(o => o.GetAsync(wedding, order.Id, default))).Data;
        Assert.Equal(PrintOrderStatus.Paid, paid.Status);
        Assert.NotNull(paid.ExpectedOn);
        var pdf = await Orders(o => o.PdfAsync(wedding, order.Id, order.Items[0].Id, default));
        Assert.Equal("%PDF inside", Encoding.UTF8.GetString(pdf!.Content));
        // The front cover for the list of orders, and the receipt: only for this owner.
        Assert.Equal([0], await Orders(o => o.PhotoAsync(wedding, order.Id, default)));
        Assert.Null(await Orders(o => o.PhotoAsync(Guid.NewGuid(), order.Id, default)));
        var receipt = Encoding.UTF8.GetString((await Orders(o => o.ReceiptAsync(wedding, order.Id, false, default)))!.Data.Content);
        foreach (var text in new[] { order.Number, "Premium hardcover × 1", "Extra pages: 6 × 1", "₹2,089", "12 MG Road, Noida", "pay_plink_" }) Assert.Contains(text, WebUtility.HtmlDecode(receipt));
        Assert.Null(await Orders(o => o.ReceiptAsync(Guid.NewGuid(), order.Id, false, default)));
        // Paying again gives no second page, and the owner's list shows it once.
        Assert.Null((await Orders(o => o.PayAsync(wedding, order.Id, default))).Data.PaymentUrl);
        Assert.Single(await Orders(o => o.ListAsync(wedding, default)));
        var admin = await Run(s => s.GetRequiredService<PrintAdminService>().ListAsync(new PrintOrderListRequest(order.Number, null), default));
        Assert.Equal([PrintFileKind.BookInside, PrintFileKind.BookCover], Assert.Single(admin.Items).Files.Select(f => f.Kind));
        Assert.Equal([$"{order.Number}-English-1-inside.pdf", $"{order.Number}-English-1-cover.pdf"], admin.Items[0].Files.Select(f => f.FileName));
        var cover = await Run(s => s.GetRequiredService<PrintAdminService>().FileAsync(order.Id, order.Items[0].Id, PrintFileKind.BookCover, default));
        Assert.Equal("%PDF cover", Encoding.UTF8.GetString(cover!.Content));
    }


    [Fact]
    public async Task OnlyThisWeddingsPhotosAndGuestsPhotosOnlyWhenChosen()
    {
        async Task<Guid[]> Photos(Guid wedding)
        {
            fixture.SignIn(wedding);
            return await Db(async db =>
            {
                GalleryPhoto Of(string file, Guid? guest = null, bool deleted = false) => new() { Id = Guid.NewGuid(), TenantId = wedding, FileName = file, Width = 800, Height = 600, UploadedByGuestId = guest, IsDeleted = deleted };
                var guest = await db.Guests.Where(g => g.TenantId == wedding).Select(g => g.Id).FirstAsync();
                GalleryPhoto[] all = [Of($"{Guid.NewGuid():N}.jpg"), Of($"{Guid.NewGuid():N}.jpg", guest), Of($"{Guid.NewGuid():N}.jpg", deleted: true), Of("gone.jpg")];
                db.AddRange(all);
                await db.SaveChangesAsync();
                return all.Select(p => p.Id).ToArray();
            });
        }
        var other = await Wedding();
        var theirs = await Photos(other);
        var wedding = await Wedding();
        var mine = await Photos(wedding);
        async Task<BookPreviewDto> See(List<Guid>? chosen) => (await Books(b => b.PreviewAsync(wedding, new BookPreviewRequest(null, CardLanguage.English, Premium, chosen), default))).Data;

        var first = await See(null);
        Assert.Equal([mine[0]], first.Photos);
        var chosen = await See([.. mine, .. theirs]);
        Assert.Equal(mine[..2].Order(), chosen.Photos.Order());
        Assert.Empty((await See([])).Photos);
        Assert.NotEqual(first.Version, chosen.Version);
        // The order must have the photos that were looked at.
        Assert.False((await Place(wedding, Order(first.Version) with { PhotoIds = [] })).Succeeded);
        Assert.True((await Place(wedding, Order(chosen.Version) with { PhotoIds = chosen.Photos })).Succeeded);
    }

    [Fact]
    public async Task TheAppClosedDuringPaymentIsFoundByTheMinuteCheck()
    {
        var wedding = await Wedding();
        var placed = (await Place(wedding, Order(await Preview(wedding)))).Data;
        fixture.Payments.Pay(placed.PaymentUrl!);
        // The same payment reported twice at once: one paid order.
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Run(async s => { await s.GetRequiredService<PrintPaymentService>().CheckAsync(placed.Order.Id, default); return 0; })));
        Assert.Equal(PrintOrderStatus.Paid, await Db(db => db.PrintOrders.Where(o => o.Id == placed.Order.Id).Select(o => o.Status).FirstAsync()));
    }

    [Fact]
    public async Task TwoTapsMakeOneOrderAndOnePaymentPage()
    {
        var wedding = await Wedding();
        var order = Order(await Preview(wedding));
        var placed = await Task.WhenAll(Place(wedding, order), Place(wedding, order));
        Assert.All(placed, p => Assert.True(p.Succeeded, string.Join(" ", p.Messages ?? [])));
        Assert.Single(placed.Select(p => p.Data.PaymentUrl).Distinct());
        Assert.Equal(1, await Db(db => db.PrintOrders.CountAsync(o => o.TenantId == wedding)));
    }

    [Fact]
    public async Task APriceFromTheAppIsNeverUsed()
    {
        var wedding = await Wedding();
        var version = await Preview(wedding);
        Assert.Contains("price has changed", (await Place(wedding, Order(version, shown: 1))).Messages[0]);
        Assert.Contains("tick", (await Place(wedding, Order(version, ticked: false))).Messages[0]);
        Assert.False((await Place(wedding, Order(version, copies: 0))).Succeeded);
        Assert.Equal(0, await Db(db => db.PrintOrders.CountAsync(o => o.TenantId == wedding)));
    }

    [Fact]
    public async Task ANewEntryAfterThePreviewStopsTheOrder()
    {
        var wedding = await Wedding();
        var version = await Preview(wedding);
        fixture.SignIn(wedding);
        await Db(async db => await AddShagun(db, wedding, await db.Events.Where(e => e.TenantId == wedding).Select(e => e.Id).FirstAsync()));
        Assert.Contains("look at the preview again", (await Place(wedding, Order(version))).Messages[0]);
        Assert.NotEqual(version, await Preview(wedding));
    }

    [Fact]
    public async Task AnotherOwnerSeesNothing()
    {
        var (mine, other) = (await Wedding(), await Wedding());
        var version = await Preview(mine);
        var order = (await Place(mine, Order(version))).Data.Order;
        await Run(s => { var b = s.GetRequiredService<BookOrderService>(); Assert.NotNull(b.Page(mine, version, 49)); Assert.Null(b.Page(mine, version, 50)); Assert.Null(b.Page(other, version, 0)); return Task.FromResult(0); });
        Assert.False((await Books(b => b.QuoteAsync(other, new BookQuoteRequest(Premium, version, 1), default))).Succeeded);
        Assert.False((await Place(other, Order(version))).Succeeded);
        Assert.False((await Orders(o => o.GetAsync(other, order.Id, default))).Succeeded);
        Assert.False((await Orders(o => o.PayAsync(other, order.Id, default))).Succeeded);
        Assert.Null(await Orders(o => o.PdfAsync(other, order.Id, order.Items[0].Id, default)));
    }

    [Fact]
    public async Task ChangingTheChoiceReplacesTheUnpaidOrder()
    {
        var wedding = await Wedding();
        var version = await Preview(wedding);
        var first = (await Place(wedding, Order(version))).Data;
        var second = (await Place(wedding, Order(version, shown: 4178, copies: 2))).Data;
        Assert.Equal(PrintOrderStatus.Cancelled, (await Orders(o => o.GetAsync(wedding, first.Order.Id, default))).Data.Status);
        Assert.Equal(4178, second.Order.TotalInr);
        // Already paid: a second book isn't sold by accident.
        fixture.Payments.Pay(second.PaymentUrl!);
        var third = await Place(wedding, Order(version));
        Assert.Contains("already paid", third.Messages[0]);
        Assert.Equal(PrintOrderStatus.Paid, (await Orders(o => o.GetAsync(wedding, second.Order.Id, default))).Data.Status);
    }

    [Fact]
    public async Task TheOfferSaysWhatIsMissing()
    {
        var (empty, coming) = (await Wedding(entries: 0), await Wedding(functionInDays: 5));
        Assert.Equal(new BookOffer(true, 0, 1299, 0, true), await Books(b => b.OfferAsync(empty, default)));
        Assert.Contains("at least one shagun", (await Books(b => b.StartAsync(empty, Guid.NewGuid(), default))).Messages[0]);
        Assert.False((await Books(b => b.OfferAsync(coming, default))).FunctionsOver);
        var start = (await Books(b => b.StartAsync(coming, Guid.NewGuid(), default))).Data;
        Assert.True(start.FunctionsToCome);
        Assert.Equal([1299m, 1999m, 3499m], start.Editions.Select(e => e.PriceInr));
        Assert.Equal(Premium, start.Editions.Single(e => e.SelectedFirst).Id);
        Assert.DoesNotContain("ommission", string.Join(",", typeof(BookEditionDto).GetProperties().Select(p => p.Name)));
    }
}

/// <summary>The admin's page. Its own database, because it changes the prices.</summary>
public class BookPriceTests(BookDb fixture) : IClassFixture<BookDb>
{
    [Fact]
    public async Task ANewPriceIsForNewOrdersAndTheChangeIsWrittenDown()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var admin = scope.ServiceProvider.GetRequiredService<BookAdminService>();
        var page = await admin.GetAsync(default);
        BookPricesInput With(Func<BookEditionInput, BookEditionInput> change) => new(true, 2, page.Editions.Select(change).ToList(), page.BleedMm, page.BindingMm, page.PageMultiple);

        var saved = await admin.SaveAsync(With(e => e.PriceInr == 1999 ? e with { PriceInr = 2199, MyCostInr = 900 } : e), "admin@test", default);
        Assert.Equal(["Premium hardcover: price 1999 → 2199, my cost empty → 900"], saved.Data);
        Assert.Contains((await admin.GetAsync(default)).Editions, e => e.PriceInr == 2199);

        Assert.Equal((3m, 10m, 4), (page.BleedMm, page.BindingMm, page.PageMultiple));
        page = await admin.GetAsync(default);
        var printer = await admin.SaveAsync(With(e => e.PriceInr == 2199 ? e with { CoverBleedMm = 15 } : e) with { BindingMm = 12, PageMultiple = 8 }, "admin@test", default);
        Assert.Equal(["Printer, binding room: 10 mm → 12 mm", "Printer, pages in multiples of: 4 → 8", "Premium hardcover: cover cut allowance (mm) 3 → 15"], printer.Data);
        Assert.False((await admin.SaveAsync(With(e => e) with { BleedMm = 99 }, "admin@test", default)).Succeeded);

        await using var other = fixture.Services.CreateAsyncScope();
        var refused = await other.ServiceProvider.GetRequiredService<BookAdminService>().SaveAsync(With(e => e with { PriceInr = -5 }), "admin@test", default);
        Assert.False(refused.Succeeded);
        Assert.Contains((await admin.GetAsync(default)).Editions, e => e.PriceInr == 2199);
    }
}

public class RazorpayPaidTests
{
    private sealed class Answers(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }

    private static RazorpayPages Pages(string body, string webhook = "") => new(new HttpClient(new Answers(body)),
        Options.Create(new RazorpayOptions { KeyId = "id", KeySecret = "key", WebhookSecret = webhook }), NullLogger<RazorpayPages>.Instance);

    [Theory]
    [InlineData("""{"id":"plink_1","status":"paid","amount_paid":208900,"currency":"INR","payments":[{"payment_id":"pay_9"}]}""", "pay_9")]
    [InlineData("""{"id":"plink_1","status":"created","amount_paid":0,"currency":"INR","payments":null}""", null)]
    [InlineData("""{"id":"plink_2","status":"paid","amount_paid":208900,"currency":"INR"}""", null)]
    public async Task OnlyAPaidPageCounts(string body, string? payment)
    {
        var paid = await Pages(body).PaidAsync("plink_1", default);
        Assert.Equal(payment, paid?.PaymentId);
        if (paid != null) Assert.Equal((208900, "INR"), (paid.AmountPaise, paid.Currency));
    }

    [Fact]
    public void WithoutAWebhookSecretNoMessageIsBelieved()
    {
        var body = "{}"u8.ToArray();
        var empty = Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(Array.Empty<byte>(), body));
        Assert.True(Pages("{}").IsConfigured);
        Assert.False(Pages("{}").IsGenuine(body, empty));
    }
}
