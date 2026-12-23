using System.Text.Json;
using System.Text.RegularExpressions;

namespace Byohar.Application.Features.Invitations.Themes;

/// <summary>
/// What the admin chose in the Theme tab. Everything is optional: what isn't set stays as the design's own code
/// says. Values come from fixed lists, numbers and #colours only, so a theme can never add code or a web address.
/// </summary>
public class DesignTheme
{
    /// <summary>The WhatsApp card, or the Shagun book.</summary>
    public DesignLook Main { get; set; } = new();

    /// <summary>The printed card.</summary>
    public DesignLook Print { get; set; } = new();

    /// <summary>Unreadable or empty JSON is no theme, never an error for a guest.</summary>
    public static DesignTheme? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<DesignTheme>(json, JsonSerializerOptions.Web)?.Tidy();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Null when nothing is chosen.</summary>
    public string? ToJson() => Tidy() is { } t && !(t.Main.IsEmpty && t.Print.IsEmpty) ? JsonSerializer.Serialize(t, JsonSerializerOptions.Web) : null;

    private DesignTheme Tidy() => new() { Main = (Main ?? new()).Tidy(), Print = (Print ?? new()).Tidy() };

    public List<string> Problems() =>
        [.. (Main ?? new()).Problems().Select(p => "Theme: " + p), .. (Print ?? new()).Problems().Select(p => "Theme of the printed card: " + p)];
}

public partial class DesignLook
{
    /// <summary>Role to #rrggbb; see <see cref="ColorRoles"/>.</summary>
    public Dictionary<string, string>? Colors { get; set; }

    /// <summary>namesHi, textHi, namesEn, textEn to a family of our font list.</summary>
    public Dictionary<string, string>? Fonts { get; set; }

    /// <summary>names, headings, text, margin in percent of the design's own.</summary>
    public Dictionary<string, int>? Sizes { get; set; }

    /// <summary>"page-cover" and other pages, border, corner, symbol, logo to an uploaded picture.</summary>
    public Dictionary<string, string>? Pictures { get; set; }

    /// <summary>Section keys in the wanted order. Sections it doesn't name keep their place.</summary>
    public List<string>? Order { get; set; }

    public List<string>? Hidden { get; set; }

    public static readonly IReadOnlyList<string> ColorRoles = ["bg", "onbg", "bg2", "text", "heading", "accent", "metal", "line"];
    public static readonly IReadOnlyList<string> FontRoles = ["namesHi", "textHi", "namesEn", "textEn"];
    public static readonly IReadOnlyDictionary<string, (int Least, int Most)> SizeRoles = new Dictionary<string, (int, int)>
    {
        ["names"] = (60, 150), ["headings"] = (60, 150), ["text"] = (90, 115), ["margin"] = (60, 140),
    };

    [GeneratedRegex(@"\A#[0-9a-fA-F]{6}\z")]
    private static partial Regex Color();

    [GeneratedRegex(@"\A(page-[a-z]{2,20}|border|corner|symbol|logo)\z")]
    private static partial Regex PictureSlot();

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{1,30}\z")]
    private static partial Regex SectionKey();

    internal bool IsEmpty => Colors == null && Fonts == null && Sizes == null && Pictures == null && Order == null && Hidden == null;

    internal DesignLook Tidy() => new()
    {
        Colors = Some(Colors?.Where(c => !string.IsNullOrWhiteSpace(c.Value)).ToDictionary(c => c.Key, c => c.Value.Trim().ToLowerInvariant())),
        Fonts = Some(Fonts?.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToDictionary(f => f.Key, f => f.Value.Trim())),
        Sizes = Some(Sizes?.Where(s => s.Value != 100).ToDictionary()),
        Pictures = Some(Pictures?.Where(p => !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Key, p => p.Value.Trim())),
        Order = Order is { Count: > 0 } ? Order.Distinct().ToList() : null,
        Hidden = Hidden is { Count: > 0 } ? Hidden.Distinct().ToList() : null,
    };

    private static Dictionary<string, T>? Some<T>(Dictionary<string, T>? values) => values is { Count: > 0 } ? values : null;

    internal IEnumerable<string> Problems()
    {
        foreach (var (role, value) in Colors ?? [])
            if (!ValidColor(role, value)) yield return "a colour must look like #6e1423.";
        foreach (var (role, family) in Fonts ?? [])
            if (!FontRoles.Contains(role) || (!string.IsNullOrWhiteSpace(family) && DesignFonts.Find(family) == null)) yield return $"the font “{family}” is not in the font list.";
        foreach (var (role, percent) in Sizes ?? [])
            if (!ValidSize(role, percent)) yield return $"the size of {role} is outside the allowed range.";
        foreach (var (slot, file) in Pictures ?? [])
            if (!string.IsNullOrWhiteSpace(file) && !ValidPicture(slot, file)) yield return "choose its pictures again.";
        if ((Order ?? []).Concat(Hidden ?? []).Any(k => k == null || !SectionKey().IsMatch(k)) || Order?.Count > 40 || Hidden?.Count > 40) yield return "its sections are wrong.";
    }

    // Used again when a page is drawn: a wrong value that somehow got stored is left out.
    internal static bool ValidColor(string role, string? value) => ColorRoles.Contains(role) && value != null && Color().IsMatch(value);
    internal static bool ValidSize(string role, int percent) => SizeRoles.TryGetValue(role, out var range) && percent >= range.Least && percent <= range.Most;
    internal static bool ValidPicture(string slot, string? file) => PictureSlot().IsMatch(slot) && file != null && DesignFiles.IsPicture(file);
}
