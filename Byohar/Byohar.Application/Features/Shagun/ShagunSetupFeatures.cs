using System.Text.Json;
using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.Shagun;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Shagun;

/// <summary>Everything the "Add shagun" screen offers as one-tap choices. The app keeps a copy for offline use.</summary>
public class ShagunSetupResponse
{
    public List<GiftChoice> Gifts { get; set; } = [];
    public List<FamilyMemberResponse> Members { get; set; } = [];
    public List<CeremonyChoice> Ceremonies { get; set; } = [];

    /// <summary>The admin's own words (English → Hindi), so the app converts exactly like the book.</summary>
    public Dictionary<string, string> Words { get; set; } = [];
}

public class GiftChoice
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameHi { get; set; }

    /// <summary>Ceremonies (by id) this gift is usual at, for lists that haven't been used yet.</summary>
    public List<Guid> UsualAt { get; set; } = [];

    /// <summary>How often it was given, by ceremony id.</summary>
    public Dictionary<Guid, int> Uses { get; set; } = [];
}

public class FamilyMemberResponse
{
    public Guid Id { get; set; }
    public Guid GuestId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameHi { get; set; }
    public MemberRelation Relation { get; set; }
}

public class CeremonyChoice
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? TitleHi { get; set; }
    public DateTime Date { get; set; }
}

/// <summary>The gift list of a wedding, and the common gifts it starts with.</summary>
public static class GiftList
{
    public sealed record Starter(string Name, string NameHi, string? Ceremonies);

    public static readonly IReadOnlyList<Starter> Starters = JsonSerializer.Deserialize<List<Starter>>(
        InvitationDocument.Asset("shagun-gifts.json"), JsonSerializerOptions.Web)!;

    /// <summary>The same gift under another spelling of the same name ("saree" / "साड़ी").</summary>
    public static GiftItem? Find(IEnumerable<GiftItem> list, string name, string? nameHi) => list.FirstOrDefault(g =>
        string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)
        || nameHi != null && string.Equals(g.NameHi, nameHi, StringComparison.Ordinal));

    public static GiftItem New(Starter s) => new()
    {
        Id = Guid.NewGuid(), Name = s.Name, NameHi = s.NameHi, Ceremonies = s.Ceremonies,
    };
}

public class GetShagunSetupQuery : IRequest<Result<ShagunSetupResponse>> { }

public class GetShagunSetupQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    : IRequestHandler<GetShagunSetupQuery, Result<ShagunSetupResponse>>
{
    public async Task<Result<ShagunSetupResponse>> Handle(GetShagunSetupQuery request, CancellationToken ct)
    {
        if (tenant.TenantId is not { } weddingId) return Result<ShagunSetupResponse>.Fail("Wedding not found.");
        var gifts = await uow.Repository<GiftItem>().Entities().AsNoTracking().ToListAsync(ct);
        if (gifts.Count == 0) gifts = await StartAsync(weddingId, ct);

        var uses = await uow.Repository<ShagunGift>().Entities()
            .Where(g => g.GiftItemId != null && !g.ShagunEntry!.IsDeleted)
            .Select(g => new { Item = g.GiftItemId!.Value, Event = g.ShagunEntry!.ReceiptEventId })
            .ToListAsync(ct);
        var byItem = uses.GroupBy(u => u.Item)
            .ToDictionary(g => g.Key, g => g.GroupBy(u => u.Event).ToDictionary(e => e.Key, e => e.Count()));
        var events = await uow.Repository<Event>().Entities().AsNoTracking()
            .OrderBy(e => e.Date).Select(e => new { e.Id, e.Title, e.TitleHi, e.Date, e.IsActive }).ToListAsync(ct);
        var texts = await CardTexts.LoadAsync(uow, ct);
        var keys = events.ToDictionary(e => e.Id, e => FunctionNames.Keys(e.Title, texts));

        return Result<ShagunSetupResponse>.Success(new ShagunSetupResponse
        {
            Words = await uow.Repository<HindiWord>().Entities().AsNoTracking().ToDictionaryAsync(w => w.English, w => w.Hindi, ct),
            Gifts = gifts.Select(g => new GiftChoice
            {
                Id = g.Id, Name = g.Name, NameHi = g.NameHi,
                Uses = byItem.GetValueOrDefault(g.Id) ?? [],
                UsualAt = g.Ceremonies == null ? [] : events.Where(e => keys[e.Id].Any(g.Ceremonies.Split(',').Contains)).Select(e => e.Id).ToList(),
            }).ToList(),
            Members = await uow.Repository<GuestMember>().Entities().AsNoTracking()
                .Select(m => new FamilyMemberResponse { Id = m.Id, GuestId = m.GuestId, Name = m.Name, NameHi = m.NameHi, Relation = m.Relation })
                .ToListAsync(ct),
            Ceremonies = events.Where(e => e.IsActive).Select(e => new CeremonyChoice
            {
                Id = e.Id, Title = e.Title, TitleHi = e.TitleHi ?? FunctionNames.Hindi(e.Title, texts), Date = e.Date,
            }).ToList(),
        });
    }

    /// <summary>The first time only: an owner who later deletes every gift gets an empty list, not these again.</summary>
    private async Task<List<GiftItem>> StartAsync(Guid weddingId, CancellationToken ct)
    {
        await using var one = await uow.LockWeddingAsync(weddingId, ct);
        var repo = uow.Repository<GiftItem>();
        if (await repo.GetAllAsQueryable().AnyAsync(g => g.TenantId == weddingId, ct))
            return await repo.Entities().AsNoTracking().ToListAsync(ct);
        var gifts = GiftList.Starters.Select(GiftList.New).ToList();
        repo.AddRange(gifts);
        await uow.SaveAsync(ct);
        return gifts;
    }
}

// ─────────────────────────────── Gift list ───────────────────────────────

public class SaveGiftCommand : IRequest<Result<Guid>>
{
    /// <summary>Null = a new gift.</summary>
    public Guid? Id { get; set; }
    public string? Name { get; set; }
    public string? NameHi { get; set; }
}

public class SaveGiftCommandHandler(IUnitOfWork uow) : IRequestHandler<SaveGiftCommand, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(SaveGiftCommand request, CancellationToken ct)
    {
        var name = TextTidy.Line(request.Name);
        var nameHi = TextTidy.LineOrNull(request.NameHi);
        if (name.Length is 0 or > ShagunRules.MaxName || nameHi?.Length > ShagunRules.MaxName)
            return Result<Guid>.Fail("A gift name must be 1 to 80 characters.");

        var repo = uow.Repository<GiftItem>();
        var list = await repo.Entities().ToListAsync(ct);
        var same = GiftList.Find(list.Where(g => g.Id != request.Id), name, nameHi);
        if (request.Id is { } id && id != Guid.Empty)
        {
            var item = list.FirstOrDefault(g => g.Id == id);
            if (item == null) return Result<Guid>.Fail("Gift not found.");
            if (same != null) return Result<Guid>.Fail("This gift is already in your list.");
            item.Name = name;
            item.NameHi = nameHi;
            await uow.SaveAsync(ct);
            return Result<Guid>.Success(item.Id, "Gift saved.");
        }
        if (same != null) return Result<Guid>.Success(same.Id, "This gift is already in your list.");

        var added = new GiftItem { Id = Guid.NewGuid(), Name = name, NameHi = nameHi };
        repo.Add(added);
        await uow.SaveAsync(ct);
        return Result<Guid>.Success(added.Id, "Gift saved.");
    }
}

/// <summary>Takes a gift off the list. Shagun already recorded with it doesn't change.</summary>
public class DeleteGiftCommand : IRequest<Result<Guid>>
{
    public Guid Id { get; set; }
}

public class DeleteGiftCommandHandler(IUnitOfWork uow) : IRequestHandler<DeleteGiftCommand, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(DeleteGiftCommand request, CancellationToken ct)
    {
        var item = await uow.Repository<GiftItem>().Entities().FirstOrDefaultAsync(g => g.Id == request.Id, ct);
        if (item == null) return Result<Guid>.Fail("Gift not found.");
        item.IsDeleted = true;
        item.DeletedOn = DateTime.UtcNow;
        await uow.SaveAsync(ct);
        return Result<Guid>.Success(item.Id, "Gift removed from your list.");
    }
}

// ─────────────────────────────── Family members ───────────────────────────────

/// <summary>Corrects a family member's name or relation, everywhere it is shown.</summary>
public class UpdateFamilyMemberCommand : ShagunGiver, IRequest<Result<Guid>> { }

public class UpdateFamilyMemberCommandHandler(IUnitOfWork uow) : IRequestHandler<UpdateFamilyMemberCommand, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(UpdateFamilyMemberCommand request, CancellationToken ct)
    {
        var name = TextTidy.Line(request.Name);
        var nameHi = TextTidy.LineOrNull(request.NameHi);
        if (name.Length is 0 or > ShagunRules.MaxName || nameHi?.Length > ShagunRules.MaxName || !Enum.IsDefined(request.Relation))
            return Result<Guid>.Fail("Check the name and relation of who gave it.");
        var member = await uow.Repository<GuestMember>().Entities().FirstOrDefaultAsync(m => m.Id == request.Id, ct);
        if (member == null) return Result<Guid>.Fail("Family member not found.");
        member.Name = name;
        member.NameHi = nameHi;
        member.Relation = request.Relation;
        await uow.SaveAsync(ct);
        return Result<Guid>.Success(member.Id, "Family member saved.");
    }
}
