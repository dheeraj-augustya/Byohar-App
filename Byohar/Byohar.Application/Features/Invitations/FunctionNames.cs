using System.Text.RegularExpressions;
using Byohar.Application.Extensions;

namespace Byohar.Application.Features.Invitations;

/// <summary>
/// Hindi for the common function names ("Haldi", "Mehndi &amp; Sangeet"), used until the owner types
/// their own. The Hindi words are card texts, so the admin can change them. Other names are never translated.
/// </summary>
public static partial class FunctionNames
{
    /// <summary>Card text key and the ways people spell that function.</summary>
    private static readonly Dictionary<string, string[]> Spellings = new()
    {
        ["fnHaldi"] = ["haldi"],
        ["fnMehndi"] = ["mehndi", "mehendi", "mehandi", "mehndhi", "menhdi"],
        ["fnSangeet"] = ["sangeet", "sangit"],
        ["fnTilak"] = ["tilak"],
        ["fnSagai"] = ["sagai", "engagement", "ring"],
        ["fnWedding"] = ["shubh vivah", "vivah", "wedding", "marriage", "shaadi", "shadi"],
        ["fnReception"] = ["reception", "wedding reception", "ashirwad samaroh", "aashirwad samaroh"],
    };

    [GeneratedRegex(@"[&+,/]|\band\b|\baur\b", RegexOptions.IgnoreCase)]
    private static partial Regex Joiner();

    [GeneratedRegex(@"\s+(ceremony|function|rasam|rasm|night)$", RegexOptions.IgnoreCase)]
    private static partial Regex Suffix();

    /// <summary>"Haldi Ceremony" gives "हल्दी"; null when any part of the name isn't a known function.</summary>
    public static string? Hindi(string? title, CardTexts texts)
    {
        var parts = Joiner().Split(title ?? "").Select(p => One(TextTidy.Line(p), texts)).ToList();
        if (parts.Contains(null)) return null;
        return parts.Count == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " और " + parts[^1];
    }

    /// <summary>The known functions in a name: "Mehndi & Sangeet" gives fnMehndi and fnSangeet. Unknown names give none.</summary>
    public static List<string> Keys(string? title, CardTexts texts) =>
        Joiner().Split(title ?? "").Select(p => Key(TextTidy.Line(p), texts)).OfType<string>().ToList();

    /// <summary>The spellings each function is known by, for the admin's word list.</summary>
    public static IEnumerable<string> AllSpellings => Spellings.Values.SelectMany(s => s);

    /// <summary>The Hindi of a function from the card texts alone, without the word list.</summary>
    public static string? CardText(string name, CardTexts texts) => Key(name, texts) is { } key ? texts.Hindi(key) : null;

    // A word the admin wrote in the word list wins.
    private static string? One(string name, CardTexts texts) => Key(name, texts) is { } key
        ? Hinglish.Own(name) ?? Hinglish.Own(Suffix().Replace(name, "")) ?? texts.Hindi(key)
        : null;

    private static string? Key(string name, CardTexts texts)
    {
        var plain = Suffix().Replace(name, "");
        return Spellings.FirstOrDefault(s => s.Value.Contains(plain, StringComparer.OrdinalIgnoreCase)
            || string.Equals(texts.English(s.Key), name, StringComparison.OrdinalIgnoreCase)).Key;
    }
}
