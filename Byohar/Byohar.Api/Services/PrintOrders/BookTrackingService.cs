using System.Linq.Expressions;
using Byohar.Application.Extensions;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace Byohar.Api.Services.PrintOrders;

/// <param name="Step">The step the admin saw as the next one. An order that isn't right before it is left alone.</param>
/// <param name="Shipment">For "Sent" only.</param>
public record NextStepRequest(List<Guid>? Ids, BookStep Step, Shipment? Shipment);

public record CorrectStepRequest(BookStep Step, string? Reason);

public record PlaceRequest(string? Text, string? TextHi);

public record NewDateRequest(DateOnly Date, DateReason Reason, string? Note);

public record StateRequest(BookState State, string? Note);

/// <param name="Days">Days after payment for steps 1 to 7. The last one is the promise.</param>
public record DeliveryPlanInput(List<int>? Days);

public record DeliveryPlanDto(List<int> Days, DateTime? UpdatedOn, string? UpdatedBy);

/// <summary>
/// The only code that moves a paid book order. Each change is saved together with its event, and only if the order is
/// still as it was read: two admins, or a cancelling owner, can't both win.
/// </summary>
public class BookTrackingService(ApplicationDbContext db, IBookCourier courier)
{
    private const string NotFound = "Order not found.";
    private const string Changed = "This order was just changed. Please look at it again.";
    private const int MaxNote = 200;

    // ───────────── The plan ─────────────

    public async Task<DeliveryPlanDto> PlanAsync(CancellationToken ct)
    {
        var plan = await db.DeliveryPlans.AsNoTracking().FirstAsync(ct);
        return new DeliveryPlanDto(BookTracking.Days(plan.StepDays), plan.UpdatedOn, plan.UpdatedBy);
    }

    /// <summary>For new orders. Orders already made keep the days they were bought with.</summary>
    public async Task<Result<DeliveryPlanDto>> SavePlanAsync(DeliveryPlanInput input, string admin, CancellationToken ct)
    {
        var days = input.Days ?? [];
        if (days.Count != BookTracking.Steps.Length) return Result<DeliveryPlanDto>.Fail("Enter a day for every step.");
        if (days[0] != 0) return Result<DeliveryPlanDto>.Fail("The order is placed on the day of payment, day 0.");
        if (days[^1] is < 1 or > 120) return Result<DeliveryPlanDto>.Fail("The promise must be between 1 and 120 days.");
        if (days.Zip(days.Skip(1)).Any(d => d.First > d.Second)) return Result<DeliveryPlanDto>.Fail("A step can't be planned before the step above it.");
        var plan = await db.DeliveryPlans.FirstAsync(ct);
        plan.StepDays = string.Join(',', days);
        (plan.UpdatedOn, plan.UpdatedBy) = (DateTime.UtcNow, admin);
        await db.SaveChangesAsync(ct);
        return Result<DeliveryPlanDto>.Success(await PlanAsync(ct), "Delivery plan saved. It is used for new orders.");
    }

    // ───────────── Steps ─────────────

    private Task<PrintOrder?> FindAsync(Guid id, CancellationToken ct) => db.PrintOrders.AsNoTracking()
        .FirstOrDefaultAsync(o => o.Id == id && o.Kind == PrintOrderKind.Book && o.Step != BookStep.None, ct);

    /// <summary>Writes the order and its event together. False: someone else changed the step or state first.</summary>
    private async Task<bool> SaveAsync(PrintOrder order, PrintOrderEvent what, string by, CancellationToken ct,
        Action<UpdateSettersBuilder<PrintOrder>>? change = null)
    {
        (what.Id, what.OrderId, what.OccurredOn, what.By) = (Guid.NewGuid(), order.Id, DateTime.UtcNow, by);
        var status = what.State is BookState.Cancelled or BookState.Refunded ? PrintOrderStatus.Cancelled : BookTracking.StatusOf(what.Step);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var saved = await db.PrintOrders.Where(o => o.Id == order.Id && o.Step == order.Step && o.State == order.State).ExecuteUpdateAsync(s =>
        {
            s.SetProperty(o => o.Step, what.Step).SetProperty(o => o.State, what.State).SetProperty(o => o.Status, status)
                .SetProperty(o => o.StatusUpdatedOn, what.OccurredOn).SetProperty(o => o.StatusUpdatedBy, by);
            change?.Invoke(s);
        }, ct);
        if (saved == 0) return false;
        db.PrintOrderEvents.Add(what);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>One order or many to their next step. The data are the numbers of the orders that moved; the messages say which didn't and why.</summary>
    public async Task<Result<List<string>>> NextAsync(NextStepRequest request, string admin, CancellationToken ct)
    {
        var ids = (request.Ids ?? []).Distinct().Take(100).ToList();
        if (ids.Count == 0) return Result<List<string>>.Fail("Choose at least one order.");
        if (!Enum.IsDefined(request.Step) || request.Step <= BookStep.Placed) return Result<List<string>>.Fail("Choose the next step.");
        if (request.Step == BookStep.Sent && ids.Count > 1) return Result<List<string>>.Fail("Every parcel has its own tracking number. Mark them as sent one by one.");

        var (moved, problems) = (new List<string>(), new List<string>());
        foreach (var id in ids)
        {
            if (await FindAsync(id, ct) is not { } order) problems.Add(NotFound);
            else if (await NextAsync(order, request, admin, ct) is { } problem) problems.Add(ids.Count == 1 ? problem : $"{order.Number}: {problem}");
            else moved.Add(order.Number);
        }
        return moved.Count == 0 ? Result<List<string>>.Fail(problems)
            : Result<List<string>>.Success(moved, string.Join(" ", problems.Prepend(moved.Count == 1 ? $"Order {moved[0]} saved." : $"{moved.Count} orders saved.")));
    }

    private async Task<string?> NextAsync(PrintOrder order, NextStepRequest request, string admin, CancellationToken ct)
    {
        if (order.State != BookState.Normal) return "This order is stopped.";
        if (order.Step + 1 != request.Step) return Changed;
        Action<UpdateSettersBuilder<PrintOrder>>? change = null;
        if (request.Step == BookStep.Sent)
        {
            var sent = await courier.SendAsync(order, request.Shipment, ct);
            if (!sent.Succeeded) return string.Join(" ", sent.Messages);
            change = With(sent.Data);
        }
        return await SaveAsync(order, new PrintOrderEvent { Kind = OrderEventKind.Step, Step = request.Step }, admin, ct, change) ? null : Changed;
    }

    private static Action<UpdateSettersBuilder<PrintOrder>> With(Shipment s) => set => set.SetProperty(o => o.CourierName, s.Courier)
        .SetProperty(o => o.TrackingNumber, s.TrackingNumber).SetProperty(o => o.TrackingUrl, s.Url);

    /// <summary>A step marked by mistake. What was written before stays in the history.</summary>
    public async Task<Result<string>> CorrectAsync(Guid id, CorrectStepRequest request, string admin, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } order) return Result<string>.Fail(NotFound);
        if (order.State != BookState.Normal) return Result<string>.Fail("This order is stopped.");
        if (request.Step < BookStep.Placed || request.Step >= order.Step) return Result<string>.Fail("Choose an earlier step.");
        if (Note(request.Reason) is not { } reason) return Result<string>.Fail("Write why the step is changed (200 letters max).");
        return Saved(order, await SaveAsync(order, new PrintOrderEvent { Kind = OrderEventKind.Correction, Step = request.Step, Note = reason }, admin, ct));
    }

    public async Task<Result<string>> ShipmentAsync(Guid id, Shipment shipment, string admin, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } order) return Result<string>.Fail(NotFound);
        if (order.Step < BookStep.Sent) return Result<string>.Fail("The book isn't sent yet.");
        var sent = await courier.SendAsync(order, shipment, ct);
        if (!sent.Succeeded) return Result<string>.Fail(sent.Messages);
        return Saved(order, await SaveAsync(order, new PrintOrderEvent
        {
            Kind = OrderEventKind.Courier, Step = order.Step, State = order.State, Note = Cut($"{sent.Data.Courier} {sent.Data.TrackingNumber}"),
        }, admin, ct, With(sent.Data)));
    }

    public async Task<Result<string>> PlaceAsync(Guid id, PlaceRequest request, string admin, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } order) return Result<string>.Fail(NotFound);
        if (order.Step is not (BookStep.Sent or BookStep.OutForDelivery) || order.State is BookState.Cancelled or BookState.Refunded)
            return Result<string>.Fail("Write where the parcel is after it is sent and before it is delivered.");
        if (Note(request.Text) is not { } text || Note(request.TextHi) is not { } hindi)
            return Result<string>.Fail("Write where the parcel is, in English and in Hindi (200 letters max).");
        return Saved(order, await SaveAsync(order,
            new PrintOrderEvent { Kind = OrderEventKind.Place, Step = order.Step, State = order.State, Note = text, NoteHi = hindi }, admin, ct));
    }

    public async Task<Result<string>> NewDateAsync(Guid id, NewDateRequest request, string admin, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } order) return Result<string>.Fail(NotFound);
        if (!BookTracking.OnTheWay(order)) return Result<string>.Fail("This order isn't on its way any more.");
        if (request.Date < PrintOrderService.Today || request.Date > PrintOrderService.Today.AddDays(180))
            return Result<string>.Fail("Choose a date from today up to 180 days ahead.");
        if (request.Date == order.ExpectedOn) return Result<string>.Fail("This is already the expected date.");
        if (!Enum.IsDefined(request.Reason)) return Result<string>.Fail("Choose why the date changes.");
        var note = Note(request.Note);
        if (note == null && (request.Reason == DateReason.Other || !string.IsNullOrWhiteSpace(request.Note)))
            return Result<string>.Fail("Write the reason for the customer (200 letters max).");
        return Saved(order, await SaveAsync(order,
            new PrintOrderEvent { Kind = OrderEventKind.NewDate, Step = order.Step, NewDate = request.Date, Reason = request.Reason, Note = note },
            admin, ct, s => s.SetProperty(o => o.ExpectedOn, (DateOnly?)request.Date)));
    }

    // ───────────── When something goes wrong ─────────────

    /// <summary>"Refunded" only writes it down: the money itself is returned on the payment company's page.</summary>
    public async Task<Result<string>> StateAsync(Guid id, StateRequest request, string admin, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } order) return Result<string>.Fail(NotFound);
        if (Note(request.Note) is not { } note) return Result<string>.Fail("Write what happened (200 letters max).");
        var step = order.Step;
        var allowed = (order.State, request.State) switch
        {
            (BookState.Normal, BookState.Cancelled) => step < BookStep.Sent,
            (BookState.Normal, BookState.DeliveryFailed) => step is BookStep.Sent or BookStep.OutForDelivery,
            (BookState.Normal or BookState.DeliveryFailed, BookState.Returned) => step >= BookStep.Sent,
            (BookState.Cancelled or BookState.Returned, BookState.Refunded) => true,
            (BookState.DeliveryFailed or BookState.Returned, BookState.Normal) => true,
            _ => false,
        };
        if (!allowed) return Result<string>.Fail("That isn't possible for this order now.");
        // Tried again: a returned parcel is packed here, and goes out with a new tracking number.
        if (request.State == BookState.Normal) step = order.State == BookState.Returned ? BookStep.Packed : BookStep.Sent;
        return Saved(order, await SaveAsync(order, new PrintOrderEvent { Kind = OrderEventKind.State, Step = step, State = request.State, Note = note }, admin, ct));
    }

    /// <summary>The owner cancels before printing. The admin then returns the money.</summary>
    public async Task<Result> CancelAsync(Guid tenantId, Guid orderId, CancellationToken ct)
    {
        if (await FindAsync(orderId, ct) is not { } order || order.TenantId != tenantId) return (Result)await Result.FailAsync(NotFound);
        const string late = "Printing has started, so this order can't be cancelled any more.";
        if (order.State is BookState.Cancelled or BookState.Refunded) return (Result)await Result.SuccessAsync("Your order is cancelled.");
        if (!BookTracking.OwnerMayCancel(order)) return (Result)await Result.FailAsync(late);
        // Not saved: the admin moved it on at this very moment. The owner looks again and may still cancel.
        return await SaveAsync(order, new PrintOrderEvent { Kind = OrderEventKind.State, Step = order.Step, State = BookState.Cancelled }, "owner", ct)
            ? (Result)await Result.SuccessAsync("Your order is cancelled.") : (Result)await Result.FailAsync("Your order was just updated. Please look at it again.");
    }

    private static Result<string> Saved(PrintOrder order, bool saved) =>
        saved ? Result<string>.Success(order.Number, $"Order {order.Number} saved.") : Result<string>.Fail(Changed);

    private static string? Note(string? typed) => TextTidy.LineOrNull(typed) is { Length: <= MaxNote } text ? text : null;
    private static string Cut(string text) => text.Length <= MaxNote ? text : text[..MaxNote];
}
