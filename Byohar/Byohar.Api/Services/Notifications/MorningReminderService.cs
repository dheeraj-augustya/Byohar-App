using Byohar.Application.Features.Notifications;
using Byohar.Domain.Entities.Events;
using Byohar.Persistance.Contexts;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Notifications;

/// <summary>
/// Every few minutes, finds weddings with a ceremony today whose reminder hour has passed and
/// creates the morning reminders. Re-running is safe: each reminder has a unique key.
/// </summary>
public class MorningReminderService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MorningReminderService> _log;

    private readonly bool _anyHour;

    public MorningReminderService(IServiceScopeFactory scopes, ILogger<MorningReminderService> log, IConfiguration config)
    {
        _scopes = scopes;
        _log = log;
        // Testing only: run outside the 5 AM–1 PM window.
        _anyHour = config.GetValue<bool>("Notifications:AnyHour");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Let the app finish starting (and migrations run) first.
            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                try
                {
                    await RunOnce(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _log.LogError(ex, "Morning reminder run failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown during startup, processing or the timer wait.
        }
    }

    private async Task RunOnce(CancellationToken ct)
    {
        var hour = WeddingClock.Now.Hour;
        if (!_anyHour && (hour < 5 || hour > 13)) return; // nobody wants a "good morning" in the evening

        List<Guid> tenantIds;
        using (var scope = _scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var today = WeddingClock.TodayAsStoredDate;
            var weddingsToday = db.Set<Event>()
                .Where(e => e.IsActive && e.Date == today)
                .Select(e => EF.Property<Guid>(e, "TenantId"));
            tenantIds = await db.Tenants
                .Where(t => t.MorningRemindersEnabled && t.ReminderHour <= hour && weddingsToday.Contains(t.Id))
                .Select(t => t.Id)
                .ToListAsync(ct);
        }

        foreach (var tenantId in tenantIds)
        {
            // Repositories and the DbContext read the wedding from HttpContext.Items, so each
            // wedding gets its own scope with a background HttpContext saying which wedding it is.
            using var scope = _scopes.CreateScope();
            var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            accessor.HttpContext.Items["TenantId"] = tenantId;
            try
            {
                var result = await scope.ServiceProvider.GetRequiredService<IMediator>()
                    .Send(new SendMorningRemindersCommand(), ct);
                if (result.Succeeded && result.Data > 0)
                    _log.LogInformation("Sent {Count} morning reminders for wedding {Tenant}", result.Data, tenantId);
            }
            finally
            {
                accessor.HttpContext = null;
            }
        }
    }
}
