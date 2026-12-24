using System.Net;
using System.Text;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Notifications;
using Byohar.Application.Features.PrintOrders;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.Email;
using Byohar.Application.Interfaces.Payments;
using Byohar.Application.Models.Email;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Byohar.Api.Services.PrintOrders;

/// <summary>
/// Marks an order as paid. This is the only code that does, and it runs only for a payment message whose
/// signature was verified, or after asking the payment company itself. The same payment can be reported many
/// times; only the first one changes anything.
/// </summary>
public class PrintPaymentService(ApplicationDbContext db, IEmailSender email, IOptions<EmailSettings> emailSettings,
    IPaymentPages pages, ILogger<PrintPaymentService> log)
{
    /// <summary>
    /// Asks the payment company whether an unpaid order was paid after all: its message may be late, or may not
    /// reach this server.
    /// </summary>
    public async Task CheckAsync(Guid orderId, CancellationToken ct)
    {
        if (!pages.IsConfigured) return;
        var links = await db.PrintPayments.Where(p => p.OrderId == orderId && p.PaidOn == null
            && p.Order!.Status == PrintOrderStatus.AwaitingPayment).Select(p => p.LinkId).ToListAsync(ct);
        foreach (var link in links)
            if (await pages.PaidAsync(link, ct) is { } paid) await ConfirmAsync(paid, ct);
    }

    public async Task ConfirmAsync(ReceivedPayment received, CancellationToken ct)
    {
        var payment = await db.PrintPayments.AsNoTracking().Include(p => p.Order!.Items).FirstOrDefaultAsync(p => p.LinkId == received.PageId, ct);
        if (payment?.Order is not { } order)
        {
            log.LogWarning("Payment {Payment} is for page {Page}, which belongs to no print order", received.PaymentId, received.PageId);
            return;
        }
        if (received.AmountPaise != payment.AmountPaise || received.Currency != "INR")
        {
            log.LogError("Payment {Payment} for order {Order} is {Amount} {Currency} instead of {Expected} INR (in paise); not marked as paid",
                received.PaymentId, order.Number, received.AmountPaise, received.Currency, payment.AmountPaise);
            return;
        }

        var now = DateTime.UtcNow;
        // The promise counts from the day in India on which the customer paid, even if the message comes after midnight.
        var paidOn = received.PaidOn is { } at && at <= now && at >= order.CreatedOn.AddMinutes(-5) ? at : now;
        var expected = WeddingClock.DateOf(paidOn).AddDays(order.DeliveryDays);
        var step = order.Kind == PrintOrderKind.Book ? BookStep.Placed : BookStep.None;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var first = await db.PrintPayments.Where(p => p.Id == payment.Id && p.PaidOn == null)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.PaidOn, paidOn).SetProperty(p => p.PaymentId, received.PaymentId), ct);
            if (first == 0) return;
            // A cancelled order whose page was paid at the last moment is still paid for.
            var marked = await db.PrintOrders
                .Where(o => o.Id == order.Id && o.PaidOn == null && (o.Status == PrintOrderStatus.AwaitingPayment || o.Status == PrintOrderStatus.Cancelled))
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, PrintOrderStatus.Paid).SetProperty(o => o.PaidOn, paidOn)
                    .SetProperty(o => o.ExpectedOn, expected).SetProperty(o => o.Step, step), ct);
            if (marked > 0 && step != BookStep.None)
            {
                db.PrintOrderEvents.Add(new PrintOrderEvent { Id = Guid.NewGuid(), OrderId = order.Id, Step = step, OccurredOn = paidOn, By = "payment" });
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            if (marked == 0)
            {
                log.LogError("Order {Order} was paid for a second time with payment {Payment}; refund it", order.Number, received.PaymentId);
                return;
            }
        }
        log.LogInformation("Order {Order} is paid ({Payment})", order.Number, received.PaymentId);
        await SendConfirmationAsync(order, expected);
    }

    /// <summary>By email when the server has a mail account. The app always shows the same facts on the order.</summary>
    private async Task SendConfirmationAsync(PrintOrder order, DateOnly expected)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(emailSettings.Value.SmtpServer)) return;
            var to = await db.Users.AsNoTracking().Where(u => u.TenantId == order.TenantId && u.IsActive && !u.IsDeleted)
                .OrderBy(u => u.Id).Select(u => u.Email).FirstOrDefaultAsync();
            if (string.IsNullOrWhiteSpace(to)) return;
            email.SendEmail(new EmailMessage
            {
                To = to,
                Subject = $"Order {order.Number} is confirmed / ऑर्डर पक्का हो गया",
                Body = Confirmation(order, expected),
            });
        }
        catch (Exception ex)
        {
            // The order is paid either way; a failed email must not make the payment company send its message again.
            log.LogError(ex, "Could not email the confirmation of order {Order}", order.Number);
        }
    }

    internal static string Confirmation(PrintOrder order, DateOnly expected)
    {
        static string E(string text) => WebUtility.HtmlEncode(text);
        var date = expected.ToDateTime(TimeOnly.MinValue);
        var cards = new StringBuilder();
        if (order.Kind == PrintOrderKind.Book) return BookConfirmation(order, date);
        foreach (var i in order.Items)
            cards.Append($"<li>{i.Quantity} cards in {i.Language} at {ShagunBookBuilder.Rupees(i.PricePerCardInr)} each</li>");
        return $"""
            <p>Your payment is received and your printed cards are ordered.<br>आपका भुगतान मिल गया है और कार्ड का ऑर्डर पक्का है।</p>
            <p><b>Order / ऑर्डर: {order.Number}</b></p>
            <ul>{cards}</ul>
            <p>{E(order.DesignName)}, {(order.Finish == PrintFinish.GoldFoil ? "gold foil" : "standard print")}<br>
            Paid / भुगतान: <b>{ShagunBookBuilder.Rupees(order.TotalInr)}</b><br>
            Expected by / कब तक: <b>{CardDates.Full(date, CardLanguage.English)}</b> ({CardDates.Full(date, CardLanguage.Hindi)})</p>
            <p>Delivery to / पता: {E(order.DeliveryName)}, {E(order.DeliveryAddress)}, {E(order.DeliveryPin)}</p>
            """;
    }

    private static string BookConfirmation(PrintOrder order, DateTime date)
    {
        static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
        var copies = order.Items.Sum(i => i.Quantity);
        return $"""
            <p>Your payment is received and your Shagun book is ordered.<br>आपका भुगतान मिल गया है और शगुन बुक का ऑर्डर पक्का है।</p>
            <p><b>Order / ऑर्डर: {order.Number}</b></p>
            <p>{E(order.EditionName)} / {E(order.EditionNameHi)}: {copies} × {order.Pages} pages<br>
            Paid / भुगतान: <b>{ShagunBookBuilder.Rupees(order.TotalInr)}</b><br>
            Expected by / कब तक: <b>{CardDates.Full(date, CardLanguage.English)}</b> ({CardDates.Full(date, CardLanguage.Hindi)})</p>
            <p>Delivery to / पता: {E(order.DeliveryName)}, {E(order.DeliveryAddress)}, {E(order.DeliveryPin)}</p>
            """;
    }
}
