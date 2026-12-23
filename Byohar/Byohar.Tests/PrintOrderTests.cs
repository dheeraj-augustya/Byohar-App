using System.Net;
using System.Security.Cryptography;
using System.Text;
using Byohar.Api.Services.Payments;
using Byohar.Api.Services.PrintOrders;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.PrintOrders;
using Byohar.Application.Interfaces.Payments;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Domain.Entities.Tenant;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Byohar.Tests;

/// <summary>Buying printed cards: the price, what the card says, and which payment messages are believed.</summary>
public class PrintOrderTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    private static PrintSettings Settings(bool gstInside = true, decimal delivery = 0) => new()
    {
        SellingOn = true, MinQuantity = 100, QuantityStep = 50, DeliveryDays = 10, DeliveryChargeInr = delivery,
        PricesIncludeGst = gstInside, GstPercent = 18,
    };

    private static List<PrintPrice> Prices() =>
    [
        Price(PrintFinish.Standard, 100, 80), Price(PrintFinish.Standard, 200, 75), Price(PrintFinish.Standard, 300, 70),
        Price(PrintFinish.GoldFoil, 100, 180), Price(PrintFinish.GoldFoil, 200, 170), Price(PrintFinish.GoldFoil, 300, 150),
    ];

    private static PrintPrice Price(PrintFinish finish, int from, decimal price, bool active = true) =>
        new() { Finish = finish, QuantityFrom = from, PricePerCardInr = price, IsActive = active };

    // ───────────── Price ─────────────

    [Theory]
    [InlineData(PrintFinish.Standard, 100, 80, 8000)]
    [InlineData(PrintFinish.Standard, 150, 80, 12000)]
    [InlineData(PrintFinish.Standard, 200, 75, 15000)]
    [InlineData(PrintFinish.Standard, 300, 70, 21000)]
    [InlineData(PrintFinish.GoldFoil, 100, 180, 18000)]
    [InlineData(PrintFinish.GoldFoil, 350, 150, 52500)]
    public void EachQuantityUsesItsPriceLevel(PrintFinish finish, int quantity, decimal each, decimal total)
    {
        var quote = PrintQuotes.For(Settings(), Prices(), finish, [quantity]).Data;
        Assert.Equal((each, total), (quote.Lines[0].PricePerCardInr, quote.TotalInr));
    }

    [Fact]
    public void TheNextLevelIsMentionedOnlyWhenItIsNear()
    {
        Assert.Equal(new NextPriceLevel(200, 75), PrintQuotes.For(Settings(), Prices(), PrintFinish.Standard, [150]).Data.Lines[0].Next);
        Assert.Null(PrintQuotes.For(Settings(), Prices(), PrintFinish.Standard, [300]).Data.Lines[0].Next);
        List<PrintPrice> far = [Price(PrintFinish.Standard, 100, 80), Price(PrintFinish.Standard, 1000, 50)];
        Assert.Null(PrintQuotes.For(Settings(), far, PrintFinish.Standard, [100]).Data.Lines[0].Next);
    }

    [Fact]
    public void GstIsInsideThePriceOrAddedOnTop()
    {
        var inside = PrintQuotes.For(Settings(delivery: 200), Prices(), PrintFinish.Standard, [100]).Data;
        Assert.Equal((8200m, 1250.85m), (inside.TotalInr, inside.GstInr));
        var added = PrintQuotes.For(Settings(gstInside: false, delivery: 200), Prices(), PrintFinish.Standard, [100]).Data;
        Assert.Equal((9676m, 1476m), (added.TotalInr, added.GstInr));
    }

    [Fact]
    public void TwoLanguagesEachHaveTheirOwnQuantityAndMinimum()
    {
        var both = PrintQuotes.For(Settings(), Prices(), PrintFinish.Standard, [100, 200]).Data;
        Assert.Equal([80m, 75m], both.Lines.Select(l => l.PricePerCardInr));
        Assert.Equal(23000, both.TotalInr);
        Assert.False(PrintQuotes.For(Settings(), Prices(), PrintFinish.Standard, [150, 50]).Succeeded);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(0)]
    [InlineData(-100)]
    [InlineData(120)]
    [InlineData(1_000_000)]
    public void OtherQuantitiesAreRefused(int quantity) =>
        Assert.False(PrintQuotes.For(Settings(), Prices(), PrintFinish.Standard, [quantity]).Succeeded);

    [Fact]
    public void AFinishWithoutAPriceAtTheMinimumIsNotSold()
    {
        List<PrintPrice> prices = [Price(PrintFinish.Standard, 100, 80), Price(PrintFinish.GoldFoil, 200, 170), Price(PrintFinish.GoldFoil, 100, 180, active: false)];
        Assert.False(PrintQuotes.For(Settings(), prices, PrintFinish.GoldFoil, [200]).Succeeded);
        Assert.True(PrintQuotes.For(Settings(), prices, PrintFinish.Standard, [200]).Succeeded);
    }

    [Fact]
    public void WrongSettingsCannotBeSaved()
    {
        Assert.Empty(PrintQuotes.Problems(Settings(), Prices()));
        Assert.NotEmpty(PrintQuotes.Problems(Settings(), []));
        Assert.NotEmpty(PrintQuotes.Problems(Settings(), [.. Prices(), Price(PrintFinish.Standard, 100, 60)]));
        Assert.NotEmpty(PrintQuotes.Problems(Settings(), [Price(PrintFinish.Standard, 100, 0)]));
        var step = Settings();
        step.QuantityStep = 0;
        Assert.NotEmpty(PrintQuotes.Problems(step, Prices()));
    }

    // ───────────── What the card says ─────────────

    private static Tenant Wedding() => new() { Name = "Aarav & Ananya", NameHi = "आरव संग अनन्या", HostFamily = "Verma Family", Contact = "98765 43210" };

    private static List<Event> Events() =>
    [
        new() { Id = Guid.NewGuid(), Title = "Shubh Vivah", Date = Day(2027, 2, 11), StartTime = new TimeOnly(19, 0), Location = "Leela Palace", LocationHi = "लीला पैलेस" },
        new() { Id = Guid.NewGuid(), Title = "Haldi", Date = Day(2027, 2, 10), Location = "Noida" },
    ];

    private static DateTime Day(int y, int m, int d) => new(y, m, d, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TheFormIsFilledFromTheWeddingInBothLanguages()
    {
        var en = PrintCardDetails.From(Wedding(), Events(), CardLanguage.English, CardTexts.Default);
        Assert.Equal(("Aarav", "Ananya", "Verma Family", new DateOnly(2027, 2, 11)), (en.NameOne, en.NameTwo, en.HostFamily, en.MainDate));
        Assert.Equal(["Haldi", "Shubh Vivah"], en.Functions.Select(f => f.Title));
        Assert.StartsWith("With the blessings", en.Message);
        Assert.Empty(en.Tidy().Problems(Today));

        var hi = PrintCardDetails.From(Wedding(), Events(), CardLanguage.Hindi, CardTexts.Default);
        // No Hindi family name was given, so it stays as typed for the customer to change.
        Assert.Equal(("आरव", "अनन्या", "Verma Family"), (hi.NameOne, hi.NameTwo, hi.HostFamily));
        Assert.Equal([("हल्दी", "Noida"), ("शुभ विवाह", "लीला पैलेस")], hi.Functions.Select(f => (f.Title, f.Place)));
    }

    [Fact]
    public void AWeddingNameThatIsNotTwoNamesIsKeptWhole()
    {
        var wedding = Wedding();
        wedding.Name = "Asha Wedding";
        var details = PrintCardDetails.From(wedding, [], CardLanguage.English, CardTexts.Default);
        Assert.Equal(("Asha Wedding", null, (DateOnly?)null), (details.NameOne, details.NameTwo, details.MainDate));
    }

    [Fact]
    public void WithNoWeddingCeremonyTheMainDateIsTheNextOneToCome()
    {
        List<Event> events = [new() { Title = "Mehendi", Date = Day(2027, 1, 5) }, new() { Title = "Haldi", Date = Day(2027, 2, 10) }];
        DateOnly? Main(DateOnly today) => PrintCardDetails.From(Wedding(), events, CardLanguage.English, CardTexts.Default, today).MainDate;
        Assert.Equal(new DateOnly(2027, 1, 5), Main(new DateOnly(2027, 1, 5)));
        Assert.Equal(new DateOnly(2027, 2, 10), Main(new DateOnly(2027, 1, 6)));
        Assert.Equal(new DateOnly(2027, 1, 5), Main(new DateOnly(2027, 3, 1)));
    }

    [Fact]
    public void MissingDetailsAreReported()
    {
        var empty = new PrintCardDetails { NameOne = "  " }.Tidy().Problems(Today);
        Assert.Equal(3, empty.Count);

        var details = PrintCardDetails.From(Wedding(), Events(), CardLanguage.English, CardTexts.Default);
        details.Functions = Enumerable.Range(0, 5).Select(_ => details.Functions[0]).ToList();
        Assert.Contains("up to 4", Assert.Single(details.Problems(Today)));
        Assert.Contains("already passed", Assert.Single(PrintCardDetails.From(Wedding(), Events(), CardLanguage.English, CardTexts.Default).Problems(new DateOnly(2027, 3, 1))));
    }

    [Theory]
    [InlineData(CardLanguage.English)]
    [InlineData(CardLanguage.Hindi)]
    public void TheCardHoldsExactlyTheseDetails(CardLanguage language)
    {
        var hindi = language == CardLanguage.Hindi;
        var details = new PrintCardDetails
        {
            NameOne = hindi ? "आशा" : "Asha", NameTwo = hindi ? "रवि" : "Ravi", Message = hindi ? "आप सब {time} पधारें" : "Please {time} come",
            MainDate = new DateOnly(2027, 2, 6),
            Functions = [new PrintFunction { Title = hindi ? "संगीत" : "Sangeet", Date = new DateOnly(2027, 2, 5), Time = new TimeOnly(19, 0), Place = hindi ? "नोएडा" : "Noida" }],
        };
        var words = CardWords.Of(PrintCardDocument.Page(PrintCardTests.Starter("print/print.html"), "", details.ToModel(language, CardTexts.Default), "https://x.test/f", preview: false));
        Assert.Contains(hindi ? "आशा संग रवि" : "Asha & Ravi", words);
        // Typed braces are printed as typed.
        Assert.Contains(hindi ? "आप सब {time} पधारें" : "Please {time} come", words);
        Assert.Contains(hindi ? "शुक्रवार, 5 फ़रवरी 2027" : "Friday, 5 February 2027", words);
        Assert.Contains(hindi ? "शाम 7:00 बजे" : "7:00 PM", words);
        if (hindi) Assert.DoesNotMatch("[A-Za-z]{2}", words.Replace("{time}", ""));
        else Assert.DoesNotMatch("[\u0900-\u097F]", words.Replace("॥ श्री गणेशाय नमः ॥", ""));
    }

    [Fact]
    public void YesWritesOnlyWhatWasChangedToTheWedding()
    {
        var (wedding, events) = (Wedding(), Events());
        PrintCardDetails Filled() => PrintCardDetails.From(wedding, events, CardLanguage.Hindi, CardTexts.Default).Tidy();
        var before = Filled();
        var edited = Filled();
        edited.HostFamily = "वर्मा परिवार";
        edited.Functions.Single(f => f.Title == "हल्दी").Place = "नोएडा";
        edited.Functions.Add(new PrintFunction { Title = "पूजा", Date = new DateOnly(2027, 2, 9), Place = "घर" });
        edited.ApplyTo(wedding, events, before, CardLanguage.Hindi);

        Assert.Equal(("वर्मा परिवार", "Verma Family", "Aarav & Ananya"), (wedding.HostFamilyHi, wedding.HostFamily, wedding.Name));
        var haldi = events.Single(e => e.Title == "Haldi");
        // The ready-made "हल्दी" isn't saved as if the owner had typed it.
        Assert.Equal(("नोएडा", "Noida", null), (haldi.LocationHi, haldi.Location, haldi.TitleHi));
        Assert.Equal(2, events.Count);
    }

    [Theory]
    [InlineData("+91 98765 43210", "110 001", true)]
    [InlineData("09876543210", "110001", true)]
    [InlineData("12345", "110001", false)]
    [InlineData("9876543210", "012345", false)]
    public void TheDeliveryAddressIsChecked(string mobile, string pin, bool ok)
    {
        var (delivery, problems) = PrintOrderService.Check(new PrintDelivery("Asha", mobile, "12 MG Road, Noida", pin));
        Assert.Equal(ok, problems.Count == 0);
        if (ok) Assert.Equal(("9876543210", "110001"), (delivery.Mobile, delivery.Pin));
    }

    // ───────────── Payment messages ─────────────

    private static RazorpayPages Razorpay(string secret = "test-only", HttpMessageHandler? answers = null) => new(new HttpClient(answers ?? new HttpClientHandler()),
        Options.Create(new RazorpayOptions { KeyId = "id", KeySecret = "key", WebhookSecret = secret }), NullLogger<RazorpayPages>.Instance);

    private static byte[] Message(string name = "payment_link.paid") => Encoding.UTF8.GetBytes(
        """{"event":"EVENT","payload":{"payment_link":{"entity":{"id":"plink_1","amount":800000,"amount_paid":800000,"currency":"INR"}},"payment":{"entity":{"id":"pay_1"}}}}"""
            .Replace("EVENT", name));

    private sealed class Answers(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    /// <summary>An unpaid order made with the test keys must not block new ones once the live keys are in.</summary>
    [Theory]
    [InlineData(HttpStatusCode.OK, """{"status":"created"}""", PaymentPageState.Open)]
    [InlineData(HttpStatusCode.OK, """{"status":"paid"}""", PaymentPageState.Paid)]
    [InlineData(HttpStatusCode.OK, """{"status":"cancelled"}""", PaymentPageState.Closed)]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"description":"The id provided does not exist"}}""", PaymentPageState.Closed)]
    [InlineData(HttpStatusCode.NotFound, "", PaymentPageState.Closed)]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"description":"Something else"}}""", null)]
    [InlineData(HttpStatusCode.Unauthorized, "", null)]
    [InlineData(HttpStatusCode.InternalServerError, "", null)]
    public async Task APageIsOnlyTreatedAsClosedWhenThatIsCertain(HttpStatusCode status, string body, PaymentPageState? expected)
    {
        var pages = Razorpay(answers: new Answers(status, body));
        Assert.Equal(expected, await pages.StateAsync("plink_1", default));
        Assert.Equal(expected == PaymentPageState.Closed, await pages.CloseAsync("plink_1", default));
    }

    [Fact]
    public void OnlyMessagesSignedWithOurSecretAreBelieved()
    {
        var body = Message();
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData("test-only"u8, body));
        Assert.True(Razorpay().IsGenuine(body, signature));
        Assert.False(Razorpay().IsGenuine([.. body, (byte)' '], signature));
        Assert.False(Razorpay("another").IsGenuine(body, signature));
        Assert.False(Razorpay().IsGenuine(body, null));
        Assert.False(Razorpay().IsGenuine(body, "ü"));
        // Without a secret on the server, a message signed with an empty one is not enough.
        Assert.False(Razorpay("").IsGenuine(body, Convert.ToHexStringLower(HMACSHA256.HashData(""u8, body))));
    }

    [Fact]
    public void OnlyThePaidMessageCounts()
    {
        Assert.Equal(new("plink_1", "pay_1", 800000, "INR"), Razorpay().Read(Message()));
        Assert.Null(Razorpay().Read(Message("payment_link.cancelled")));
        Assert.Null(Razorpay().Read(Message("payment.failed")));
    }

    [Fact]
    public void TheConfirmationEscapesWhatPeopleTyped()
    {
        var order = new PrintOrder { Sequence = 1, DesignName = "Royal", DeliveryName = "<b>Asha</b>", TotalInr = 8000, Items = [new() { Language = CardLanguage.Hindi, Quantity = 100, PricePerCardInr = 80 }] };
        var text = PrintPaymentService.Confirmation(order, new DateOnly(2027, 1, 2));
        Assert.Contains("SH10001", text);
        Assert.Contains("₹8,000", text);
        Assert.Contains("&lt;b&gt;Asha", text);
        Assert.Contains("2 जनवरी 2027", text);
    }
}
