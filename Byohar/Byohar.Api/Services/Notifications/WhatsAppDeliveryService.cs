using Byohar.Api.Services.Tenancy;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Notifications;

/// <summary>
/// Sends guest messages on WhatsApp with no tap from the owner: new guests' invitations (for
/// weddings that left automatic invitations on) and the ceremony-morning reminders and thank-yous
/// the other jobs create. Idle when the server has no WhatsApp account set up.
/// </summary>
public class WhatsAppDeliveryService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WhatsAppDeliveryService> _log;

    public WhatsAppDeliveryService(IServiceScopeFactory scopes, ILogger<WhatsAppDeliveryService> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using (var scope = _scopes.CreateScope())
        {
            if (!scope.ServiceProvider.GetRequiredService<IWhatsAppSender>().IsConfigured)
            {
                _log.LogInformation("Automatic WhatsApp is off (no WhatsApp settings); owners send messages themselves.");
                return;
            }
        }

        try
        {
            // Let the app finish starting first, and run after the morning reminder job.
            await Task.Delay(TimeSpan.FromSeconds(40), stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                try
                {
                    await RunOnce(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _log.LogError(ex, "WhatsApp delivery run failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task RunOnce(CancellationToken ct)
    {
        List<Guid> tenantIds;
        using (var scope = _scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var since = DateTime.UtcNow.AddDays(-1);
            tenantIds = await db.Tenants.AsNoTracking()
                .Where(t => !t.IsSuspended
                            && !Byohar.Api.Services.Features.WeddingFeatureService.BlockedWeddings(db, Byohar.Domain.Entities.Tenant.WeddingFeatures.AutoMessages).Contains(t.Id)
                            && (
                    (t.AutoSendInvitations && db.Guests.Any(g => g.TenantId == t.Id && !g.IsDeleted && g.IsActive
                        && g.InvitationSentOn == null && !g.SelfRegistered && !g.InvitationOnHold
                        && g.MobileNumber != null && g.MobileNumber != ""
                        && g.InvitationAttempts < InvitationDelivery.MaxAttempts))
                    || db.GuestNotifications.Any(n => n.TenantId == t.Id && !n.IsDeleted && n.DeliveredOn == null
                        && n.DeliveryAttempts < InvitationDelivery.MaxAttempts && n.CreatedOn >= since)))
                .Select(t => t.Id)
                .ToListAsync(ct);
        }

        foreach (var tenantId in tenantIds)
        {
            var result = await WeddingScope.SendAsync(_scopes, tenantId, new DeliverGuestMessagesCommand(), ct);
            if (result.Succeeded && result.Data > 0)
                _log.LogInformation("Sent {Count} WhatsApp messages for wedding {Tenant}", result.Data, tenantId);
        }
    }
}
