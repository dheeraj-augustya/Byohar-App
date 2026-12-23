using Byohar.Application.Extensions;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Shagun;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Shagun;

/// <summary>Puts who gave it, the gifts and the note on an entry, adding new family members and gifts on the way.</summary>
internal static class ShagunWriter
{
    public static Task<bool> EventExistsAsync(IUnitOfWork uow, Guid id, CancellationToken ct) =>
        uow.Repository<Event>().Entities().AnyAsync(e => e.Id == id, ct);

    /// <summary>Null when all went well, else what to tell the owner. Nothing is saved here.</summary>
    public static async Task<string?> ApplyAsync(IUnitOfWork uow, ShagunEntry entry, ShagunRequest request, CancellationToken ct)
    {
        if (await GiverAsync(uow, entry, request.Giver, ct) is { } problem) return problem;

        var notes = ShagunRules.Clean(request.Notes);
        // An older app sends no Hindi note: keep the saved one only while the note is the same.
        entry.NotesHi = ShagunRules.Clean(request.NotesHi) ?? (notes != null && notes == entry.Notes ? entry.NotesHi : null);
        entry.Notes = notes;

        if (request.GiftItems == null)
        {
            var typed = ShagunRules.Clean(request.Gifts);
            if (typed == entry.Gifts) return null;
            uow.Repository<ShagunGift>().DeleteRange(entry.GiftItems.ToList(), permanentDelete: true);
            entry.Gifts = typed;
            entry.GiftsHi = null;
            return null;
        }

        if (entry.GiftItems.Count > 0) uow.Repository<ShagunGift>().DeleteRange(entry.GiftItems.ToList(), permanentDelete: true);
        entry.Gifts = ShagunRules.Clean(ShagunRules.Line(request.GiftItems, false));
        entry.GiftsHi = ShagunRules.Clean(ShagunRules.Line(request.GiftItems, true));
        if (request.GiftItems.Count == 0) return null;

        var list = await uow.Repository<GiftItem>().Entities().ToListAsync(ct);
        for (var i = 0; i < request.GiftItems.Count; i++)
        {
            var line = request.GiftItems[i];
            var name = TextTidy.Line(line.Name);
            var nameHi = TextTidy.LineOrNull(line.NameHi);
            var item = list.FirstOrDefault(g => g.Id == line.GiftItemId) ?? GiftList.Find(list, name, nameHi);
            if (item == null)
            {
                item = new GiftItem { Id = Guid.NewGuid(), Name = name, NameHi = nameHi };
                uow.Repository<GiftItem>().Add(item);
                list.Add(item);
            }
            uow.Repository<ShagunGift>().Add(new ShagunGift
            {
                Id = Guid.NewGuid(), ShagunEntryId = entry.Id, GiftItemId = item.Id,
                Name = name, NameHi = nameHi, Quantity = line.Quantity, SortOrder = i,
            });
        }
        return null;
    }

    private static async Task<string?> GiverAsync(IUnitOfWork uow, ShagunEntry entry, ShagunGiver? giver, CancellationToken ct)
    {
        entry.GuestMember = null;
        entry.GuestMemberId = null;
        if (giver == null) return null;

        // Tenant-filtered, and it must be the same family.
        var member = await uow.Repository<GuestMember>().Entities().FirstOrDefaultAsync(m => m.Id == giver.Id, ct);
        if (member != null && member.GuestId != entry.GuestId) return "This person belongs to another family.";
        if (member == null)
        {
            var name = TextTidy.Line(giver.Name);
            if (name.Length == 0) return "Enter the name of who gave it.";
            member = new GuestMember
            {
                Id = giver.Id, GuestId = entry.GuestId, Name = name, NameHi = TextTidy.LineOrNull(giver.NameHi), Relation = giver.Relation,
            };
            uow.Repository<GuestMember>().Add(member);
        }
        entry.GuestMember = member;
        entry.GuestMemberId = member.Id;
        return null;
    }
}
