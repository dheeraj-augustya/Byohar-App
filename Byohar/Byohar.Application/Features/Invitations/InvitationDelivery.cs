using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Notifications;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Application.Features.Invitations;

/// <summary>
/// Automatic WhatsApp delivery from the business number. Claims persist before sending. Reconcile uncertain outcomes before retrying.
/// </summary>
public static class InvitationDelivery
{
    /// <summary>Automatic tries per message before giving up (the owner can still send by hand).</summary>
    public const int MaxAttempts = 3;

    /// <summary>
    /// Sends invitations to active guests who haven't had one. The automatic job skips guests who
    /// joined by QR at the venue (they're already there) and those that failed too often.
    /// </summary>
    public static async Task<(int Sent, int Failed)> SendPendingInvitations(IUnitOfWork uow, IInvitationLinks links,
        IWhatsAppSender sender, bool includeSelfRegistered, int max, CancellationToken ct, bool automaticJob = false)
    {
        var repo = uow.Repository<Guest>();
        var today = Notifications.WeddingClock.TodayAsStoredDate;
        var pending = await repo.Entities()
            .Include(g => g.InvitedBy)
            .Where(g => g.IsActive && g.InvitationSentOn == null && g.InvitationClaimId == null
                        && g.MobileNumber != null && g.MobileNumber != ""
                        && (includeSelfRegistered || !g.SelfRegistered)
                        // The job never invites to a ceremony that's already over, nor retries forever.
                        // nor sends to families uploaded with "I'll send invitations myself".
                        && (!automaticJob || (!g.InvitationOnHold && g.InvitationAttempts < MaxAttempts
                                              && g.Event!.Date >= today)))
            .OrderBy(g => g.CreatedOn)
            .Take(max)
            .ToListAsync(ct);

        int sent = 0, failed = 0;
        foreach (var guest in pending)
        {
            var to = WhatsAppNumber.Normalize(guest.MobileNumber);
            var invitation = await InvitationComposer.ForGuest(uow, links, guest, ct);
            if (invitation == null) break; // no design at all: nothing can be sent

            guest.InvitationClaimId = Guid.NewGuid();
            try
            {
                await uow.SaveAsync(ct);
            }
            catch (DbUpdateConcurrencyException conflict)
            {
                foreach (var entry in conflict.Entries) await entry.ReloadAsync(ct);
                continue;
            }

            var result = to == null
                ? WhatsAppSendResult.Failed("Not a valid mobile number")
                : await InvitationComposer.SendAutomatically(sender, to, invitation.Model, ct);
            if (!result.Uncertain) guest.InvitationClaimId = null;
            if (result.Sent)
            {
                guest.InvitationSentOn = DateTime.UtcNow;
                guest.InvitationOnHold = false;
                sent++;
            }
            else
            {
                guest.InvitationAttempts = to == null ? MaxAttempts : guest.InvitationAttempts + 1;
                failed++;
            }
            repo.Update(guest);
            await uow.SaveAsync(ct);
        }
        return (sent, failed);
    }

    /// <summary>Delivers reminders and thank-yous created in the last day that haven't gone out yet.</summary>
    public static async Task<(int Sent, int Failed)> DeliverNotifications(IUnitOfWork uow, IInvitationLinks links,
        IWhatsAppSender sender, int max, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-1);
        var repo = uow.Repository<GuestNotification>();
        var pending = await repo.Entities()
            .Include(n => n.Guest)
            .Where(n => n.DeliveredOn == null && n.DeliveryClaimId == null && n.DeliveryAttempts < MaxAttempts && n.CreatedOn >= since
                        && n.Guest != null && n.Guest.IsActive
                        && n.Guest.MobileNumber != null && n.Guest.MobileNumber != "")
            .OrderBy(n => n.CreatedOn)
            .Take(max)
            .ToListAsync(ct);

        int sent = 0, failed = 0;
        foreach (var n in pending)
        {
            var guest = n.Guest!;
            var to = WhatsAppNumber.Normalize(guest.MobileNumber);
            guest.CardCode ??= ShortCode.New(12);

            n.DeliveryClaimId = Guid.NewGuid();
            try
            {
                await uow.SaveAsync(ct);
            }
            catch (DbUpdateConcurrencyException conflict)
            {
                foreach (var entry in conflict.Entries) await entry.ReloadAsync(ct);
                continue;
            }

            var result = to == null
                ? WhatsAppSendResult.Failed("Not a valid mobile number")
                : await sender.SendAsync(new WhatsAppTemplateMessage(to,
                    n.Kind == NotificationKind.MorningReminder ? WhatsAppTemplateKind.Reminder : WhatsAppTemplateKind.ThankYou,
                    [guest.FirstName, OneLine(n.Body), links.Card(guest.CardCode)]), ct);

            if (!result.Uncertain) n.DeliveryClaimId = null;
            if (result.Sent)
            {
                n.DeliveredOn = DateTime.UtcNow;
                n.DeliveryError = null;
                sent++;
            }
            else
            {
                n.DeliveryAttempts = to == null ? MaxAttempts : n.DeliveryAttempts + 1;
                n.DeliveryError = Trim(result.Error, 300);
                failed++;
            }
            repo.Update(n);
            await uow.SaveAsync(ct);
        }
        return (sent, failed);
    }

    /// <summary>WhatsApp template values can't contain line breaks or tabs.</summary>
    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string? Trim(string? text, int max) => text == null || text.Length <= max ? text : text[..max];
}

/// <summary>
/// The background job's work for one wedding: new guests' invitations (if the owner left
/// automatic invitations on) and today's reminders and thank-yous. Does nothing without WhatsApp set up.
/// </summary>
public class DeliverGuestMessagesCommand : IRequest<Result<int>> { }

public class DeliverGuestMessagesCommandHandler : IRequestHandler<DeliverGuestMessagesCommand, Result<int>>
{
    private const int MaxPerRun = 100;

    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;
    private readonly IInvitationLinks _links;
    private readonly IWhatsAppSender _whatsApp;

    public DeliverGuestMessagesCommandHandler(IUnitOfWork uow, ITenantContext tenant, IInvitationLinks links,
        IWhatsAppSender whatsApp)
    {
        _uow = uow;
        _tenant = tenant;
        _links = links;
        _whatsApp = whatsApp;
    }

    public async Task<Result<int>> Handle(DeliverGuestMessagesCommand request, CancellationToken ct)
    {
        if (!_whatsApp.IsConfigured) return Result<int>.Success(0);

        var wedding = await _uow.Repository<TenantEntity>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId, ct);
        if (wedding == null || wedding.IsSuspended) return Result<int>.Success(0);

        var invitations = wedding.AutoSendInvitations
            ? await InvitationDelivery.SendPendingInvitations(_uow, _links, _whatsApp, includeSelfRegistered: false,
                MaxPerRun, ct, automaticJob: true)
            : (Sent: 0, Failed: 0);
        var messages = await InvitationDelivery.DeliverNotifications(_uow, _links, _whatsApp, MaxPerRun, ct);

        return Result<int>.Success(invitations.Sent + messages.Sent);
    }
}
