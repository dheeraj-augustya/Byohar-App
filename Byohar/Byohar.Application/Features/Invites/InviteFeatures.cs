using System.Text.RegularExpressions;
using Byohar.Application.Extensions;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Application.Features.Invites;

// ─────────────────────────────── Responses ───────────────────────────────

public class InviteResponse
{
    public string InviteCode { get; set; } = string.Empty;
    public string WeddingName { get; set; } = string.Empty;
    public int JoinedViaQr { get; set; }
}

public class CeremonyInfo
{
    public string Title { get; set; } = string.Empty;
    public DateTime Date { get; set; }

    /// <summary>India time; null when the owner hasn't set one.</summary>
    public TimeOnly? StartTime { get; set; }
    public string? Location { get; set; }
    public string? Description { get; set; }
}

public class PublicWeddingResponse
{
    public string WeddingName { get; set; } = string.Empty;
    public List<CeremonyInfo> Ceremonies { get; set; } = new();
}

public class InviterOption
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Relation { get; set; }
    public string? Ceremony { get; set; }
}

public class JoinWeddingResponse
{
    public string CardCode { get; set; } = string.Empty;
    public bool AlreadyRegistered { get; set; }
}

public class GuestCardResponse
{
    public string Name { get; set; } = string.Empty;
    public int TotalMembers { get; set; }
    public string? Relation { get; set; }
    public string? InvitedByName { get; set; }
    public string? Ceremony { get; set; }
    public string WeddingName { get; set; } = string.Empty;
    public DateTime? ArrivedOn { get; set; }
    public int FamiliesArrived { get; set; }
    public List<CeremonyInfo> Ceremonies { get; set; } = new();
}

public class GuestDirectoryItem
{
    public string Name { get; set; } = string.Empty;
    public string? Relation { get; set; }
    public string? InvitedByName { get; set; }
    public bool Arrived { get; set; }
}

// ─────────────────────────────── Shared lookups ───────────────────────────────

internal static class InviteLookups
{
    public const string WeddingNotFound = "This invite link is not valid. Please ask the family for the latest QR code.";
    public const string CardNotFound = "This guest card was not found.";

    public static string FullName(Guest g) => $"{g.FirstName} {g.LastName}".Trim();

    /// <summary>Finds the wedding for a QR invite code and scopes the request to it.</summary>
    public static async Task<TenantEntity?> ResolveInvite(
        IUnitOfWork uow, ITenantContext tenant, string? code, CancellationToken ct)
    {
        code = code?.Trim().ToLowerInvariant();
        if (!ShortCode.LooksValid(code)) return null;
        var wedding = await uow.Repository<TenantEntity>().Entities()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.InviteCode == code, ct);
        if (wedding != null) tenant.Use(wedding.Id);
        return wedding;
    }

    /// <summary>Finds an active guest by their private card code and scopes the request to their wedding.</summary>
    public static async Task<Guest?> ResolveCard(
        IUnitOfWork uow, ITenantContext tenant, string? cardCode, CancellationToken ct)
    {
        cardCode = cardCode?.Trim().ToLowerInvariant();
        if (!ShortCode.LooksValid(cardCode)) return null;
        var guest = await uow.Repository<Guest>().Entities(false) // card code is unique across weddings; tenant comes from the guest found
            .Include(g => g.Event)
            .Include(g => g.InvitedBy)
            .FirstOrDefaultAsync(g => g.CardCode == cardCode && g.IsActive, ct);
        if (guest != null) tenant.Use(guest.TenantId);
        return guest;
    }

    public static Task<List<CeremonyInfo>> Ceremonies(IUnitOfWork uow, CancellationToken ct) =>
        uow.Repository<Event>().Entities()
            .AsNoTracking()
            .Where(e => e.IsActive)
            .OrderBy(e => e.Date).ThenBy(e => e.StartTime == null).ThenBy(e => e.StartTime)
            .Select(e => new CeremonyInfo
            {
                Title = e.Title,
                Date = e.Date,
                StartTime = e.StartTime,
                Location = e.Location,
                Description = e.Description,
            })
            .ToListAsync(ct);

    public static async Task<string> WeddingName(IUnitOfWork uow, Guid tenantId, CancellationToken ct) =>
        await uow.Repository<TenantEntity>().Entities().AsNoTracking()
            .Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(ct) ?? "Wedding";

    /// <summary>Case-insensitive "contains" on first name, last name or the full name.</summary>
    public static IQueryable<Guest> NameMatches(IQueryable<Guest> query, string q) =>
        query.Where(g => g.FirstName.Contains(q) || g.LastName.Contains(q)
                         || (g.FirstName + " " + g.LastName).Contains(q));
}

// ─────────────────────────────── Owner: QR invite ───────────────────────────────

/// <summary>The owner's QR invite; creates the code the first time it is asked for.</summary>
public class GetInviteQuery : IRequest<Result<InviteResponse>>
{
    public bool Regenerate { get; set; }
}

public class GetInviteQueryHandler : IRequestHandler<GetInviteQuery, Result<InviteResponse>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public GetInviteQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<InviteResponse>> Handle(GetInviteQuery request, CancellationToken ct)
    {
        if (_tenant.TenantId is not { } tenantId)
            return Result<InviteResponse>.Fail("Please sign in again.");

        var wedding = await _uow.Repository<TenantEntity>().Entities()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (wedding == null)
            return Result<InviteResponse>.Fail("Wedding not found.");

        var changed = false;
        if (request.Regenerate || string.IsNullOrEmpty(wedding.InviteCode))
        {
            wedding.InviteCode = ShortCode.New(10);
            changed = true;
        }

        // Guests added before cards existed get their private card code now.
        var withoutCard = await _uow.Repository<Guest>().Entities()
            .Where(g => g.CardCode == null).ToListAsync(ct);
        foreach (var guest in withoutCard)
        {
            guest.CardCode = ShortCode.New(12);
            changed = true;
        }

        if (changed) await _uow.SaveAsync(ct);

        var joined = await _uow.Repository<Guest>().Entities()
            .CountAsync(g => g.SelfRegistered && g.IsActive, ct);

        return Result<InviteResponse>.Success(new InviteResponse
        {
            InviteCode = wedding.InviteCode!,
            WeddingName = wedding.Name,
            JoinedViaQr = joined,
        });
    }
}

// ─────────────────────────────── Public: wedding landing ───────────────────────────────

public class GetPublicWeddingQuery : IRequest<Result<PublicWeddingResponse>>
{
    public string Code { get; set; } = string.Empty;
}

public class GetPublicWeddingQueryHandler : IRequestHandler<GetPublicWeddingQuery, Result<PublicWeddingResponse>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;
    private readonly Byohar.Application.Interfaces.Common.ITenantCache _cache;

    public GetPublicWeddingQueryHandler(IUnitOfWork uow, ITenantContext tenant,
        Byohar.Application.Interfaces.Common.ITenantCache cache)
    {
        _uow = uow;
        _tenant = tenant;
        _cache = cache;
    }

    public async Task<Result<PublicWeddingResponse>> Handle(GetPublicWeddingQuery request, CancellationToken ct)
    {
        var wedding = await InviteLookups.ResolveInvite(_uow, _tenant, request.Code, ct);
        if (wedding == null) return Result<PublicWeddingResponse>.Fail(InviteLookups.WeddingNotFound);

        // Every guest scanning the QR asks for the same page: cache it per wedding.
        // Editing a ceremony or the wedding clears it (ApplicationDbContext.SaveChangesAsync).
        var page = await _cache.GetOrCreateAsync(wedding.Id, "public-wedding", async token =>
            new PublicWeddingResponse
            {
                WeddingName = wedding.Name,
                Ceremonies = await InviteLookups.Ceremonies(_uow, token),
            }, TimeSpan.FromMinutes(30), ct: ct);

        return Result<PublicWeddingResponse>.Success(page);
    }
}

// ─────────────────────────────── Public: who invited you? ───────────────────────────────

public class SearchInvitersQuery : IRequest<Result<List<InviterOption>>>
{
    public string Code { get; set; } = string.Empty;
    public string? Q { get; set; }
}

public class SearchInvitersQueryHandler : IRequestHandler<SearchInvitersQuery, Result<List<InviterOption>>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public SearchInvitersQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<List<InviterOption>>> Handle(SearchInvitersQuery request, CancellationToken ct)
    {
        var wedding = await InviteLookups.ResolveInvite(_uow, _tenant, request.Code, ct);
        if (wedding == null) return Result<List<InviterOption>>.Fail(InviteLookups.WeddingNotFound);

        var q = request.Q?.Trim() ?? string.Empty;
        // Two letters minimum, so the whole guest list can't be read in one request.
        if (q.Length < 2) return Result<List<InviterOption>>.Success(new List<InviterOption>());

        var matches = await InviteLookups.NameMatches(
                _uow.Repository<Guest>().Entities().AsNoTracking().Where(g => g.IsActive), q)
            .OrderBy(g => g.SelfRegistered).ThenBy(g => g.FirstName)
            .Take(8)
            .Select(g => new InviterOption
            {
                Id = g.Id,
                Name = (g.FirstName + " " + g.LastName).Trim(),
                Relation = g.Relation,
                Ceremony = g.Event != null ? g.Event.Title : null,
            })
            .ToListAsync(ct);

        return Result<List<InviterOption>>.Success(matches);
    }
}

// ─────────────────────────────── Public: register via QR ───────────────────────────────

public class JoinWeddingCommand : IRequest<Result<JoinWeddingResponse>>
{
    public string Code { get; set; } = string.Empty;

    /// <summary>The guest who invited them; not used with <see cref="InvitedByFamily"/>.</summary>
    public Guid InviterId { get; set; }

    /// <summary>"Invited by the family": the couple's family invited them directly, not another guest.</summary>
    public bool InvitedByFamily { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string? LastName { get; set; }
    public string? MobileNumber { get; set; }
    public int TotalMembers { get; set; } = 1;
    public bool ArrivedNow { get; set; } = true;
}

public class JoinWeddingCommandHandler : IRequestHandler<JoinWeddingCommand, Result<JoinWeddingResponse>>
{
    private static readonly Regex Mobile = new(@"^\+?[0-9]{10,15}$");
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    private readonly Byohar.Application.Interfaces.Billing.ISubscriptionGuard _guard;

    public JoinWeddingCommandHandler(IUnitOfWork uow, ITenantContext tenant,
        Byohar.Application.Interfaces.Billing.ISubscriptionGuard guard)
    {
        _uow = uow;
        _tenant = tenant;
        _guard = guard;
    }

    public async Task<Result<JoinWeddingResponse>> Handle(JoinWeddingCommand request, CancellationToken ct)
    {
        var wedding = await InviteLookups.ResolveInvite(_uow, _tenant, request.Code, ct);
        if (wedding == null) return Result<JoinWeddingResponse>.Fail(InviteLookups.WeddingNotFound);

        var first = TextTidy.Line(request.FirstName);
        var last = TextTidy.Line(request.LastName);
        var mobile = string.IsNullOrWhiteSpace(request.MobileNumber)
            ? null : Regex.Replace(request.MobileNumber, @"[\s-]", "");

        var errors = new List<string>();
        if (first.Length < 2) errors.Add("Please enter your name.");
        if (first.Length > 100 || last.Length > 100) errors.Add("Name is too long.");
        if (request.TotalMembers is < 1 or > 50) errors.Add("Family members must be between 1 and 50.");
        if (mobile != null && !Mobile.IsMatch(mobile)) errors.Add("Enter a valid mobile number.");
        if (!request.InvitedByFamily && request.InviterId == Guid.Empty) errors.Add("Please choose who invited you.");
        if (errors.Count > 0) return Result<JoinWeddingResponse>.Fail(errors);

        var guests = _uow.Repository<Guest>();
        await using var capacity = await _uow.LockWeddingAsync(wedding.Id, ct);
        var inviter = request.InvitedByFamily ? null : await guests.Entities()
            .FirstOrDefaultAsync(g => g.Id == request.InviterId && g.IsActive, ct);
        if (inviter == null && !request.InvitedByFamily)
            return Result<JoinWeddingResponse>.Fail("Please choose who invited you from the list.");

        // Scanning twice (or a family member scanning again) returns the same card.
        var sameName = guests.Entities().Where(g => g.FirstName == first && g.LastName == last);
        var existing = inviter != null
            ? await sameName.FirstOrDefaultAsync(g => g.InvitedByGuestId == inviter.Id, ct)
            : (await sameName.Where(g => g.InvitedByGuestId == null && g.IsActive).ToListAsync(ct))
                .FirstOrDefault(g => IsSameDirectGuest(g, mobile));
        if (existing != null)
        {
            existing.CardCode ??= ShortCode.New(12);
            if (request.ArrivedNow) existing.ArrivedOn ??= DateTime.UtcNow;
            guests.Update(existing);
            await _uow.SaveAsync(ct);
            return Result<JoinWeddingResponse>.Success(
                new JoinWeddingResponse { CardCode = existing.CardCode, AlreadyRegistered = true },
                "Welcome back!");
        }

        if (await _guard.CanAddFamilyAsync(wedding.Id, byGuest: true, ct) is { } limit)
            return Result<JoinWeddingResponse>.Fail(limit);

        // A guest belongs to a ceremony: the inviter's, else the next one (or the last, when all are over).
        var eventId = inviter?.EventId ?? await DirectCeremonyAsync(ct);
        if (eventId is not { } ceremony)
            return Result<JoinWeddingResponse>.Fail("The family hasn't added any ceremony yet. Please ask them, then try again.");

        var guest = new Guest
        {
            Id = Guid.NewGuid(),
            EventId = ceremony,
            FirstName = first,
            LastName = last,
            MobileNumber = mobile,
            TotalMembers = request.TotalMembers,
            InvitedByGuestId = inviter?.Id,
            SelfRegistered = true,
            IsActive = true,
            CardCode = ShortCode.New(12),
            ArrivedOn = request.ArrivedNow ? DateTime.UtcNow : null,
        };
        guests.Add(guest);
        await _uow.SaveAsync(ct);

        return Result<JoinWeddingResponse>.Success(
            new JoinWeddingResponse { CardCode = guest.CardCode },
            "You're on the guest list!");
    }

    /// <summary>
    /// Two families invited directly can share a name, and a card is private. So a card is given again only
    /// when the mobile number agrees too, or when neither time a number was given.
    /// </summary>
    private static bool IsSameDirectGuest(Guest guest, string? mobile)
    {
        static string Last10(string? number)
        {
            var digits = Regex.Replace(number ?? "", "[^0-9]", "");
            return digits.Length > 10 ? digits[^10..] : digits;
        }
        var (theirs, given) = (Last10(guest.MobileNumber), Last10(mobile));
        return theirs == given && (given.Length > 0 || guest.SelfRegistered);
    }

    private async Task<Guid?> DirectCeremonyAsync(CancellationToken ct)
    {
        var today = DateTime.UtcNow.AddHours(5.5).Date; // Ceremony days are India's.
        var days = await _uow.Repository<Event>().Entities().AsNoTracking()
            .Where(e => e.IsActive).OrderBy(e => e.Date).ThenBy(e => e.StartTime)
            .Select(e => new { e.Id, e.Date }).ToListAsync(ct);
        return (days.FirstOrDefault(d => d.Date.Date >= today) ?? days.LastOrDefault())?.Id;
    }
}

// ─────────────────────────────── Public: digital guest card ───────────────────────────────

public class GetGuestCardQuery : IRequest<Result<GuestCardResponse>>
{
    public string CardCode { get; set; } = string.Empty;
}

public class GetGuestCardQueryHandler : IRequestHandler<GetGuestCardQuery, Result<GuestCardResponse>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public GetGuestCardQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<GuestCardResponse>> Handle(GetGuestCardQuery request, CancellationToken ct)
    {
        var guest = await InviteLookups.ResolveCard(_uow, _tenant, request.CardCode, ct);
        if (guest == null) return Result<GuestCardResponse>.Fail(InviteLookups.CardNotFound);

        var arrived = await _uow.Repository<Guest>().Entities()
            .CountAsync(g => g.IsActive && g.ArrivedOn != null, ct);

        return Result<GuestCardResponse>.Success(new GuestCardResponse
        {
            Name = InviteLookups.FullName(guest),
            TotalMembers = guest.TotalMembers,
            Relation = guest.Relation,
            InvitedByName = guest.InvitedBy == null ? null : InviteLookups.FullName(guest.InvitedBy),
            Ceremony = guest.Event?.Title,
            WeddingName = await InviteLookups.WeddingName(_uow, guest.TenantId, ct),
            ArrivedOn = guest.ArrivedOn,
            FamiliesArrived = arrived,
            Ceremonies = await InviteLookups.Ceremonies(_uow, ct),
        });
    }
}

/// <summary>Guest checks themselves in from their card at the venue.</summary>
public class CardCheckInCommand : IRequest<Result<DateTime?>>
{
    public string CardCode { get; set; } = string.Empty;
}

public class CardCheckInCommandHandler : IRequestHandler<CardCheckInCommand, Result<DateTime?>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public CardCheckInCommandHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<DateTime?>> Handle(CardCheckInCommand request, CancellationToken ct)
    {
        var guest = await InviteLookups.ResolveCard(_uow, _tenant, request.CardCode, ct);
        if (guest == null) return Result<DateTime?>.Fail(InviteLookups.CardNotFound);

        guest.ArrivedOn ??= DateTime.UtcNow;
        _uow.Repository<Guest>().Update(guest);
        await _uow.SaveAsync(ct);
        return Result<DateTime?>.Success(guest.ArrivedOn, "Welcome! You're checked in.");
    }
}

/// <summary>Verified guests (holding a card) can look up other guests and whether they've arrived.</summary>
public class SearchGuestDirectoryQuery : IRequest<Result<List<GuestDirectoryItem>>>
{
    public string CardCode { get; set; } = string.Empty;
    public string? Q { get; set; }
}

public class SearchGuestDirectoryQueryHandler
    : IRequestHandler<SearchGuestDirectoryQuery, Result<List<GuestDirectoryItem>>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public SearchGuestDirectoryQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<List<GuestDirectoryItem>>> Handle(SearchGuestDirectoryQuery request, CancellationToken ct)
    {
        var me = await InviteLookups.ResolveCard(_uow, _tenant, request.CardCode, ct);
        if (me == null) return Result<List<GuestDirectoryItem>>.Fail(InviteLookups.CardNotFound);

        var q = request.Q?.Trim() ?? string.Empty;
        if (q.Length < 2) return Result<List<GuestDirectoryItem>>.Success(new List<GuestDirectoryItem>());

        // Names, relation and arrival only: phone numbers and addresses stay private to the owner.
        var items = await InviteLookups.NameMatches(
                _uow.Repository<Guest>().Entities().AsNoTracking()
                    .Where(g => g.IsActive && g.Id != me.Id), q)
            .OrderBy(g => g.FirstName)
            .Take(20)
            .Select(g => new GuestDirectoryItem
            {
                Name = (g.FirstName + " " + g.LastName).Trim(),
                Relation = g.Relation,
                InvitedByName = g.InvitedBy != null
                    ? (g.InvitedBy.FirstName + " " + g.InvitedBy.LastName).Trim() : null,
                Arrived = g.ArrivedOn != null,
            })
            .ToListAsync(ct);

        return Result<List<GuestDirectoryItem>>.Success(items);
    }
}
