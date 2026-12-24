using Byohar.Application.Features.Notifications;
using Byohar.Domain.Entities.PrintOrders;

namespace Byohar.Api.Services.PrintOrders;

/// <param name="On">When it really happened (UTC). Null for a step not reached, or reached before times were kept.</param>
/// <param name="ExpectedOn">For a step still to come. Null when the plan's day is over: a past date is never promised.</param>
public record TrackedStep(BookStep Step, bool Done, DateTime? On, DateOnly? ExpectedOn);

public record PlaceUpdate(DateTime On, string Text, string? TextHi);

/// <param name="Later">Later than first promised.</param>
public record ChangedDate(DateOnly Date, DateReason Reason, string? Note, bool Later);

/// <summary>The owner's last report about the book, and when the admin solved it.</summary>
public record ReportedProblem(DateTime On, DateTime? SolvedOn);

/// <summary>What the owner sees of a paid book order. Who did what is only in the admin's history.</summary>
/// <param name="DaysLeft">Whole days in India until the promised date; null once it doesn't matter any more.</param>
/// <param name="Late">The promised date is over and there is no new one yet.</param>
/// <param name="CanCancel">The owner may still cancel: printing hasn't started.</param>
public record BookTrackingDto(BookStep Step, BookState State, DateTime? StateOn, List<TrackedStep> Steps, List<PlaceUpdate> Places,
    string? Courier, string? TrackingUrl, int? DaysLeft, bool Late, ChangedDate? NewDate, bool CanCancel,
    ReportedProblem? Problem);

/// <summary>The rules of the steps and dates, without a database.</summary>
public static class BookTracking
{
    public static readonly BookStep[] Steps = Enum.GetValues<BookStep>().Where(s => s != BookStep.None).ToArray();

    /// <summary>Red in the admin's list from this many days before the promised date.</summary>
    public const int UrgentDays = 2;

    public static List<int> Days(string? plan) => (plan ?? "").Split(',').Select(d => int.TryParse(d, out var n) ? n : -1).ToList() is { Count: 7 } days
        && !days.Contains(-1) ? days : [];

    /// <summary>The status older apps and the rest of the server know.</summary>
    public static PrintOrderStatus StatusOf(BookStep step) => step switch
    {
        BookStep.None => PrintOrderStatus.AwaitingPayment,
        < BookStep.Printing => PrintOrderStatus.Paid,
        < BookStep.Sent => PrintOrderStatus.Printing,
        < BookStep.Delivered => PrintOrderStatus.Shipped,
        _ => PrintOrderStatus.Delivered,
    };

    public static bool OnTheWay(PrintOrder o) => o.Step is > BookStep.None and < BookStep.Delivered && o.State == BookState.Normal;

    public static bool OwnerMayCancel(PrintOrder o) => OnTheWay(o) && o.Step < BookStep.Printing;

    /// <summary>Null for cards and for books that were never paid.</summary>
    public static BookTrackingDto? Of(PrintOrder o, DateOnly today)
    {
        if (o.Step == BookStep.None) return null;
        var events = o.Events.OrderBy(e => e.OccurredOn).ToList();
        var plan = Days(o.StepDays);
        DateOnly? paid = o.PaidOn is { } on ? WeddingClock.DateOf(on) : null;
        // A new date moves the steps still to come by as many days.
        var moved = paid is { } p && o.ExpectedOn is { } e ? e.DayNumber - p.AddDays(o.DeliveryDays).DayNumber : 0;
        var going = OnTheWay(o);
        DateOnly? Expected(BookStep step)
        {
            if (!going || step <= o.Step) return null;
            var day = step == BookStep.Delivered ? o.ExpectedOn : plan.Count == 7 ? paid?.AddDays(plan[(int)step - 1] + moved) : null;
            return day < today ? null : day;
        }

        var left = going && o.ExpectedOn is { } until ? until.DayNumber - today.DayNumber : (int?)null;
        var newDate = events.LastOrDefault(x => x.Kind == OrderEventKind.NewDate);
        var sent = o.Step >= BookStep.Sent;
        return new BookTrackingDto(o.Step, o.State,
            o.State == BookState.Normal ? null : events.LastOrDefault(x => x.Kind == OrderEventKind.State)?.OccurredOn,
            Steps.Select(s => new TrackedStep(s, s <= o.Step,
                s <= o.Step ? events.LastOrDefault(x => x.Kind == OrderEventKind.Step && x.Step == s)?.OccurredOn : null, Expected(s))).ToList(),
            sent ? events.Where(x => x.Kind == OrderEventKind.Place).Reverse().Select(x => new PlaceUpdate(x.OccurredOn, x.Note!, x.NoteHi)).ToList() : [],
            sent ? o.CourierName : null, sent ? o.TrackingUrl : null, left is < 0 ? null : left, left < 0,
            going && newDate != null ? new ChangedDate(newDate.NewDate!.Value, newDate.Reason!.Value, newDate.Note, moved > 0) : null, OwnerMayCancel(o),
            o.Problems.MaxBy(p => p.CreatedOn) is { } problem ? new ReportedProblem(problem.CreatedOn, problem.SolvedOn) : null);
    }
}
