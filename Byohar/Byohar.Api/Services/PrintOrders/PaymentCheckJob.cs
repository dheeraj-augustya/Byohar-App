using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.PrintOrders;

/// <summary>
/// Every minute, asks the payment company about orders still waiting for payment. So an order becomes paid even
/// when the customer closed the app and the company's own message never arrived.
/// </summary>
public class PaymentCheckJob(IServiceScopeFactory scopes, ILogger<PaymentCheckJob> log) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>A page takes money until it expires; the last payment may show up a little later.</summary>
    private static readonly TimeSpan After = TimeSpan.FromHours(2);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stop);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                try
                {
                    await RunOnceAsync(stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    log.LogError(ex, "Checking unpaid orders failed");
                }
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var since = DateTime.UtcNow - After;
        var orders = await db.PrintPayments
            .Where(p => p.PaidOn == null && p.ExpiresOn > since && p.Order!.Status == PrintOrderStatus.AwaitingPayment)
            .OrderByDescending(p => p.CreatedOn).Select(p => p.OrderId).Distinct().Take(50).ToListAsync(ct);
        var payments = scope.ServiceProvider.GetRequiredService<PrintPaymentService>();
        foreach (var id in orders) await payments.CheckAsync(id, ct);
    }
}
