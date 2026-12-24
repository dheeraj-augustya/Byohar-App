using System.Text;
using System.Text.RegularExpressions;

namespace Byohar.Application.Features.Invitations.Themes;

/// <summary>What the Theme tab can change in one design, read from the design's own code.</summary>
public class ThemeOptions
{
    /// <summary>Role to the design's own colour.</summary>
    public Dictionary<string, string> Colors { get; set; } = [];
    public bool Names { get; set; }
    public bool Text { get; set; }
    public List<string> Sizes { get; set; } = [];

    /// <summary>Pages that can have a background picture.</summary>
    public List<string> Pages { get; set; } = [];
    public bool Edge { get; set; }
    public bool Symbol { get; set; }
    public bool Logo { get; set; }
    public List<DesignSection> Sections { get; set; } = [];
}

/// <summary>
/// Turns a theme into CSS variables. A design's code reads them with its own value after the comma, so without a theme
/// it looks exactly as its author made it:
/// <list type="bullet">
///   <item><c>var(--t-metal, #c99a2e)</c> a colour (roles: <see cref="DesignLook.ColorRoles"/>);</item>
///   <item><c>var(--t-metal-f3dfa6, #f3dfa6)</c> a lighter or darker shade of it, which follows when it changes;</item>
///   <item><c>rgba(var(--t-metal-rgb, 201, 154, 46), .4)</c> and <c>--t-metal-f3dfa6-rgb</c>: the same, see-through;</item>
///   <item><c>var(--t-font-names, 'Great Vibes', cursive)</c> and <c>--t-font-text</c>;</item>
///   <item><c>calc(40pt * var(--t-size-names, 1))</c>, <c>--t-size-headings</c>, <c>--t-size-text</c>, <c>--t-margin</c>.</item>
/// </list>
/// In the HTML: <c>data-art="cover"</c> takes a page's background picture, <c>data-edge</c> the border and corners,
/// <c>data-symbol</c> and <c>data-logo</c> those pictures; <c>data-frame</c> is the design's own frame, which a border picture replaces.
/// </summary>
public static partial class ThemeStyle
{
    [GeneratedRegex(@"--t-(?<role>[a-z][a-z0-9]*?)(?:-(?<shade>[0-9a-f]{6}))?(?<rgb>-rgb)?\s*,\s*(?:(?<hex>#[0-9a-fA-F]{6})|(?<r>\d{1,3})\s*,\s*(?<g>\d{1,3})\s*,\s*(?<b>\d{1,3}))\s*\)")]
    private static partial Regex ColorUse();

    [GeneratedRegex(@"data-art=""(?<page>[a-z]{2,20})""")]
    private static partial Regex Art();

    /// <summary>Empty elements that only hold theme pictures; removed when there are none.</summary>
    [GeneratedRegex(@"[ \t]*<i(?<marks>(?: data-(?:art=""[a-z]{2,20}""|edge|logo))+)></i>\r?\n?")]
    private static partial Regex Holder();

    /// <summary>Stands before the name of one of our files in a design's CSS; becomes its address, or its data in a PDF.</summary>
    public const string FileMark = "design-file:";

    [GeneratedRegex(FileMark + @"(?<file>[0-9A-Za-z-]+\.(?:png|jpg|ttf|otf|woff2))")]
    private static partial Regex FileUse();

    /// <summary>The design's CSS with the real addresses of our own fonts and pictures.</summary>
    public static string WithFiles(string css, Func<string, string?>? src) => !css.Contains(FileMark, StringComparison.Ordinal) ? css
        : FileUse().Replace(css, m => src?.Invoke(m.Groups["file"].Value) ?? "data:,");

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    public static ThemeOptions Options(string html, string css)
    {
        var (own, code) = (OwnColors(html, css), html + css);
        return new ThemeOptions
        {
            Colors = DesignLook.ColorRoles.Where(own.ContainsKey).ToDictionary(r => r, r => own[r]),
            Names = code.Contains("--t-font-names"),
            Text = code.Contains("--t-font-text"),
            Sizes = [.. DesignLook.SizeRoles.Keys.Where(s => code.Contains(SizeVariable(s)))],
            Pages = [.. Art().Matches(html).Select(m => m.Groups["page"].Value).Distinct()],
            Edge = html.Contains(" data-edge"),
            Symbol = html.Contains(" data-symbol"),
            Logo = html.Contains(" data-logo"),
            Sections = DesignSections.Of(html),
        };
    }

    private static string SizeVariable(string size) => size == "margin" ? "--t-margin" : "--t-size-" + size;

    private static string Hex(Match m) => m.Groups["hex"].Success
        ? m.Groups["hex"].Value.ToLowerInvariant()
        : "#" + string.Concat(new[] { "r", "g", "b" }.Select(p => Math.Min(int.Parse(m.Groups[p].Value), 255).ToString("x2")));

    /// <summary>The last one counts, as in CSS: a design's own colours come after the shared layout's.</summary>
    private static Dictionary<string, string> OwnColors(string html, string css)
    {
        var own = new Dictionary<string, string>();
        var uses = ColorUse().Matches(html + Comment().Replace(css, "")).Where(m => DesignLook.ColorRoles.Contains(m.Groups["role"].Value)).ToList();
        foreach (var m in uses.Where(m => m.Groups["shade"].Success)) own.TryAdd(m.Groups["role"].Value, Hex(m));
        foreach (var m in uses.Where(m => !m.Groups["shade"].Success)) own[m.Groups["role"].Value] = Hex(m);
        return own;
    }

    /// <summary>The page's HTML with the theme's sections and pictures.</summary>
    public static string Html(string html, DesignLook? look, bool hindi)
    {
        html = DesignSections.Apply(html, look, hindi);
        bool Has(string slot) => look?.Pictures?.ContainsKey(slot) == true;
        return Holder().Replace(html, m =>
        {
            var marks = m.Groups["marks"].Value;
            var used = marks.Contains("data-logo") && Has("logo")
                || marks.Contains("data-edge") && (Has("border") || Has("corner"))
                || Art().Match(marks) is { Success: true } art && Has("page-" + art.Groups["page"].Value);
            if (!used) return "";
            var corners = marks.Contains("data-edge") && Has("corner") ? "<b></b><b></b><b></b><b></b>" : "";
            return $"<i aria-hidden=\"true\"{marks}>{corners}</i>\n";
        });
    }

    /// <summary>The theme as a style tag; empty without a theme.</summary>
    /// <param name="src">The address (or data) of a font or picture; null when it is missing.</param>
    /// <param name="hasBuiltInFonts">The page already has the fonts that come with the app.</param>
    public static string Css(DesignLook? look, string html, string css, bool hindi, Func<string, string?>? src, bool hasBuiltInFonts = false)
    {
        if (look == null || look.IsEmpty) return "";
        var (faces, root, rules) = (new StringBuilder(), new StringBuilder(), new StringBuilder());

        var own = OwnColors(html, css);
        var chosen = (look.Colors ?? []).Where(c => DesignLook.ValidColor(c.Key, c.Value)).ToDictionary();
        var done = new HashSet<string>();
        foreach (var m in ColorUse().Matches(html + css).Where(m => chosen.ContainsKey(m.Groups["role"].Value)))
        {
            var (role, shade) = (m.Groups["role"].Value, m.Groups["shade"]);
            var name = $"--t-{role}{(shade.Success ? "-" + shade.Value : "")}{m.Groups["rgb"].Value}";
            if (!done.Add(name)) continue;
            var color = shade.Success ? ThemeColor.Shade("#" + shade.Value, own[role], chosen[role]) : chosen[role].ToLowerInvariant();
            root.Append(name).Append(':').Append(m.Groups["rgb"].Success ? ThemeColor.Rgb(color) : color).Append(';');
        }

        var loaded = new HashSet<string>();
        foreach (var part in new[] { "names", "text" })
        {
            string? Family(string language) => look.Fonts?.GetValueOrDefault(part + language) is { } f && DesignFonts.Find(f) is { } known ? known.Name : null;
            // The page's own language first; letters it doesn't have come from the other.
            var first = Family(hindi ? "Hi" : "En");
            if (first == null) continue;
            var families = new[] { first, Family(hindi ? "En" : "Hi") }.OfType<string>().Distinct().ToList();
            root.Append($"--t-font-{part}:").Append(string.Join(",", families.Select(f => $"'{f}'"))).Append(",'Tiro Devanagari Hindi','Nirmala UI',serif;");
            foreach (var family in families.Append("Tiro Devanagari Hindi").Where(loaded.Add))
            {
                if (hasBuiltInFonts && DesignFonts.IsBuiltIn(family)) continue;
                foreach (var face in DesignFonts.Find(family)!.Faces)
                    if (src?.Invoke(face.File) is { } address)
                        faces.Append($"@font-face{{font-family:'{family}';font-weight:{face.WeightFrom}{(face.WeightTo > face.WeightFrom ? " " + face.WeightTo : "")};")
                            .Append($"font-style:{(face.Italic ? "italic" : "normal")};font-display:block;src:url('{address}')}}\n");
            }
        }

        foreach (var (size, percent) in (look.Sizes ?? []).Where(s => DesignLook.ValidSize(s.Key, s.Value)))
            root.Append(SizeVariable(size)).Append(':').Append((percent / 100m).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(';');

        foreach (var (slot, file) in (look.Pictures ?? []).Where(p => DesignLook.ValidPicture(p.Key, p.Value)))
        {
            if (src?.Invoke(file) is not { } address) continue;
            rules.Append(slot switch
            {
                "border" => $"[data-edge]::after{{content:'';position:absolute;inset:0;background:url('{address}') center/100% 100% no-repeat}}\n",
                "corner" => $"[data-edge]>b{{position:absolute;width:24%;aspect-ratio:1;background:url('{address}') 0 0/contain no-repeat}}\n"
                    + "[data-edge]>b:nth-child(1){left:3%;top:2%}[data-edge]>b:nth-child(2){right:3%;top:2%;transform:scaleX(-1)}"
                    + "[data-edge]>b:nth-child(3){left:3%;bottom:2%;transform:scaleY(-1)}[data-edge]>b:nth-child(4){right:3%;bottom:2%;transform:scale(-1)}\n",
                "symbol" => $"[data-symbol]{{background:url('{address}') center/contain no-repeat!important;animation:none!important;transform:none!important}}[data-symbol]>*,[data-monogram]{{visibility:hidden!important}}\n",
                "logo" => $"[data-logo]{{display:block!important;flex:none;width:44mm;max-width:60%;height:18mm;margin:4mm auto!important;background:url('{address}') center/contain no-repeat}}\n",
                _ => $"[data-art=\"{slot[5..]}\"]{{background:url('{address}') center/cover no-repeat}}\n",
            });
        }
        if (rules.Length > 0)
            rules.Insert(0, "[data-art],[data-edge]{position:absolute!important;inset:0;z-index:-1;border-radius:inherit;pointer-events:none}:has(>[data-art],>[data-edge]){isolation:isolate}\n");
        // The admin's border takes the place of the design's own frame.
        if (look.Pictures is { } pictures && (pictures.ContainsKey("border") || pictures.ContainsKey("corner")))
            rules.Append("svg[data-frame],.panel>.art{visibility:hidden!important}[data-frame]::before,[data-frame]::after{display:none!important}"
                + "[data-frame]{border-color:transparent!important;border-image:none!important;outline-color:transparent!important;box-shadow:none!important}\n");

        return $"<style id=\"theme\">\n{faces}:root{{{root}}}\n{rules}</style>\n";
    }
}
