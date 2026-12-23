using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations;

namespace Byohar.Application.Extensions;

/// <summary>
/// Writes names and gifts in the other script: "Ramesh" ⇄ "रमेश", "silver glass" → "चाँदी का गिलास".
/// Known words come from Assets/hinglish.json, the rest are written by sound. It runs here, so guest names
/// are never sent anywhere. The app has the same code in lib/core/i18n/hinglish.dart; the word list carries
/// examples that both test suites check.
/// </summary>
public static partial class Hinglish
{
    public sealed record WordList(Dictionary<string, string> Words, Dictionary<string, string> Latin,
        HashSet<string> Short, Dictionary<string, string> Materials, HashSet<string> Feminine, HashSet<string> Plural, string[] Suffixes, string[][] Tests, string[][] LatinTests);

    public static readonly WordList Data = JsonSerializer.Deserialize<WordList>(
        InvitationDocument.Asset("hinglish.json"), JsonSerializerOptions.Web)!;

    private static readonly string[] Joiners = ["ka", "ki", "ke"];

    // ───────────── The admin's word list ─────────────

    /// <summary>The admin's words (small letters → Hindi). They win over everything else. Replaced as a whole, never changed.</summary>
    private static volatile IReadOnlyDictionary<string, string> _own = new Dictionary<string, string>();

    public static void Use(IEnumerable<KeyValuePair<string, string>> words) =>
        _own = words.ToDictionary(w => w.Key.ToLowerInvariant(), w => w.Value);

    /// <summary>The admin's Hindi for a word or phrase, or null.</summary>
    public static string? Own(string phrase) => _own.GetValueOrDefault(phrase.ToLowerInvariant());

    private static string? Known(string phrase) => _own.GetValueOrDefault(phrase) ?? Data.Words.GetValueOrDefault(phrase);

    /// <summary>True when nothing in the text would be guessed by sound.</summary>
    public static bool AllKnown(string text)
    {
        var sure = true;
        Convert(text, () => sure = false);
        return sure;
    }

    [GeneratedRegex(@"[A-Za-z]+|[^A-Za-z]+")]
    private static partial Regex LatinRuns();

    [GeneratedRegex(@"[\u0900-\u0963\u0970-\u097F]+|[^\u0900-\u0963\u0970-\u097F]+")]
    private static partial Regex HindiRuns();

    public static bool HasHindi(string? text) => text != null && text.Any(c => c is >= '\u0900' and <= '\u097F');

    public static bool HasLatin(string? text) => text != null && text.Any(char.IsAsciiLetter);

    /// <summary>The text for a Hindi reader. Hindi parts, digits and signs stay as they are.</summary>
    public static string ToHindi(string? text) => Convert(text, null);

    private static string Convert(string? text, Action? guessed)
    {
        if (string.IsNullOrEmpty(text) || !HasLatin(text)) return text ?? "";
        text = ClockTimes.InHindi(text);
        var runs = LatinRuns().Matches(text).Select(m => m.Value).ToList();
        var output = new StringBuilder();
        for (var i = 0; i < runs.Count; i++)
        {
            if (!char.IsAsciiLetter(runs[i][0]))
            {
                output.Append(runs[i]);
                continue;
            }
            // Longest known phrase first: "family friends", "dinner set".
            var matched = false;
            for (var n = 3; n >= 1 && !matched; n--)
            {
                var last = i + (n - 1) * 2;
                if (last >= runs.Count || Enumerable.Range(1, n - 1).Any(k => runs[i + k * 2 - 1] != " ")) continue;
                var phrase = string.Join(" ", Enumerable.Range(0, n).Select(k => runs[i + k * 2].ToLowerInvariant()));
                if (n == 1 && !_own.ContainsKey(phrase) && Data.Materials.TryGetValue(phrase, out var material) && NextNoun(runs, i) is { } noun)
                {
                    output.Append(material).Append(Data.Feminine.Contains(noun) ? " की" : Data.Plural.Contains(noun) ? " के" : " का");
                    matched = true;
                }
                else if (Known(phrase) is { } known)
                {
                    output.Append(known);
                    i = last;
                    matched = true;
                }
            }
            if (matched) continue;
            if (IsShortForm(runs[i], runs))
            {
                foreach (var letter in runs[i].ToLowerInvariant()) output.Append(Data.Words[letter.ToString()]);
                continue;
            }
            guessed?.Invoke();
            output.Append(Word(runs[i].ToLowerInvariant()));
        }
        return output.ToString();
    }

    /// <summary>
    /// "SBI", "HDFC", "UPS": said letter by letter. A short word without a vowel can't be read any other way;
    /// one with a vowel must be in capitals among words that aren't ("UMA SHARMA" is a name).
    /// </summary>
    private static bool IsShortForm(string word, List<string> all)
    {
        if (word.Length is < 2 or > 4) return false;
        if (!word.Any(c => "aeiouyAEIOUY".Contains(c))) return true;
        return word.Length <= 3 && word.All(char.IsAsciiLetterUpper)
            && !all.Any(w => w.Length > 3 && w.All(char.IsAsciiLetterUpper));
    }

    /// <summary>For "silver glass set": the Hindi of "set". Null when the material stands alone or has its own का.</summary>
    private static string? NextNoun(List<string> runs, int i)
    {
        string? noun = null;
        for (var k = i + 2; k < runs.Count && runs[k - 1] == " "; k += 2)
        {
            var word = runs[k].ToLowerInvariant();
            if (Joiners.Contains(word) || word is "and" or "aur") break;
            noun = Known(word) ?? word;
        }
        return noun;
    }

    private static string Word(string word)
    {
        foreach (var suffix in Data.Suffixes)
        {
            if (word.Length < suffix.Length + 3 || !word.EndsWith(suffix, StringComparison.Ordinal)) continue;
            var start = word[..^suffix.Length];
            return (Known(start) ?? Sound(start)) + Data.Words[suffix];
        }
        return Sound(word);
    }

    private static readonly (string Latin, string Hindi)[] Consonants =
    [
        ("chh", "छ"), ("ksh", "क्ष"), ("kh", "ख"), ("gh", "घ"), ("ch", "च"), ("jh", "झ"), ("th", "थ"), ("dh", "ध"),
        ("ph", "फ"), ("bh", "भ"), ("sh", "श"), ("k", "क"), ("g", "ग"), ("j", "ज"), ("t", "त"), ("d", "द"), ("n", "न"),
        ("p", "प"), ("b", "ब"), ("m", "म"), ("y", "य"), ("r", "र"), ("l", "ल"), ("v", "व"), ("w", "व"), ("s", "स"),
        ("h", "ह"), ("f", "फ"), ("z", "ज़"), ("c", "क"), ("q", "क"), ("x", "क्स"),
    ];

    // Latin, the letter on its own, the sign after a consonant.
    private static readonly (string Latin, string Letter, string Sign)[] Vowels =
    [
        ("aa", "आ", "ा"), ("ee", "ई", "ी"), ("oo", "ऊ", "ू"), ("ai", "ऐ", "ै"), ("au", "औ", "ौ"), ("ou", "औ", "ौ"),
        ("ei", "ऐ", "ै"), ("a", "अ", ""), ("i", "इ", "ि"), ("u", "उ", "ु"), ("e", "ए", "े"), ("o", "ओ", "ो"),
    ];

    private static readonly HashSet<string> Clusters =
        ["st", "sth", "sk", "sm", "sn", "sp", "sv", "sw", "pt", "kt", "sht", "shn", "shv", "shw", "shm", "shk", "tm", "hm", "lp", "dv", "dw", "tv", "tw", "kl", "gl", "pl", "bl"];

    private static string Sound(string word)
    {
        var parts = new List<(string Text, bool Vowel)>();
        for (var i = 0; i < word.Length;)
        {
            var v = Vowels.FirstOrDefault(x => string.CompareOrdinal(word, i, x.Latin, 0, x.Latin.Length) == 0).Latin;
            var token = v ?? Consonants.FirstOrDefault(x => string.CompareOrdinal(word, i, x.Latin, 0, x.Latin.Length) == 0).Latin
                ?? word[i].ToString();
            // "Bunty": a last y after a consonant is a vowel.
            if (token == "y" && i == word.Length - 1 && parts.Count > 0 && !parts[^1].Vowel) (token, v) = ("ee", "ee");
            parts.Add((token, v != null));
            i += Math.Max(1, i == word.Length - 1 ? 1 : token.Length);
        }

        var output = new StringBuilder();
        for (var i = 0; i < parts.Count; i++)
        {
            var (text, vowel) = parts[i];
            var last = i == parts.Count - 1;
            if (vowel)
            {
                var afterConsonant = i > 0 && !parts[i - 1].Vowel;
                if (last && i > 0) text = text switch { "a" => "aa", "i" => "ee", "u" => "oo", _ => text };
                // One short syllable is nearly always long: "Das", "Pal".
                else if (text == "a" && parts.Count == 3 && i == 1) text = "aa";
                var form = Vowels.First(x => x.Latin == text);
                output.Append(afterConsonant ? form.Sign : form.Letter);
                continue;
            }
            var hindi = Consonants.FirstOrDefault(x => x.Latin == text).Hindi ?? text;
            var next = !last && !parts[i + 1].Vowel ? parts[i + 1].Text : null;
            if (next == null)
            {
                output.Append(hindi);
                continue;
            }
            var afterVowel = i > 0 && parts[i - 1].Vowel;
            if (afterVowel && (text == "n" && "kgcjtds".Contains(next[0]) || text == "m" && "pb".Contains(next[0])))
            {
                output.Append('ं');
                continue;
            }
            output.Append(hindi);
            var joined = next == text || (text == "r" ? next is not ("l" or "n" or "h") : next is "r" or "y")
                || Clusters.Contains(text + next) || next.Length > 1 && next[0] == text[0] && next[1] == 'h';
            if (joined) output.Append('्');
        }
        return output.ToString();
    }

    // ───────────── Hindi → English letters ─────────────

    private static readonly Dictionary<char, string> LatinConsonants = new()
    {
        ['क'] = "k", ['ख'] = "kh", ['ग'] = "g", ['घ'] = "gh", ['ङ'] = "n", ['च'] = "ch", ['छ'] = "chh", ['ज'] = "j", ['झ'] = "jh",
        ['ञ'] = "n", ['ट'] = "t", ['ठ'] = "th", ['ड'] = "d", ['ढ'] = "dh", ['ण'] = "n", ['त'] = "t", ['थ'] = "th", ['द'] = "d",
        ['ध'] = "dh", ['न'] = "n", ['प'] = "p", ['फ'] = "ph", ['ब'] = "b", ['भ'] = "bh", ['म'] = "m", ['य'] = "y", ['र'] = "r",
        ['ल'] = "l", ['व'] = "v", ['श'] = "sh", ['ष'] = "sh", ['स'] = "s", ['ह'] = "h", ['ळ'] = "l",
    };

    private static readonly Dictionary<char, string> LatinVowels = new()
    {
        ['अ'] = "a", ['आ'] = "a", ['इ'] = "i", ['ई'] = "i", ['उ'] = "u", ['ऊ'] = "u", ['ऋ'] = "ri", ['ए'] = "e", ['ऐ'] = "ai",
        ['ओ'] = "o", ['औ'] = "au", ['ऑ'] = "o", ['ा'] = "a", ['ि'] = "i", ['ी'] = "i", ['ु'] = "u", ['ू'] = "u", ['ृ'] = "ri",
        ['े'] = "e", ['ै'] = "ai", ['ो'] = "o", ['ौ'] = "au", ['ॉ'] = "o",
    };

    /// <summary>The text for an English reader: "मदन लाल" → "Madan Lal". English parts stay as they are.</summary>
    public static string ToLatin(string? text)
    {
        if (string.IsNullOrEmpty(text) || !HasHindi(text)) return text ?? "";
        var output = new StringBuilder();
        foreach (Match run in HindiRuns().Matches(text.Normalize()))
        {
            if (!HasHindi(run.Value))
            {
                output.Append(run.Value);
                continue;
            }
            var latin = Data.Latin.GetValueOrDefault(run.Value) ?? LatinSound(run.Value);
            output.Append(Data.Short.Contains(latin) ? latin.ToUpperInvariant()
                : Joiners.Contains(latin) || latin.Length == 0
                ? latin
                : string.Join(" ", latin.Split(' ').Select(w => char.ToUpperInvariant(w[0]) + w[1..])));
        }
        return output.ToString();
    }

    private static string LatinSound(string word)
    {
        // Each unit is a consonant (or nothing) with its vowel; null = the unwritten "a".
        var units = new List<(string Consonant, string? Vowel)>();
        foreach (var c in word)
        {
            if (LatinConsonants.TryGetValue(c, out var consonant)) units.Add((consonant, null));
            else if (c == '्' && units.Count > 0) units[^1] = (units[^1].Consonant, "");
            else if (c == '़' && units.Count > 0)
                units[^1] = (units[^1].Consonant switch { "j" => "z", "ph" => "f", "d" => "r", "dh" => "rh", var x => x }, units[^1].Vowel);
            else if (c is 'ं' or 'ँ') units.Add(("n", ""));
            else if (LatinVowels.TryGetValue(c, out var vowel))
            {
                if (c >= 'ा' && units.Count > 0) units[^1] = (units[^1].Consonant, vowel);
                else units.Add(("", vowel));
            }
        }
        var output = new StringBuilder();
        for (var i = 0; i < units.Count; i++)
        {
            var (consonant, vowel) = units[i];
            if (vowel == null)
            {
                var silent = i > 0 && (i == units.Count - 1
                    || units[i - 1].Vowel != "" && units[i + 1].Vowel is { Length: > 0 });
                vowel = silent ? "" : "a";
                units[i] = (consonant, vowel);
            }
            output.Append(consonant).Append(vowel);
        }
        return output.ToString();
    }
}
