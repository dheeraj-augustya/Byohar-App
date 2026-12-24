using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Domain.Entities.Invitations;

namespace Byohar.Application.Features.Invitations.Artwork;

/// <summary>
/// A design made from a designer's pictures: one picture per page, with boxes on it that the wedding's own names, dates
/// and lists fill. The server turns it into the design's HTML and CSS (<see cref="ArtworkCode"/>), so everything else
/// treats it like any other design. As in a theme, only fixed choices, numbers, #colours and plain text are taken.
/// </summary>
public class DesignArtwork
{
    /// <summary>Page key ("front", "ledger"…; see <see cref="ArtworkPaper"/>) to what is on it.</summary>
    public Dictionary<string, ArtworkPage> Pages { get; set; } = [];

    public static DesignArtwork? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<DesignArtwork>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    /// <summary>What must be put right before it can be saved. The boxes named here are left out of the preview.</summary>
    public List<string> Problems(DesignKind kind)
    {
        var paper = ArtworkPaper.Of(kind);
        var problems = new List<string>();
        if ((Pages ?? []).Keys.Any(k => paper.Pages.All(p => p.Key != k))) problems.Add("Artwork: unknown page.");
        foreach (var page in paper.Pages)
        {
            var art = Pages?.GetValueOrDefault(page.Key);
            if (art == null) continue;
            if (!string.IsNullOrWhiteSpace(art.Picture) && !ThemePicture(art.Picture)) problems.Add($"{page.Name}: choose its picture again.");
            if (!ArtworkBox.IsColor(art.Color)) problems.Add($"{page.Name}: a colour must look like #6e1423.");
            if (art.Hidden && !page.Optional) problems.Add($"{page.Name}: this page can't be left out.");
            var boxes = art.Boxes ?? [];
            if (boxes.Count > ArtworkPaper.MaxBoxes) problems.Add($"{page.Name}: {ArtworkPaper.MaxBoxes} boxes at most.");
            foreach (var (box, i) in boxes.Select((b, i) => (b, i)))
                if (box?.Problem(paper, page) is { } problem) problems.Add($"{page.Name}, box {i + 1}: {problem}");
                else if (box == null) problems.Add($"{page.Name}, box {i + 1}: it is empty.");
            foreach (var field in page.Fields.Where(f => f.OnePerPage && boxes.Count(b => b?.Shows == f.Key) > 1))
                problems.Add($"{page.Name}: use only one “{field.Name}” box.");
        }
        return problems.Distinct().ToList();
    }

    /// <summary>What is still missing before customers can see it.</summary>
    public List<string> Missing(DesignKind kind)
    {
        var missing = new List<string>();
        foreach (var page in ArtworkPaper.Of(kind).Pages)
        {
            var art = Pages?.GetValueOrDefault(page.Key);
            if (art is { Hidden: true }) continue;
            if (page.NeedsPicture && string.IsNullOrWhiteSpace(art?.Picture)) missing.Add($"{page.Name}: upload its picture before you publish.");
            foreach (var field in page.Fields.Where(f => f.Required && art?.Boxes?.Any(b => b?.Shows == f.Key) != true))
                missing.Add($"{page.Name}: add the “{field.Name}” box before you publish.");
        }
        return missing;
    }

    internal static bool ThemePicture(string? file) => file != null && DesignFiles.IsPicture(file) && !file.Contains("-s.");

    public IEnumerable<string> FontsUsed() =>
        (Pages ?? []).Values.SelectMany(p => p?.Boxes ?? []).SelectMany(b => new[] { b?.Font, b?.FontHi }).OfType<string>().Distinct();
}

public class ArtworkPage
{
    /// <summary>An uploaded file. Null = plain paper in <see cref="Color"/>.</summary>
    public string? Picture { get; set; }

    /// <summary>The upload's own size in dots; only for the "too small for print" warning.</summary>
    public int Width { get; set; }
    public int Height { get; set; }

    public string Color { get; set; } = "#ffffff";

    /// <summary>Leaves out a page that isn't always needed (a book's summary or gifts).</summary>
    public bool Hidden { get; set; }

    public List<ArtworkBox> Boxes { get; set; } = [];
}

/// <summary>One box. Places and sizes are millimetres from the finished page's top left corner.</summary>
public partial class ArtworkBox
{
    /// <summary>What it shows; see <see cref="ArtworkField.Key"/>.</summary>
    public string Shows { get; set; } = string.Empty;
    public decimal X { get; set; }
    public decimal Y { get; set; }
    public decimal W { get; set; }
    public decimal H { get; set; }

    /// <summary>Families of our font list. English and Hindi pages can use different ones; null = the usual text font.</summary>
    public string? Font { get; set; }
    public string? FontHi { get; set; }

    /// <summary>In points.</summary>
    public decimal Size { get; set; } = 14;
    public bool Bold { get; set; }
    public string Color { get; set; } = "#3a1218";

    /// <summary>"left", "center" or "right".</summary>
    public string Align { get; set; } = "center";

    /// <summary>"top", "middle" or "bottom".</summary>
    public string Vertical { get; set; } = "middle";

    /// <summary>Long names get smaller until they fit, down to 8 pt.</summary>
    public bool Shrink { get; set; } = true;

    /// <summary>Printed in gold foil on cards ordered with it.</summary>
    public bool Foil { get; set; }

    /// <summary>Thin lines between the rows of a list or table.</summary>
    public bool Lines { get; set; } = true;

    /// <summary>The admin's own words, for a box that shows "Your own text".</summary>
    public string? Text { get; set; }
    public string? TextHi { get; set; }

    public const decimal LeastSize = 8, MostSize = 120;
    private const int MaxText = 300;
    private static readonly string[] Aligns = ["left", "center", "right"], Verticals = ["top", "middle", "bottom"];

    [GeneratedRegex(@"\A#[0-9a-fA-F]{6}\z")]
    private static partial Regex Hex();

    public static bool IsColor(string? value) => value != null && Hex().IsMatch(value);

    /// <summary>Null when everything is allowed.</summary>
    internal string? Problem(ArtworkPaper paper, ArtworkPaperPage page)
    {
        var field = page.Fields.FirstOrDefault(f => f.Key == Shows);
        if (field == null) return "choose what it shows.";
        if (X < -paper.Bleed || Y < -paper.Bleed || W < 3 || H < 3 || X + W > paper.Width + paper.Bleed || Y + H > paper.Height + paper.Bleed)
            return "it must be inside the page.";
        if (W < field.LeastWidth || H < field.LeastHeight) return $"“{field.Name}” needs at least {field.LeastWidth:0} × {field.LeastHeight:0} mm.";
        if (Size is < LeastSize or > MostSize) return $"the text size must be {LeastSize:0} to {MostSize:0} pt.";
        if (field.MostSize > 0 && Size > field.MostSize) return $"the text of “{field.Name}” can be {field.MostSize:0} pt at most.";
        if (!IsColor(Color)) return "a colour must look like #6e1423.";
        if (!Aligns.Contains(Align) || !Verticals.Contains(Vertical)) return "choose its alignment.";
        foreach (var font in new[] { Font, FontHi })
            if (!string.IsNullOrWhiteSpace(font) && DesignFonts.Find(font) == null) return $"the font “{font}” is not in the font list.";
        if ((Text?.Length ?? 0) > MaxText || (TextHi?.Length ?? 0) > MaxText) return $"its text can be {MaxText} letters at most.";
        return Shows == ArtworkPaper.OwnText && string.IsNullOrWhiteSpace(Text) && string.IsNullOrWhiteSpace(TextHi) ? "write its text." : null;
    }
}
