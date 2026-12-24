using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Notifications;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Application.Features.Notifications;

/// <summary>Weddings run on Indian time; reminders and "today" use it.</summary>
public static class WeddingClock
{
    private static readonly TimeZoneInfo India = Find();

    private static TimeZoneInfo Find()
    {
        foreach (var id in new[] { "Asia/Kolkata", "India Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* try next */ }
        }
        return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromMinutes(330), "IST", "IST");
    }

    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, India);

    /// <summary>The calendar day in India at a moment given in UTC.</summary>
    public static DateOnly DateOf(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), India));

    /// <summary>Ceremony dates are stored as UTC midnight of the calendar day.</summary>
    public static DateTime TodayAsStoredDate
    {
        get
        {
            var n = Now;
            return new DateTime(n.Year, n.Month, n.Day, 0, 0, 0, DateTimeKind.Utc);
        }
    }
}

public static class NotificationTexts
{
    public const string DefaultThankYou =
        "Dear {name}, thank you so much for your blessings and shagun. " +
        "Your presence made {wedding} truly special. With love, the family.";

    public static string Fill(string template, string name, string wedding) =>
        template.Replace("{name}", name).Replace("{wedding}", wedding);

    public static (string title, string body) Morning(string name, Event ceremony)
    {
        var where = string.IsNullOrWhiteSpace(ceremony.Location) ? "" : $" at {ceremony.Location.Trim()}";
        return ($"Today: {ceremony.Title}",
            $"Good morning {name}! Today is the {ceremony.Title}{where}. We can't wait to celebrate with you. " +
            "Show your guest card at the entrance.");
    }
}

internal static class NotificationWriter
{
    /// <summary>Adds the notification unless one with the same key already exists. Caller saves.</summary>
    public static async Task<bool> AddIfNew(IUnitOfWork uow, Guid guestId, NotificationKind kind,
        string title, string body, string key, CancellationToken ct)
    {
        var repo = uow.Repository<GuestNotification>();
        if (await repo.Entities().AnyAsync(n => n.DedupeKey == key, ct)) return false;
        repo.Add(new GuestNotification
        {
            Id = Guid.NewGuid(),
            GuestId = guestId,
            Kind = kind,
            Title = title,
            Body = body,
            DedupeKey = key,
        });
        return true;
    }

    /// <summary>Thank-you after a shagun entry, if the wedding has it switched on.</summary>
    public static async Task ShagunThanks(IUnitOfWork uow, ITenantContext tenant, Guid shagunId, Guid guestId,
        CancellationToken ct, string? giverName = null)
    {
        if (tenant.TenantId is not { } tenantId) return;
        var wedding = await uow.Repository<TenantEntity>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (wedding is not { ThankYouEnabled: true }) return;

        var guest = await uow.Repository<Guest>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(g => g.Id == guestId, ct);
        if (guest == null) return;

        var body = NotificationTexts.Fill(
            string.IsNullOrWhiteSpace(wedding.ThankYouTemplate) ? NotificationTexts.DefaultThankYou : wedding.ThankYouTemplate,
            string.IsNullOrWhiteSpace(giverName) ? guest.FirstName : giverName.Trim(), wedding.Name);
        await AddIfNew(uow, guest.Id, NotificationKind.ShagunThanks, "Thank you for your blessings", body,
            $"thx:{shagunId}", ct);
    }
}

// ─────────────────────────────── Settings ───────────────────────────────

public class NotificationSettings
{
    public bool MorningRemindersEnabled { get; set; } = true;
    public int ReminderHour { get; set; } = 7;
    public bool ThankYouEnabled { get; set; } = true;
    public string ThankYouTemplate { get; set; } = NotificationTexts.DefaultThankYou;
    public bool UsingDefaultTemplate { get; set; } = true;

    /// <summary>So the app can offer "use the default message" (read-only).</summary>
    public string DefaultThankYouTemplate => NotificationTexts.DefaultThankYou;
}

public class GetNotificationSettingsQuery : IRequest<Result<NotificationSettings>> { }

public class UpdateNotificationSettingsCommand : NotificationSettings, IRequest<Result<NotificationSettings>> { }

public class NotificationSettingsHandler :
    IRequestHandler<GetNotificationSettingsQuery, Result<NotificationSettings>>,
    IRequestHandler<UpdateNotificationSettingsCommand, Result<NotificationSettings>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public NotificationSettingsHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    private Task<TenantEntity?> Wedding(CancellationToken ct) =>
        _uow.Repository<TenantEntity>().Entities().FirstOrDefaultAsync(t => t.Id == _tenant.TenantId, ct);

    private static NotificationSettings ToSettings(TenantEntity t) => new()
    {
        MorningRemindersEnabled = t.MorningRemindersEnabled,
        ReminderHour = t.ReminderHour,
        ThankYouEnabled = t.ThankYouEnabled,
        ThankYouTemplate = string.IsNullOrWhiteSpace(t.ThankYouTemplate) ? NotificationTexts.DefaultThankYou : t.ThankYouTemplate,
        UsingDefaultTemplate = string.IsNullOrWhiteSpace(t.ThankYouTemplate),
    };

    public async Task<Result<NotificationSettings>> Handle(GetNotificationSettingsQuery request, CancellationToken ct)
    {
        var wedding = await Wedding(ct);
        return wedding == null
            ? Result<NotificationSettings>.Fail("Wedding not found.")
            : Result<NotificationSettings>.Success(ToSettings(wedding));
    }

    public async Task<Result<NotificationSettings>> Handle(UpdateNotificationSettingsCommand request, CancellationToken ct)
    {
        var wedding = await Wedding(ct);
        if (wedding == null) return Result<NotificationSettings>.Fail("Wedding not found.");

        var template = request.ThankYouTemplate?.Trim() ?? string.Empty;
        if (request.ReminderHour is < 5 or > 11)
            return Result<NotificationSettings>.Fail("Choose a reminder time between 5 AM and 11 AM.");
        if (template.Length > 600)
            return Result<NotificationSettings>.Fail("Thank-you message is too long (600 characters max).");
        if (request.ThankYouEnabled && template.Length > 0 && template.Length < 10)
            return Result<NotificationSettings>.Fail("Thank-you message is too short.");

        wedding.MorningRemindersEnabled = request.MorningRemindersEnabled;
        wedding.ReminderHour = request.ReminderHour;
        wedding.ThankYouEnabled = request.ThankYouEnabled;
        // Saving the default text (or nothing) keeps following the default.
        wedding.ThankYouTemplate = template.Length == 0 || template == NotificationTexts.DefaultThankYou ? null : template;
        await _uow.SaveAsync(ct);

        return Result<NotificationSettings>.Success(ToSettings(wedding), "Notification settings saved.");
    }
}

// ─────────────────────────────── Morning reminders ───────────────────────────────

/// <summary>
/// Creates today's ceremony reminders for the current wedding. The scheduler sends it each
/// morning; the owner can also send it right away (<see cref="Force"/>).
/// </summary>
public class SendMorningRemindersCommand : IRequest<Result<int>>
{
    public bool Force { get; set; }
}

public class SendMorningRemindersCommandHandler : IRequestHandler<SendMorningRemindersCommand, Result<int>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public SendMorningRemindersCommandHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<int>> Handle(SendMorningRemindersCommand request, CancellationToken ct)
    {
        var wedding = await _uow.Repository<TenantEntity>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId, ct);
        if (wedding == null) return Result<int>.Fail("Wedding not found.");

        if (!request.Force && (!wedding.MorningRemindersEnabled || WeddingClock.Now.Hour < wedding.ReminderHour))
            return Result<int>.Success(0);

        var today = WeddingClock.TodayAsStoredDate;
        var ceremonies = await _uow.Repository<Event>().Entities().AsNoTracking()
            .Where(e => e.IsActive && e.Date >= today && e.Date < today.AddDays(1))
            .ToListAsync(ct);
        if (ceremonies.Count == 0)
            return request.Force
                ? Result<int>.Fail("There is no ceremony today, so there is nothing to remind guests about.")
                : Result<int>.Success(0);

        var created = 0;
        foreach (var ceremony in ceremonies)
        {
            var guests = await _uow.Repository<Guest>().Entities().AsNoTracking()
                .Where(g => g.IsActive && g.EventId == ceremony.Id)
                .Select(g => new { g.Id, g.FirstName })
                .ToListAsync(ct);
            foreach (var g in guests)
            {
                var (title, body) = NotificationTexts.Morning(g.FirstName, ceremony);
                if (await NotificationWriter.AddIfNew(_uow, g.Id, NotificationKind.MorningReminder, title, body,
                        $"rem:{ceremony.Id}:{g.Id}", ct))
                    created++;
            }
        }

        if (created > 0) await _uow.SaveAsync(ct);
        return Result<int>.Success(created, created == 0
            ? "Today's reminders were already sent."
            : $"Sent {created} reminder{(created == 1 ? "" : "s")}.");
    }
}

// ─────────────────────────────── Owner outbox ───────────────────────────────

public class NotificationResponse
{
    public Guid Id { get; set; }
    public NotificationKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string? MobileNumber { get; set; }
    public string? CardCode { get; set; }
    public DateTime CreatedOn { get; set; }
    public DateTime? ReadOn { get; set; }
    public DateTime? SharedOn { get; set; }
}

public class GetNotificationsQuery : IRequest<Result<List<NotificationResponse>>>
{
    public NotificationKind? Kind { get; set; }
}

public class GetNotificationsQueryHandler : IRequestHandler<GetNotificationsQuery, Result<List<NotificationResponse>>>
{
    private readonly IUnitOfWork _uow;

    public GetNotificationsQueryHandler(IUnitOfWork uow) => _uow = uow;

    public async Task<Result<List<NotificationResponse>>> Handle(GetNotificationsQuery request, CancellationToken ct)
    {
        var query = _uow.Repository<GuestNotification>().Entities().AsNoTracking();
        if (request.Kind != null) query = query.Where(n => n.Kind == request.Kind);

        var items = await query
            .OrderByDescending(n => n.CreatedOn)
            .Take(500)
            .Select(n => new NotificationResponse
            {
                Id = n.Id,
                Kind = n.Kind,
                Title = n.Title,
                Body = n.Body,
                GuestId = n.GuestId,
                GuestName = n.Guest != null ? (n.Guest.FirstName + " " + n.Guest.LastName).Trim() : "",
                MobileNumber = n.Guest != null ? n.Guest.MobileNumber : null,
                CardCode = n.Guest != null ? n.Guest.CardCode : null,
                CreatedOn = n.CreatedOn,
                ReadOn = n.ReadOn,
                SharedOn = n.SharedOn,
            })
            .ToListAsync(ct);

        return Result<List<NotificationResponse>>.Success(items);
    }
}

/// <summary>Owner forwarded the message on WhatsApp.</summary>
public class MarkNotificationSharedCommand : IRequest<Result<DateTime?>>
{
    public Guid Id { get; set; }
}

public class MarkNotificationSharedCommandHandler : IRequestHandler<MarkNotificationSharedCommand, Result<DateTime?>>
{
    private readonly IUnitOfWork _uow;

    public MarkNotificationSharedCommandHandler(IUnitOfWork uow) => _uow = uow;

    public async Task<Result<DateTime?>> Handle(MarkNotificationSharedCommand request, CancellationToken ct)
    {
        var repo = _uow.Repository<GuestNotification>();
        var n = await repo.Entities().FirstOrDefaultAsync(x => x.Id == request.Id, ct);
        if (n == null) return Result<DateTime?>.Fail("Message not found.");
        n.SharedOn ??= DateTime.UtcNow;
        repo.Update(n);
        await _uow.SaveAsync(ct);
        return Result<DateTime?>.Success(n.SharedOn);
    }
}

// ─────────────────────────────── Guest inbox ───────────────────────────────

public class GuestMessage
{
    public Guid Id { get; set; }
    public NotificationKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime CreatedOn { get; set; }
    public bool Read { get; set; }
}

public class GetGuestMessagesQuery : IRequest<Result<List<GuestMessage>>>
{
    public string CardCode { get; set; } = string.Empty;
}

public class GetGuestMessagesQueryHandler : IRequestHandler<GetGuestMessagesQuery, Result<List<GuestMessage>>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public GetGuestMessagesQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<List<GuestMessage>>> Handle(GetGuestMessagesQuery request, CancellationToken ct)
    {
        var me = await InviteLookups.ResolveCard(_uow, _tenant, request.CardCode, ct);
        if (me == null) return Result<List<GuestMessage>>.Fail(InviteLookups.CardNotFound);

        var items = await _uow.Repository<GuestNotification>().Entities().AsNoTracking()
            .Where(n => n.GuestId == me.Id)
            .OrderByDescending(n => n.CreatedOn)
            .Take(50)
            .Select(n => new GuestMessage
            {
                Id = n.Id,
                Kind = n.Kind,
                Title = n.Title,
                Body = n.Body,
                CreatedOn = n.CreatedOn,
                Read = n.ReadOn != null,
            })
            .ToListAsync(ct);
        return Result<List<GuestMessage>>.Success(items);
    }
}

public class MarkGuestMessagesReadCommand : IRequest<Result<int>>
{
    public Guid[] Ids { get; set; } = [];
    public string CardCode { get; set; } = string.Empty;
}

public class MarkGuestMessagesReadCommandHandler : IRequestHandler<MarkGuestMessagesReadCommand, Result<int>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public MarkGuestMessagesReadCommandHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<int>> Handle(MarkGuestMessagesReadCommand request, CancellationToken ct)
    {
        var me = await InviteLookups.ResolveCard(_uow, _tenant, request.CardCode, ct);
        if (me == null) return Result<int>.Fail(InviteLookups.CardNotFound);

        var repo = _uow.Repository<GuestNotification>();
        if (request.Ids is not { Length: > 0 and <= 50 })
            return Result<int>.Fail("Choose up to 50 displayed messages.");
        var unread = await repo.Entities()
            .Where(n => n.GuestId == me.Id && n.ReadOn == null && request.Ids.Contains(n.Id))
            .ToListAsync(ct);
        foreach (var n in unread)
        {
            n.ReadOn = DateTime.UtcNow;
            repo.Update(n);
        }
        if (unread.Count > 0) await _uow.SaveAsync(ct);
        return Result<int>.Success(unread.Count);
    }
}
