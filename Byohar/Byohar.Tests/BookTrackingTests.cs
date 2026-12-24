using System.Net;
using System.Text;
using Byohar.Api.Services.PrintOrders;
using Byohar.Application.Features.Notifications;
using Byohar.Application.Interfaces.Payments;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Byohar.Tests;

/// <summary>The dates and texts of the steps, without a database.</summary>
public class BookTrackingRuleTests
{
    private static readonly DateOnly Paid = new(2026, 12, 24);

    private static PrintOrder Book(BookStep step, DateTime? paidOn = null)
    {
        var paid = paidOn ?? new DateTime(2026, 12, 24, 6, 0, 0, DateTimeKind.Utc);
        return new PrintOrder
        {
            Id = Guid.NewGuid(), Kind = PrintOrderKind.Book, Step = step, StepDays = "0,1,2,5,6,9,10", DeliveryDays = 10, PaidOn = paid,
            ExpectedOn = WeddingClock.DateOf(paid).AddDays(10), Status = BookTracking.StatusOf(step),
            Events = [new PrintOrderEvent { Step = BookStep.Placed, OccurredOn = paid }],
        };
    }

    [Theory]
    [InlineData("2026-12-24T06:00:00Z")] // 11:30 in India
    [InlineData("2026-12-24T18:20:00Z")] // 23:50 in India
    public void PaidOn24DecemberMeans3January(string utc)
    {
        var paid = DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        var seen = BookTracking.Of(Book(BookStep.Placed, paid), Paid)!;
        Assert.Equal((10, false), (seen.DaysLeft, seen.Late));
        Assert.Equal([null, new(2026, 12, 25), new(2026, 12, 26), new(2026, 12, 29), new(2026, 12, 30), new(2027, 1, 2), new(2027, 1, 3)],
            seen.Steps.Select(s => s.ExpectedOn));
        Assert.Equal(new DateOnly(2026, 12, 25), WeddingClock.DateOf(new DateTime(2026, 12, 24, 18, 30, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void DaysPassingNeverFinishAStepAndAPastDateIsNeverPromised()
    {
        var day11 = BookTracking.Of(Book(BookStep.Printing), Paid.AddDays(11))!;
        Assert.True(day11.Late);
        Assert.Null(day11.DaysLeft);
        Assert.Equal([true, true, true, false, false, false, false], day11.Steps.Select(s => s.Done));
        Assert.All(day11.Steps, s => Assert.Null(s.ExpectedOn));
        // The last promised day itself isn't late.
        var last = BookTracking.Of(Book(BookStep.OutForDelivery), Paid.AddDays(10))!;
        Assert.Equal((0, false), (last.DaysLeft, last.Late));
        // Delivered late: nothing red any more.
        Assert.False(BookTracking.Of(Book(BookStep.Delivered), Paid.AddDays(30))!.Late);
    }

    [Fact]
    public void ANewDateMovesTheStepsStillToCome()
    {
        var order = Book(BookStep.Printing);
        order.ExpectedOn = new DateOnly(2027, 1, 6);
        order.Events.Add(new PrintOrderEvent { Kind = OrderEventKind.NewDate, Step = BookStep.Printing, NewDate = order.ExpectedOn, Reason = DateReason.Printing, OccurredOn = DateTime.UtcNow });
        var seen = BookTracking.Of(order, new DateOnly(2027, 1, 4))!;
        Assert.Equal((2, false), (seen.DaysLeft, seen.Late));
        Assert.Equal(new ChangedDate(new DateOnly(2027, 1, 6), DateReason.Printing, null, true), seen.NewDate);
        Assert.Equal([null, null, new(2027, 1, 5), new(2027, 1, 6)], seen.Steps.Skip(3).Select(s => s.ExpectedOn));
    }

    [Fact]
    public void AnOldOrderShowsTicksWithoutInventedTimes()
    {
        var old = Book(BookStep.Sent);
        (old.StepDays, old.DeliveryDays) = (null, 12);
        old.ExpectedOn = Paid.AddDays(12);
        var seen = BookTracking.Of(old, Paid)!;
        Assert.Equal([true, true, true, true, true, false, false], seen.Steps.Select(s => s.Done));
        Assert.NotNull(seen.Steps[0].On);
        Assert.All(seen.Steps.Skip(1), s => Assert.Null(s.On));
        Assert.Equal([null, Paid.AddDays(12)], seen.Steps.Skip(5).Select(s => s.ExpectedOn));
        Assert.Null(BookTracking.Of(new PrintOrder { Kind = PrintOrderKind.Cards, Status = PrintOrderStatus.Paid }, Paid));
    }
}

public class BookTrackingTests(BookDb fixture) : IClassFixture<BookDb>
{
    private const string Admin = "admin@test";
    private static readonly Shipment Parcel = new("Delhivery", "DL123", "https://www.delhivery.com/track/DL123");

    private async Task<T> Run<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> Track<T>(Func<BookTrackingService, Task<T>> action) => Run(s => action(s.GetRequiredService<BookTrackingService>()));
    private Task<Result<List<string>>> Next(Guid id, BookStep step, Shipment? parcel = null) => Track(t => t.NextAsync(new NextStepRequest([id], step, parcel), Admin, default));
    private Task<AdminPrintOrderList> List(PrintOrderListRequest request) => Run(s => s.GetRequiredService<PrintAdminService>().ListAsync(request, default));
    private async Task<PrintOrderDto> Seen(Guid wedding, Guid id) =>
        (await Run(s => s.GetRequiredService<PrintOrderService>().GetAsync(wedding, id, default))).Data;

    /// <summary>An order whose payment page was paid at the given moment.</summary>
    private Task<(Guid Wedding, Guid Id)> Paid(DateTime? paidOn = null, BookStep upTo = BookStep.Placed) => Run(async s =>
    {
        var db = s.GetRequiredService<ApplicationDbContext>();
        var on = paidOn ?? DateTime.UtcNow;
        var plan = (await db.DeliveryPlans.AsNoTracking().FirstAsync()).StepDays;
        var order = new PrintOrder
        {
            Id = Guid.NewGuid(), Kind = PrintOrderKind.Book, TenantId = Guid.NewGuid(), RequestId = Guid.NewGuid(), WeddingName = "Asha & Ravi",
            DesignName = "Royal", EditionName = "Premium", Status = PrintOrderStatus.AwaitingPayment, TotalInr = 2089, StepDays = plan,
            DeliveryDays = BookTracking.Days(plan)[^1], DeliveryName = "Asha", DeliveryMobile = "9876543210", DeliveryAddress = "12 MG Road", DeliveryPin = "110001", CreatedOn = on.AddMinutes(-3),
            Items = [new PrintOrderItem { Id = Guid.NewGuid(), Quantity = 1 }],
        };
        var link = $"plink_{Guid.NewGuid():N}";
        order.Payments.Add(new PrintPayment { Id = Guid.NewGuid(), LinkId = link, Url = "https://pay.test/x", AmountPaise = 208900, CreatedOn = on, ExpiresOn = on.AddHours(1) });
        db.Add(order);
        await db.SaveChangesAsync();
        await s.GetRequiredService<PrintPaymentService>().ConfirmAsync(new ReceivedPayment(link, "pay_" + link, 208900, "INR", on), default);
        // Twice: only one event.
        await s.GetRequiredService<PrintPaymentService>().ConfirmAsync(new ReceivedPayment(link, "pay_" + link, 208900, "INR", on), default);
        var track = s.GetRequiredService<BookTrackingService>();
        for (var step = BookStep.Checked; step <= upTo; step++)
            Assert.True((await track.NextAsync(new NextStepRequest([order.Id], step, Parcel), Admin, default)).Succeeded);
        return (order.TenantId, order.Id);
    });

    [Fact]
    public async Task AllSevenStepsAreWrittenDownOneByOne()
    {
        // Paid at 23:50 in India; the message is handled long after midnight.
        var (wedding, id) = await Paid(new DateTime(2025, 12, 24, 18, 20, 0, DateTimeKind.Utc));
        var order = await Seen(wedding, id);
        Assert.Equal((PrintOrderStatus.Paid, new DateOnly(2026, 1, 3), BookStep.Placed), (order.Status, order.ExpectedOn!.Value, order.Tracking!.Step));

        // A step can't be jumped over.
        Assert.False((await Next(id, BookStep.Printing)).Succeeded);
        foreach (var (step, status) in new[]
        {
            (BookStep.Checked, PrintOrderStatus.Paid), (BookStep.Printing, PrintOrderStatus.Printing), (BookStep.Packed, PrintOrderStatus.Printing),
            (BookStep.Sent, PrintOrderStatus.Shipped), (BookStep.OutForDelivery, PrintOrderStatus.Shipped), (BookStep.Delivered, PrintOrderStatus.Delivered),
        })
        {
            var moved = await Next(id, step, step == BookStep.Sent ? Parcel : null);
            Assert.True(moved.Succeeded, string.Join(" ", moved.Messages));
            // The same button tapped twice changes nothing.
            Assert.False((await Next(id, step, Parcel)).Succeeded);
            Assert.Equal(status, (await Seen(wedding, id)).Status);
        }
        order = await Seen(wedding, id);
        Assert.All(order.Tracking!.Steps, s => Assert.True(s.Done && s.On != null));
        Assert.Equal(("DL123", "Delhivery", Parcel.Url, false), (order.TrackingNumber, order.Tracking.Courier, order.Tracking.TrackingUrl, order.Tracking.Late));
        var history = Assert.Single((await List(new PrintOrderListRequest(order.Number, null))).Items).History;
        Assert.Equal(7, history.Count);
        Assert.Equal(("payment", Admin), (history[^1].By, history[0].By));
        Assert.Equal(0, await Run(s => s.GetRequiredService<ApplicationDbContext>().PrintOrderEvents.CountAsync(e => e.OrderId == id && e.By == "")));
    }

    [Theory]
    [InlineData("Delhivery", null, null)]
    [InlineData("Delhivery", "  ", null)]
    [InlineData(null, "DL1", null)]
    [InlineData("Delhivery", "DL1", "http://track.test/1")]
    [InlineData("Delhivery", "DL1", "javascript:alert(1)")]
    public async Task SentNeedsACourierATrackingNumberAndASafeLink(string? courier, string? number, string? url)
    {
        var (wedding, id) = await Paid(upTo: BookStep.Packed);
        Assert.False((await Next(id, BookStep.Sent, new Shipment(courier, number, url))).Succeeded);
        Assert.False((await Next(id, BookStep.Sent)).Succeeded);
        var order = await Seen(wedding, id);
        Assert.Equal((BookStep.Packed, null), (order.Tracking!.Step, order.TrackingNumber));
    }

    [Fact]
    public async Task AStepMarkedByMistakeGoesBackWithAReason()
    {
        var (wedding, id) = await Paid(upTo: BookStep.Packed);
        Assert.False((await Track(t => t.CorrectAsync(id, new CorrectStepRequest(BookStep.Checked, " "), Admin, default))).Succeeded);
        Assert.False((await Track(t => t.CorrectAsync(id, new CorrectStepRequest(BookStep.Sent, "x"), Admin, default))).Succeeded);
        Assert.True((await Track(t => t.CorrectAsync(id, new CorrectStepRequest(BookStep.Checked, "Wrong order"), Admin, default))).Succeeded);
        var order = await Seen(wedding, id);
        Assert.Equal((BookStep.Checked, PrintOrderStatus.Paid, true), (order.Tracking!.Step, order.Status, order.Tracking.CanCancel));
        Assert.Null(order.Tracking.Steps[2].On);
        var line = Assert.Single((await List(new PrintOrderListRequest(order.Number, null))).Items).History[0];
        Assert.Equal((OrderEventKind.Correction, "Wrong order", Admin), (line.Kind, line.Note, line.By));
    }

    [Fact]
    public async Task TheOwnerCancelsBeforePrintingOnlyAndOnlyTheirOwnOrder()
    {
        var (wedding, id) = await Paid(upTo: BookStep.Checked);
        Assert.False((await Track(t => t.CancelAsync(Guid.NewGuid(), id, default))).Succeeded);
        Assert.False((await Run(s => s.GetRequiredService<PrintOrderService>().GetAsync(Guid.NewGuid(), id, default))).Succeeded);
        Assert.True((await Track(t => t.CancelAsync(wedding, id, default))).Succeeded);
        Assert.Equal(BookState.Cancelled, (await Seen(wedding, id)).Tracking!.State);
        // It stays in "My orders", can't be printed, and its money can be written down as returned.
        Assert.Single(await Run(s => s.GetRequiredService<PrintOrderService>().ListAsync(wedding, default)));
        Assert.False((await Next(id, BookStep.Printing)).Succeeded);
        Assert.True((await List(new PrintOrderListRequest(null, null))).ToRefund > 0);
        Assert.True((await Track(t => t.StateAsync(id, new StateRequest(BookState.Refunded, "rfnd_1"), Admin, default))).Succeeded);
        Assert.False((await Track(t => t.StateAsync(id, new StateRequest(BookState.Normal, "x"), Admin, default))).Succeeded);

        var (other, printing) = await Paid(upTo: BookStep.Printing);
        var late = await Track(t => t.CancelAsync(other, printing, default));
        Assert.Contains("Printing has started", late.Messages[0]);
        Assert.Equal(BookState.Normal, (await Seen(other, printing)).Tracking!.State);
    }

    [Fact]
    public async Task CancellingAndPrintingAtTheSameMomentGiveOneWinner()
    {
        for (var i = 0; i < 5; i++)
        {
            var (wedding, id) = await Paid(upTo: BookStep.Checked);
            var cancel = Track(t => t.CancelAsync(wedding, id, default));
            var print = Next(id, BookStep.Printing);
            await Task.WhenAll(cancel, print);
            Assert.True((await cancel).Succeeded ^ (await print).Succeeded);
        }
    }

    [Fact]
    public async Task PlacesAreNewestFirstAndOnlyWhileTheParcelTravels()
    {
        var (wedding, id) = await Paid(upTo: BookStep.Packed);
        Task<Result<string>> Place(string en, string? hi) => Track(t => t.PlaceAsync(id, new PlaceRequest(en, hi), Admin, default));
        Assert.False((await Place("Reached Jaipur", "जयपुर पहुँच गई")).Succeeded);
        Assert.True((await Next(id, BookStep.Sent, Parcel)).Succeeded);
        Assert.False((await Place("Reached Jaipur", null)).Succeeded);
        Assert.True((await Place("Reached Jaipur", "जयपुर पहुँच गई")).Succeeded);
        Assert.True((await Place("Reached Delhi", "दिल्ली पहुँच गई")).Succeeded);
        Assert.Equal(["दिल्ली पहुँच गई", "जयपुर पहुँच गई"], (await Seen(wedding, id)).Tracking!.Places.Select(p => p.TextHi));
    }

    [Fact]
    public async Task ANewDateNeedsAReasonAndLateOrdersAreFound()
    {
        var (wedding, id) = await Paid(DateTime.UtcNow.AddDays(-11), BookStep.Printing);
        var number = (await Seen(wedding, id)).Number;
        Assert.True((await Seen(wedding, id)).Tracking!.Late);
        Assert.Single((await List(new PrintOrderListRequest(number, null, Urgent: true))).Items);

        var today = PrintOrderService.Today;
        Task<Result<string>> Date(DateOnly date, DateReason reason, string? note = null) => Track(t => t.NewDateAsync(id, new NewDateRequest(date, reason, note), Admin, default));
        Assert.False((await Date(today.AddDays(-1), DateReason.Courier)).Succeeded);
        Assert.False((await Date(today.AddDays(4), 0)).Succeeded);
        Assert.False((await Date(today.AddDays(4), DateReason.Other)).Succeeded);
        Assert.True((await Date(today.AddDays(4), DateReason.Printing)).Succeeded);
        var order = await Seen(wedding, id);
        Assert.Equal((today.AddDays(4), 4, false, DateReason.Printing), (order.ExpectedOn!.Value, order.Tracking!.DaysLeft, order.Tracking.Late, order.Tracking.NewDate!.Reason));
        Assert.Empty((await List(new PrintOrderListRequest(number, null, Urgent: true))).Items);
    }

    [Fact]
    public async Task ManyAreMarkedTogetherButNotAsSent()
    {
        var (a, b, c) = ((await Paid()).Id, (await Paid()).Id, (await Paid(upTo: BookStep.Printing)).Id);
        var moved = await Track(t => t.NextAsync(new NextStepRequest([a, b, c, a], BookStep.Checked, null), Admin, default));
        Assert.Equal(2, moved.Data.Count);
        Assert.Contains("just changed", moved.Messages[0]);
        Assert.Contains("one by one", (await Track(t => t.NextAsync(new NextStepRequest([a, b], BookStep.Sent, Parcel), Admin, default))).Messages[0]);
        // The old "Update status" can't go around the steps.
        Assert.False((await Run(s => s.GetRequiredService<PrintAdminService>().UpdateAsync(a, new PrintOrderUpdate(PrintOrderStatus.Delivered, null), Admin, default))).Succeeded);
    }

    [Fact]
    public async Task AProblemIsReportedOnceAfterDeliveryAndSolvedByTheAdmin()
    {
        static IFormFile Photo(int bytes) => new FormFile(new MemoryStream(new byte[bytes]), 0, bytes, "photos", "a.jpg");
        var (wedding, id) = await Paid(upTo: BookStep.OutForDelivery);
        var request = Guid.NewGuid();
        Task<Result<string>> Report(Guid who, string text, params IFormFile[] photos) => Run(s => s.GetRequiredService<OrderProblemService>().ReportAsync(who, id, request, text, photos, default));
        Assert.Contains("after the book is delivered", (await Report(wedding, "Torn")).Messages[0]);
        Assert.True((await Next(id, BookStep.Delivered)).Succeeded);
        Assert.False((await Report(Guid.NewGuid(), "Torn")).Succeeded);
        Assert.False((await Report(wedding, "  ")).Succeeded);
        Assert.False((await Report(wedding, "Torn", Photo(9), Photo(9), Photo(9), Photo(9))).Succeeded);
        Assert.False((await Report(wedding, "Torn", Photo(9), Photo(1))).Succeeded);
        Assert.Null((await Seen(wedding, id)).Tracking!.Problem);
        var sent = await Task.WhenAll(Report(wedding, "The cover is torn", Photo(9), Photo(9)), Report(wedding, "The cover is torn", Photo(9), Photo(9)));
        Assert.All(sent, r => Assert.True(r.Succeeded));
        var number = (await Seen(wedding, id)).Number;
        var found = await List(new PrintOrderListRequest(number, null, Problem: true));
        var problem = Assert.Single(Assert.Single(found.Items).Problems);
        Assert.Equal(("The cover is torn", 2), (problem.Text, problem.Photos));
        await Run(async s => { var p = s.GetRequiredService<OrderProblemService>(); Assert.NotNull(await p.PhotoAsync(id, problem.Id, 1, default)); Assert.Null(await p.PhotoAsync(id, problem.Id, 2, default)); return 0; });
        Assert.True((await Run(s => s.GetRequiredService<OrderProblemService>().SolveAsync(id, problem.Id, Admin, default))).Succeeded);
        Assert.NotNull((await Seen(wedding, id)).Tracking!.Problem!.SolvedOn);
        Assert.Empty((await List(new PrintOrderListRequest(number, null, Problem: true))).Items);
    }

    [Fact]
    public async Task AFailedOrReturnedParcelIsSentAgain()
    {
        var (wedding, id) = await Paid(upTo: BookStep.OutForDelivery);
        Task<Result<string>> To(BookState state) => Track(t => t.StateAsync(id, new StateRequest(state, "Nobody at home"), Admin, default));
        Assert.False((await To(BookState.Cancelled)).Succeeded);
        Assert.True((await To(BookState.DeliveryFailed)).Succeeded);
        Assert.Equal((BookState.DeliveryFailed, PrintOrderStatus.Shipped), ((await Seen(wedding, id)).Tracking!.State, (await Seen(wedding, id)).Status));
        Assert.True((await To(BookState.Normal)).Succeeded);
        Assert.Equal(BookStep.Sent, (await Seen(wedding, id)).Tracking!.Step);
        Assert.True((await To(BookState.Returned)).Succeeded);
        Assert.True((await To(BookState.Normal)).Succeeded);
        var again = await Seen(wedding, id);
        Assert.Equal((BookStep.Packed, null), (again.Tracking!.Step, again.TrackingNumber));
    }
}

/// <summary>Its own database, because it changes the plan.</summary>
public class DeliveryPlanTests(BookDb fixture) : IClassFixture<BookDb>
{
    [Fact]
    public async Task ANewPlanIsCheckedAndUsedForNewQuotes()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var track = scope.ServiceProvider.GetRequiredService<BookTrackingService>();
        Assert.Equal([0, 1, 2, 5, 6, 9, 10], (await track.PlanAsync(default)).Days);
        foreach (var wrong in new List<int>[] { [0, 1, 2], [1, 1, 2, 5, 6, 9, 10], [0, 3, 2, 5, 6, 9, 10], [0, 1, 2, 5, 6, 9, 500] })
            Assert.False((await track.SavePlanAsync(new DeliveryPlanInput(wrong), "admin@test", default)).Succeeded);
        Assert.True((await track.SavePlanAsync(new DeliveryPlanInput([0, 1, 3, 6, 7, 11, 12]), "admin@test", default)).Succeeded);
        Assert.Equal((12, "admin@test"), ((await track.PlanAsync(default)).Days[^1], (await track.PlanAsync(default)).UpdatedBy));
    }
}
