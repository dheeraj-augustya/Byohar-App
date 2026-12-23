using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Shagun;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.ShagunBook;

public enum BookNameKind { Wedding = 0, Guest = 1, Member = 2, Place = 3, Venue = 4, Ceremony = 5 }

/// <summary>A name or place the Hindi book would print in English letters, with our suggestion.</summary>
/// <param name="Id">The guest's, member's or function's id; for a place, the place itself.</param>
public record BookName(BookNameKind Kind, string Id, string Text, string Suggestion);

public record BookNameAnswer(BookNameKind Kind, string? Id, string? Hindi);

public record BookNamesRequest(List<BookNameAnswer>? Items);

/// <summary>
/// Asks the owner how names and places are written in Hindi. Nothing is converted on its own: the book
/// prints what the owner accepted, or the name as it was typed.
/// </summary>
public class BookNames(ApplicationDbContext db)
{
    private const int MaxLength = 120;

    public async Task<List<BookName>> MissingAsync(Guid tenantId, CancellationToken ct)
    {
        await WordListHandler.RefreshAsync(db.HindiWords, ct);
        var texts = new CardTexts(await db.CardTexts.AsNoTracking().ToListAsync(ct));
        var found = new List<BookName>();
        void Ask(BookNameKind kind, string id, string? text)
        {
            var line = kind is BookNameKind.Place or BookNameKind.Venue ? TextTidy.Place(text) : TextTidy.LineOrNull(text);
            if (Hinglish.HasLatin(line)) found.Add(new BookName(kind, id, line!, Hinglish.ToHindi(line)));
        }

        var wedding = await db.Tenants.Where(t => t.Id == tenantId).Select(t => new { t.Name, t.NameHi }).FirstAsync(ct);
        if (string.IsNullOrWhiteSpace(wedding.NameHi)) Ask(BookNameKind.Wedding, "", wedding.Name);

        foreach (var e in await Events(tenantId).AsNoTracking().OrderBy(e => e.Date).ToListAsync(ct))
        {
            if (string.IsNullOrWhiteSpace(e.TitleHi) && FunctionNames.Hindi(e.Title, texts) == null && !Hinglish.AllKnown(e.Title))
                Ask(BookNameKind.Ceremony, e.Id.ToString(), e.Title);
            if (string.IsNullOrWhiteSpace(e.LocationHi)) Ask(BookNameKind.Venue, e.Id.ToString(), e.Location);
        }

        var given = db.ShagunEntries.AsNoTracking().Where(s => s.TenantId == tenantId && !s.IsDeleted);
        var guests = await given.Where(s => s.Guest != null).Select(s => new
        {
            s.Guest!.Id, Name = s.Guest.FirstName + " " + s.Guest.LastName, s.Guest.NameHi, City = s.Guest.Address == null ? null : s.Guest.Address.City,
        }).Distinct().ToListAsync(ct);
        foreach (var g in guests.Where(g => string.IsNullOrWhiteSpace(g.NameHi)).OrderBy(g => g.Name)) Ask(BookNameKind.Guest, g.Id.ToString(), g.Name);

        var members = await given.Where(s => s.GuestMember != null && (s.GuestMember.NameHi == null || s.GuestMember.NameHi == ""))
            .Select(s => new { s.GuestMember!.Id, s.GuestMember.Name }).Distinct().ToListAsync(ct);
        foreach (var m in members.OrderBy(m => m.Name)) Ask(BookNameKind.Member, m.Id.ToString(), m.Name);

        var known = await PlacesAsync(tenantId, ct);
        foreach (var city in guests.Select(g => TextTidy.Place(g.City)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order())
            if (!known.ContainsKey(city)) Ask(BookNameKind.Place, city, city);
        return found;
    }

    public async Task<Dictionary<string, string>> PlacesAsync(Guid tenantId, CancellationToken ct) =>
        (await db.PlaceNames.AsNoTracking().Where(p => p.TenantId == tenantId).ToListAsync(ct))
            .ToDictionary(p => p.Name, p => p.NameHi, StringComparer.OrdinalIgnoreCase);

    /// <summary>Saves what the owner accepted or corrected. English letters are fine: the owner may keep a name in English.</summary>
    public async Task<Result<int>> SaveAsync(Guid tenantId, List<BookNameAnswer>? answers, CancellationToken ct)
    {
        if (answers is not { Count: > 0 and <= 2000 }) return Result<int>.Fail("Nothing to save.");
        var saved = 0;
        var ids = answers.Select(a => Guid.TryParse(a.Id, out var id) ? id : Guid.Empty).Where(i => i != Guid.Empty).ToHashSet();
        var guests = await db.Guests.Where(g => g.TenantId == tenantId && ids.Contains(g.Id)).ToDictionaryAsync(g => g.Id, ct);
        var members = await db.GuestMembers.Where(m => m.TenantId == tenantId && ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        var events = await Events(tenantId).Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var places = await db.PlaceNames.Where(p => p.TenantId == tenantId).ToListAsync(ct);
        foreach (var answer in answers)
        {
            var hindi = TextTidy.Line(answer.Hindi);
            if (hindi.Length is 0 or > MaxLength) return Result<int>.Fail("Write every name in 1 to 120 letters.");
            _ = Guid.TryParse(answer.Id, out var id);
            switch (answer.Kind)
            {
                case BookNameKind.Wedding when await db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, ct) is { } wedding:
                    wedding.NameHi = hindi;
                    break;
                case BookNameKind.Guest when guests.GetValueOrDefault(id) is { } guest: guest.NameHi = hindi; break;
                case BookNameKind.Member when members.GetValueOrDefault(id) is { } member: member.NameHi = hindi; break;
                case BookNameKind.Ceremony when events.GetValueOrDefault(id) is { } named: named.TitleHi = hindi; break;
                case BookNameKind.Venue when events.GetValueOrDefault(id) is { } held: held.LocationHi = hindi; break;
                case BookNameKind.Place when TextTidy.Place(answer.Id) is { Length: <= 200 } city:
                    var place = places.Find(p => p.Name.Equals(city, StringComparison.OrdinalIgnoreCase));
                    if (place == null)
                    {
                        place = new PlaceName { TenantId = tenantId, Name = city };
                        places.Add(place);
                        db.PlaceNames.Add(place);
                    }
                    place.NameHi = hindi;
                    break;
                default: continue;
            }
            saved++;
        }
        if (saved == 0) return Result<int>.Fail("These names have changed. Open the list again.");
        await db.SaveChangesAsync(ct);
        return Result<int>.Success(saved, "Names saved.");
    }

    private IQueryable<Event> Events(Guid tenantId) => db.Set<Event>().Where(e => EF.Property<Guid>(e, "TenantId") == tenantId);
}
