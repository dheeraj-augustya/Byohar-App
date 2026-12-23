using Byohar.Application.Features.Invitations;
using Byohar.Application.Extensions;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Requests;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Shagun;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Shagun;

public class ShagunRequest
{
    /// <summary>The main (invited) guest of the family.</summary>
    public Guid GuestId { get; set; }

    /// <summary>Who gave it; null = the main guest. A member the server doesn't know yet is added.</summary>
    public ShagunGiver? Giver { get; set; }

    /// <summary>Where it was given; null = the ceremony the family is invited to.</summary>
    public Guid? EventId { get; set; }

    public decimal CashAmount { get; set; }

    /// <summary>Gifts typed as one line (older apps). Ignored when <see cref="GiftItems"/> is sent.</summary>
    public string? Gifts { get; set; }

    /// <summary>Picked gifts. New names join the wedding's gift list.</summary>
    public List<ShagunGiftLine>? GiftItems { get; set; }

    public string? Notes { get; set; }
    public string? NotesHi { get; set; }
}

public class ShagunGiver
{
    /// <summary>Chosen by the app, so an entry saved offline can carry a new member.</summary>
    public Guid Id { get; set; }
    public string? Name { get; set; }
    public string? NameHi { get; set; }
    public MemberRelation Relation { get; set; }
}

public class ShagunGiftLine
{
    public Guid? GiftItemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameHi { get; set; }
    public int Quantity { get; set; } = 1;
}

public class ShagunResponse
{
    public Guid Id { get; set; }
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string? GuestNameHi { get; set; }
    public string? Relation { get; set; }
    public string? MobileNumber { get; set; }
    public string? City { get; set; }

    /// <summary>Null when the main guest gave it.</summary>
    public ShagunGiver? Giver { get; set; }

    public Guid EventId { get; set; }
    public string? EventTitle { get; set; }
    public string? EventTitleHi { get; set; }
    public decimal CashAmount { get; set; }
    public string? Gifts { get; set; }
    public string? GiftsHi { get; set; }
    public List<ShagunGiftLine> GiftItems { get; set; } = [];
    public string? Notes { get; set; }
    public string? NotesHi { get; set; }
    public DateTime ReceivedOn { get; set; }
}

public static class ShagunRules
{
    public const int MaxName = 80;
    private const int MaxText = 500;

    /// <summary>"Saree, Silver glass × 2".</summary>
    public static string Line(IEnumerable<ShagunGiftLine> gifts, bool hindi) => string.Join(", ", gifts.Select(g =>
        (hindi ? WordsIn(g.Name, g.NameHi, true) : TextTidy.Line(g.Name)) + (g.Quantity > 1 ? $" × {g.Quantity}" : "")));

    /// <summary>
    /// A person or a place. Never converted here: until the owner has said how it is written in Hindi,
    /// it is printed as typed.
    /// </summary>
    public static string NameIn(string? name, string? nameHi, bool hindi) =>
        (hindi ? TextTidy.LineOrNull(nameHi) : null) ?? TextTidy.LineOrNull(name) ?? TextTidy.Line(nameHi);

    /// <summary>Ordinary words (a gift, a relation, a note): the saved text, else converted with the word list.</summary>
    public static string WordsIn(string? name, string? nameHi, bool hindi) => hindi
        ? TextTidy.LineOrNull(nameHi) ?? Hinglish.ToHindi(TextTidy.Line(name))
        : Hinglish.ToLatin(TextTidy.LineOrNull(name) ?? TextTidy.Line(nameHi));

    public static string? Validate(ShagunRequest r)
    {
        if (r.GuestId == Guid.Empty) return "Choose the guest who gave the shagun.";
        if (r.CashAmount < 0) return "Cash amount cannot be negative.";
        if (r.CashAmount > 100_000_000) return "Cash amount looks too large.";
        if (decimal.Round(r.CashAmount, 2) != r.CashAmount)
            return "Use at most two decimal places for cash.";
        if (r.CashAmount == 0 && (r.GiftItems == null ? string.IsNullOrWhiteSpace(r.Gifts) : r.GiftItems.Count == 0))
            return "Enter a cash amount or describe the gift.";
        if (r.GiftItems != null)
        {
            if (r.GiftItems.Any(g => TextTidy.Line(g.Name).Length is 0 or > MaxName || TextTidy.Line(g.NameHi).Length > MaxName))
                return "A gift name must be 1 to 80 characters.";
            if (r.GiftItems.Any(g => g.Quantity is < 1 or > 999)) return "Gift quantity must be 1 to 999.";
            if (Line(r.GiftItems, false).Length > MaxText || Line(r.GiftItems, true).Length > MaxText)
                return "That is too many gifts for one entry. Save the rest as another entry.";
        }
        else if (Clean(r.Gifts)?.Length > MaxText) return "The gift text is too long (500 characters max).";
        if (Clean(r.Notes)?.Length > MaxText || Clean(r.NotesHi)?.Length > MaxText)
            return "The note is too long (500 characters max).";
        if (r.Giver is { } giver && (giver.Id == Guid.Empty || !Enum.IsDefined(giver.Relation)
                || TextTidy.Line(giver.Name).Length > MaxName || TextTidy.Line(giver.NameHi).Length > MaxName))
            return "Check the name and relation of who gave it.";
        return null;
    }

    public static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

#region Queries

public class GetAllShagunQuery : PagedRequest, IRequest<Result<PaginatedResult<ShagunResponse>>>,
    Byohar.Application.Interfaces.Common.ITenantCachedQuery
{
    public Guid? GuestId { get; set; }
}

public class GetAllShagunQueryHandler
    : IRequestHandler<GetAllShagunQuery, Result<PaginatedResult<ShagunResponse>>>
{
    private readonly IUnitOfWork _unitOfWork;

    public GetAllShagunQueryHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<Result<PaginatedResult<ShagunResponse>>> Handle(GetAllShagunQuery request, CancellationToken ct)
    {
        var query = _unitOfWork.Repository<ShagunEntry>().Entities()
            .Where(x => x.Guest != null && !x.Guest.IsDeleted);

        if (request.GuestId.HasValue)
            query = query.Where(x => x.GuestId == request.GuestId.Value);

        if (!string.IsNullOrWhiteSpace(request.StringSearch))
        {
            var s = request.StringSearch.Trim();
            query = query.Where(x =>
                x.Guest!.FirstName.Contains(s) ||
                (x.Guest.LastName ?? "").Contains(s) ||
                (x.Guest.MobileNumber ?? "").Contains(s) ||
                (x.Guest.NameHi ?? "").Contains(s) ||
                (x.GuestMember != null && (x.GuestMember.Name.Contains(s) || (x.GuestMember.NameHi ?? "").Contains(s))) ||
                (x.Gifts ?? "").Contains(s) ||
                (x.GiftsHi ?? "").Contains(s) ||
                (x.NotesHi ?? "").Contains(s) ||
                (x.Notes ?? "").Contains(s));
        }

        var pageSize = request.PageSize <= 0 ? 50 : Math.Min(request.PageSize, 500);
        var page = request.PageNumber <= 0 ? 1 : request.PageNumber;
        var total = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(x => x.CreatedOn).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new ShagunResponse
            {
                Id = x.Id,
                GuestId = x.GuestId,
                GuestName = (x.Guest!.FirstName + " " + (x.Guest.LastName ?? "")).Trim(),
                GuestNameHi = x.Guest.NameHi,
                Relation = x.Guest.Relation,
                MobileNumber = x.Guest.MobileNumber,
                City = x.Guest.Address != null ? x.Guest.Address.City : null,
                CashAmount = x.CashAmount,
                Giver = x.GuestMember == null ? null : new ShagunGiver
                {
                    Id = x.GuestMember.Id, Name = x.GuestMember.Name, NameHi = x.GuestMember.NameHi, Relation = x.GuestMember.Relation,
                },
                EventId = x.ReceiptEventId,
                Gifts = x.Gifts,
                GiftsHi = x.GiftsHi,
                GiftItems = x.GiftItems.OrderBy(g => g.SortOrder).Select(g => new ShagunGiftLine
                {
                    GiftItemId = g.GiftItemId, Name = g.Name, NameHi = g.NameHi, Quantity = g.Quantity,
                }).ToList(),
                Notes = x.Notes,
                NotesHi = x.NotesHi,
                ReceivedOn = x.CreatedOn,
            })
            .AsNoTracking()
            .ToListAsync(ct);

        var titles = await _unitOfWork.Repository<Event>().Entities().AsNoTracking()
            .Select(e => new { e.Id, e.Title, e.TitleHi }).ToDictionaryAsync(e => e.Id, ct);
        var texts = await CardTexts.LoadAsync(_unitOfWork, ct);
        foreach (var item in items)
        {
            if (!titles.TryGetValue(item.EventId, out var ceremony)) continue;
            item.EventTitle = ceremony.Title;
            item.EventTitleHi = ceremony.TitleHi ?? FunctionNames.Hindi(ceremony.Title, texts);
        }

        return Result<PaginatedResult<ShagunResponse>>.Success(
            PaginatedResult<ShagunResponse>.Success(items, total, page, pageSize));
    }
}

#endregion

#region Commands

public class CreateShagunCommand : ShagunRequest, IRequest<Result<Guid>>
{
    /// <summary>
    /// Optional id chosen by the app. An entry saved offline is re-sent until the app hears
    /// back; if the first try did reach the server, the repeat finds this id and is not
    /// saved twice.
    /// </summary>
    public Guid? Id { get; set; }
}

public class CreateShagunCommandHandler : IRequestHandler<CreateShagunCommand, Result<Guid>>
{
    private readonly IUnitOfWork _unitOfWork;

    private readonly Byohar.Application.Interfaces.User.ITenantContext _tenant;

    public CreateShagunCommandHandler(IUnitOfWork unitOfWork, Byohar.Application.Interfaces.User.ITenantContext tenant)
    {
        _unitOfWork = unitOfWork;
        _tenant = tenant;
    }

    public async Task<Result<Guid>> Handle(CreateShagunCommand request, CancellationToken ct)
    {
        var error = ShagunRules.Validate(request);
        if (error != null) return Result<Guid>.Fail(error);

        // Tenant-filtered: a guest of another owner is simply "not found".
        if (_tenant.TenantId is not Guid weddingId) return Result<Guid>.Fail("Wedding not found.");
        await using var paymentLock = await _unitOfWork.LockWeddingAsync(weddingId, ct);
        var ceremony = await _unitOfWork.Repository<Guest>().Entities()
            .Where(x => x.Id == request.GuestId).Select(x => (Guid?)x.EventId).SingleOrDefaultAsync(ct);
        if (ceremony == null) return Result<Guid>.Fail("Guest not found.");
        if (request.EventId is { } givenAt && givenAt != Guid.Empty)
        {
            if (!await ShagunWriter.EventExistsAsync(_unitOfWork, givenAt, ct)) return Result<Guid>.Fail("Event not found.");
            ceremony = givenAt;
        }

        if (request.Id is { } clientId && clientId != Guid.Empty)
        {
            var previous = await _unitOfWork.Repository<ShagunEntry>().Entities()
                .SingleOrDefaultAsync(x => x.Id == clientId, ct);
            if (previous != null)
                return previous.GuestId == request.GuestId && previous.CashAmount == request.CashAmount
                    && previous.GuestMemberId == request.Giver?.Id
                    && previous.Gifts == ShagunRules.Clean(request.GiftItems == null ? request.Gifts : ShagunRules.Line(request.GiftItems, false))
                    && previous.Notes == ShagunRules.Clean(request.Notes)
                    ? Result<Guid>.Success(clientId, "Shagun saved.")
                    : Result<Guid>.Fail("This entry already exists with different details. Edit it instead.");
        }

        var entry = new ShagunEntry
        {
            Id = request.Id is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
            GuestId = request.GuestId,
            ReceiptEventId = ceremony.Value,
            CashAmount = decimal.Round(request.CashAmount, 2),
        };
        if (await ShagunWriter.ApplyAsync(_unitOfWork, entry, request, ct) is { } problem) return Result<Guid>.Fail(problem);
        _unitOfWork.Repository<ShagunEntry>().Add(entry);
        await _unitOfWork.SaveAsync(ct);

        // The guest sees a thank-you on their card. Never let it undo a saved shagun.
        var thanked = false;
        try
        {
            await Byohar.Application.Features.Notifications.NotificationWriter
                .ShagunThanks(_unitOfWork, _tenant, entry.Id, entry.GuestId, ct, entry.GuestMember?.Name);
            thanked = await _unitOfWork.SaveAsync(ct) > 0;
        }
        catch
        {
            // Thank-you is best effort; the owner can still thank them in person.
        }

        return Result<Guid>.Success(entry.Id, thanked ? "Shagun saved. Thank-you sent to their guest card." : "Shagun saved.");
    }
}

public class UpdateShagunCommand : ShagunRequest, IRequest<Result<Guid>>
{
    public Guid Id { get; set; }
}

public class UpdateShagunCommandHandler : IRequestHandler<UpdateShagunCommand, Result<Guid>>
{
    private readonly IUnitOfWork _unitOfWork;

    public UpdateShagunCommandHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<Result<Guid>> Handle(UpdateShagunCommand request, CancellationToken ct)
    {
        var error = ShagunRules.Validate(request);
        if (error != null) return Result<Guid>.Fail(error);

        var repo = _unitOfWork.Repository<ShagunEntry>();
        var entry = await repo.Entities().Include(x => x.GiftItems).FirstOrDefaultAsync(x => x.Id == request.Id, ct);
        if (entry == null) return Result<Guid>.Fail("Shagun entry not found.");

        var guestExists = await _unitOfWork.Repository<Guest>().Entities()
            .AnyAsync(x => x.Id == request.GuestId, ct);
        if (!guestExists) return Result<Guid>.Fail("Guest not found.");

        if (request.EventId is { } givenAt && givenAt != Guid.Empty && givenAt != entry.ReceiptEventId)
        {
            if (!await ShagunWriter.EventExistsAsync(_unitOfWork, givenAt, ct)) return Result<Guid>.Fail("Event not found.");
            entry.ReceiptEventId = givenAt;
        }

        entry.GuestId = request.GuestId;
        entry.CashAmount = decimal.Round(request.CashAmount, 2);
        if (await ShagunWriter.ApplyAsync(_unitOfWork, entry, request, ct) is { } problem) return Result<Guid>.Fail(problem);
        repo.Update(entry);
        await _unitOfWork.SaveAsync(ct);

        return Result<Guid>.Success(entry.Id, "Shagun updated.");
    }
}

public class DeleteShagunCommand : IRequest<Result<Guid>>
{
    public Guid Id { get; set; }
}

public class DeleteShagunCommandHandler : IRequestHandler<DeleteShagunCommand, Result<Guid>>
{
    private readonly IUnitOfWork _unitOfWork;

    public DeleteShagunCommandHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<Result<Guid>> Handle(DeleteShagunCommand request, CancellationToken ct)
    {
        var repo = _unitOfWork.Repository<ShagunEntry>();
        var entry = await repo.Entities().FirstOrDefaultAsync(x => x.Id == request.Id, ct);
        if (entry == null) return Result<Guid>.Fail("Shagun entry not found.");

        // Soft delete keeps an audit trail of money records.
        entry.IsDeleted = true;
        entry.DeletedOn = DateTime.UtcNow;
        repo.Update(entry);
        await _unitOfWork.SaveAsync(ct);

        return Result<Guid>.Success(entry.Id, "Shagun entry removed.");
    }
}

#endregion
