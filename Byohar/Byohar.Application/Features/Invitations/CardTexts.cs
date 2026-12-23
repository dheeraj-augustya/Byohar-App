using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

/// <summary>A built-in text (Assets/card-texts.json).</summary>
public sealed record CardTextLine(string Key, string Group, string English, string Hindi);

/// <summary>
/// The fixed lines of every design in both languages: the built-in list with the admin's changes on top.
/// A line can have slots in single braces, e.g. <c>{name}</c>. The server fills those about the guest and
/// the ceremony; numbers that count down ({n}, {d}, {h}, {m}) are filled by the design's script.
/// </summary>
public sealed partial class CardTexts
{
    public static readonly IReadOnlyList<CardTextLine> BuiltIn = JsonSerializer.Deserialize<List<CardTextLine>>(
        InvitationDocument.Asset("card-texts.json"), JsonSerializerOptions.Web)!;

    /// <summary>The built-in texts, unchanged.</summary>
    public static readonly CardTexts Default = new([]);

    private readonly Dictionary<string, (string English, string Hindi)> _lines;

    private CardTexts(IEnumerable<CardText> changes)
    {
        _lines = BuiltIn.ToDictionary(l => l.Key, l => (l.English, l.Hindi));
        foreach (var c in changes) _lines[c.Key] = (c.English, c.Hindi);
    }

    public static async Task<CardTexts> LoadAsync(IUnitOfWork uow, CancellationToken ct) =>
        new(await uow.Repository<CardText>().Entities().AsNoTracking().ToListAsync(ct));

    [GeneratedRegex(@"\{([a-z]+)\}")]
    private static partial Regex Slot();

    /// <summary>The names in single braces, e.g. "name" and "date".</summary>
    public static HashSet<string> Slots(string text) => Slot().Matches(text).Select(m => m.Groups[1].Value).ToHashSet();

    /// <summary>Every text in one language, with the known slots filled. Other slots stay for the script.</summary>
    public Dictionary<string, string> In(CardLanguage language, IReadOnlyDictionary<string, string?> slots) =>
        _lines.ToDictionary(l => l.Key, l => Fill(language == CardLanguage.Hindi ? l.Value.Hindi : l.Value.English, slots));

    // One pass, so a guest named "{date}" is printed as typed.
    private static string Fill(string text, IReadOnlyDictionary<string, string?> slots) =>
        Slot().Replace(text, m => slots.TryGetValue(m.Groups[1].Value, out var value) ? value ?? "" : m.Value);

    /// <summary>One text in Hindi, or null when there's no such key.</summary>
    public string? Hindi(string key) => _lines.TryGetValue(key, out var line) ? line.Hindi : null;

    /// <summary>One text in English, or null when there's no such key.</summary>
    public string? English(string key) => _lines.TryGetValue(key, out var line) ? line.English : null;

    /// <summary>"7:00 PM" as the card's time line, e.g. "समय: शाम 7:00 बजे". Null without a time.</summary>
    public string? TimeLine(CardLanguage language, string? time) => string.IsNullOrEmpty(time)
        ? null
        : Fill(language == CardLanguage.Hindi ? _lines["startsAt"].Hindi : _lines["startsAt"].English,
            new Dictionary<string, string?> { ["time"] = time });
}
