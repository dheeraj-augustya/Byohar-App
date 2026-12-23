using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Byohar.Application.Features.Symbols;

/// <param name="Markup">A complete &lt;svg&gt; element that is safe to put into any page.</param>
/// <param name="HasOwnColors">False when the drawing takes the card's colour (currentColor).</param>
/// <param name="Removed">What was in the file but not kept, e.g. "script".</param>
public sealed record CleanSvg(string Markup, bool HasOwnColors, IReadOnlyList<string> Removed);

/// <summary>
/// Rebuilds an uploaded SVG from a short list of drawing tags and attributes. Nothing is copied unless it
/// is on the list, so scripts, event attributes, links, embedded pages and outside files can't get through.
/// A drawing in one colour takes the colour of the card.
/// </summary>
public static partial class SvgCleaner
{
    public const int MaxBytes = 1024 * 1024;
    private const int MaxElements = 4000;
    private const int MaxDepth = 40;

    private const string NotReadable = "This SVG file can't be read. Save it again as a plain SVG.";

    private static readonly HashSet<string> Shapes = ["path", "rect", "circle", "ellipse", "line", "polyline", "polygon"];
    private static readonly HashSet<string> Containers = ["g", "defs", "clipPath", "linearGradient", "radialGradient", "stop"];

    /// <summary>These only group or link other elements: their content is kept without them.</summary>
    private static readonly HashSet<string> Wrappers = ["a", "switch", "svg"];

    /// <summary>Leaving these out would silently change the drawing, so the file is refused.</summary>
    private static readonly Dictionary<string, string> Unsupported = new()
    {
        ["text"] = "text", ["image"] = "a picture", ["use"] = "linked copies (use)", ["symbol"] = "linked copies (symbol)",
        ["mask"] = "a mask", ["pattern"] = "a pattern", ["filter"] = "a filter", ["marker"] = "markers",
    };

    /// <summary>No effect on the drawing, so not worth telling the admin about.</summary>
    private static readonly HashSet<string> Harmless = ["title", "desc", "metadata", "style"];

    private static readonly HashSet<string> Presentation =
    [
        "fill", "stroke", "fill-rule", "clip-rule", "opacity", "fill-opacity", "stroke-opacity", "stroke-width", "stroke-linecap",
        "stroke-linejoin", "stroke-miterlimit", "stroke-dasharray", "stroke-dashoffset", "clip-path", "display", "visibility",
        "stop-color", "stop-opacity",
    ];

    private static readonly HashSet<string> Geometry =
    [
        "d", "points", "x", "y", "x1", "y1", "x2", "y2", "cx", "cy", "r", "rx", "ry", "fx", "fy", "width", "height", "transform",
        "pathLength", "offset", "gradientUnits", "gradientTransform", "spreadMethod", "clipPathUnits",
    ];

    /// <summary>How the symbols drawn for our cards look when nothing else is said: lines, not filled shapes.</summary>
    private static readonly (string, string)[] LineDrawing =
        [("fill", "none"), ("stroke", "currentColor"), ("stroke-width", "2.6"), ("stroke-linecap", "round"), ("stroke-linejoin", "round")];

    /// <summary>What the SVG standard says when nothing else is said. Written out, so a card's CSS can't change the drawing.</summary>
    private static readonly (string, string)[] Standard =
        [("fill", "#000000"), ("stroke", "none"), ("stroke-width", "1"), ("stroke-linecap", "butt"), ("stroke-linejoin", "miter")];

    [GeneratedRegex(@"^[\w\s.,()#%+\-]*$")]
    private static partial Regex PlainValue();

    [GeneratedRegex(@"^([a-z]+|#[0-9a-f]{3,8}|(rgb|hsl)a?\([\d\s.,%]+\))$", RegexOptions.IgnoreCase)]
    private static partial Regex ColorValue();

    [GeneratedRegex(@"^url\(\s*[""']?#([\w.\-]+)[""']?\s*\)$")]
    private static partial Regex InternalReference();

    [GeneratedRegex(@"/\*.*?\*/|@[^;{}]*;", RegexOptions.Singleline)]
    private static partial Regex CssNoise();

    [GeneratedRegex(@"([^{}]+)\{([^{}]*)\}")]
    private static partial Regex CssRule();

    [GeneratedRegex(@"^\d*\.?\d+")]
    private static partial Regex LeadingNumber();

    /// <summary>The cleaned drawing, or why it can't be used.</summary>
    public static (CleanSvg? Svg, string? Error) Clean(byte[] file)
    {
        if (file.Length > MaxBytes) return (null, "The SVG is too large (1 MB max).");
        XElement source;
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(file), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = MaxBytes,
                IgnoreComments = true, IgnoreProcessingInstructions = true,
            });
            source = XDocument.Load(reader).Root!;
        }
        catch (Exception ex) when (ex is XmlException or DecoderFallbackException)
        {
            return (null, NotReadable);
        }
        if (source.Name.LocalName != "svg" || !IsSvg(source)) return (null, "Use an SVG or a transparent PNG.");
        if (source.Descendants().Count() > MaxElements) return (null, "This drawing has too many parts. Simplify it first.");
        if (ViewBox(source) is not { } viewBox) return (null, "This SVG has no size (viewBox). Save it again with one.");

        var work = new Rebuild(source);
        var ownFile = ((string?)source.Attribute("class") ?? "").Split(' ').Contains("symbol");
        var drawing = new XElement("g", (ownFile ? LineDrawing : Standard).Select(a => new XAttribute(a.Item1, a.Item2)));
        work.CopyAttributes(source, drawing, Presentation);
        work.CopyChildren(source, drawing, 1);
        if (work.Error != null) return (null, work.Error);

        var paints = new HashSet<string>();
        CollectPaints(drawing, "none", "none", paints);
        if (paints.Count == 0) return (null, "There is no visible drawing in this SVG.");
        var ownColors = paints.Count > 1 || paints.Single() is var only && only.StartsWith("url(", StringComparison.Ordinal);
        if (!ownColors)
            foreach (var paint in drawing.DescendantsAndSelf().Attributes().Where(a => a.Name.LocalName is "fill" or "stroke" && a.Value != "none"))
                paint.Value = "currentColor";

        var svg = new XElement("svg", new XAttribute("class", ownColors ? "symbol" : "symbol foil"),
            new XAttribute("viewBox", viewBox), new XAttribute("aria-hidden", "true"), drawing);
        return (new CleanSvg(svg.ToString(SaveOptions.DisableFormatting), ownColors, work.Removed.ToList()), null);
    }

    private static bool IsSvg(XElement e) => e.Name.NamespaceName is "" or "http://www.w3.org/2000/svg";

    private static string? ViewBox(XElement svg)
    {
        var numbers = ((string?)svg.Attribute("viewBox") ?? "").Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(Number).ToArray();
        if (numbers.Length != 4 || numbers.Any(n => n == null))
            numbers = [0, 0, Size(svg, "width"), Size(svg, "height")];
        return numbers[2] > 0 && numbers[3] > 0
            ? string.Join(' ', numbers.Select(n => n!.Value.ToString("0.####", CultureInfo.InvariantCulture)))
            : null;

        static double? Size(XElement e, string name) =>
            (string?)e.Attribute(name) is { } v && !v.TrimEnd().EndsWith('%') && LeadingNumber().Match(v.Trim()) is { Success: true } m ? Number(m.Value) : null;
        static double? Number(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && Math.Abs(n) < 1e6 ? n : null;
    }

    /// <summary>The different paints that are really seen, with inherited ones worked out.</summary>
    private static void CollectPaints(XElement e, string fill, string stroke, HashSet<string> paints)
    {
        if ((string?)e.Attribute("display") == "none" || e.Name.LocalName is "defs" or "clipPath" or "linearGradient" or "radialGradient") return;
        fill = (string?)e.Attribute("fill") ?? fill;
        stroke = (string?)e.Attribute("stroke") ?? stroke;
        if (Shapes.Contains(e.Name.LocalName))
        {
            if (fill != "none" && e.Name.LocalName != "line") paints.Add(fill);
            if (stroke != "none") paints.Add(stroke);
        }
        foreach (var child in e.Elements()) CollectPaints(child, fill, stroke, paints);
    }

    /// <summary>Copies one file, element by element. Ids get a prefix, so two symbols on one page can't mix up.</summary>
    private sealed class Rebuild
    {
        private readonly string _prefix;
        private readonly Dictionary<string, XElement> _gradients = [];
        private readonly List<(string Selector, List<(string Name, string Value)> Values)> _rules = [];
        public SortedSet<string> Removed { get; } = new(StringComparer.Ordinal);
        public string? Error { get; private set; }

        public Rebuild(XElement source)
        {
            _prefix = "s" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source.ToString())))[..8] + "-";
            foreach (var gradient in source.Descendants().Where(e => e.Name.LocalName is "linearGradient" or "radialGradient"))
                if ((string?)gradient.Attribute("id") is { } id) _gradients[id] = gradient;
            foreach (var style in source.Descendants().Where(e => IsSvg(e) && e.Name.LocalName == "style"))
                foreach (Match rule in CssRule().Matches(CssNoise().Replace(style.Value, "")))
                    foreach (var selector in rule.Groups[1].Value.Split(','))
                        _rules.Add((selector.Trim(), Declarations(rule.Groups[2].Value)));
        }

        public void CopyChildren(XElement from, XElement to, int depth)
        {
            if (depth > MaxDepth) Error ??= "This drawing has too many groups inside each other. Ungroup it first.";
            foreach (var child in from.Elements())
            {
                if (Error != null) return;
                var name = child.Name.LocalName;
                if (!IsSvg(child)) continue; // the drawing program's own notes
                if (Unsupported.TryGetValue(name, out var what))
                    Error = $"This SVG contains {what}. Change everything to plain shapes (paths) in your drawing program and save it again.";
                else if (Wrappers.Contains(name))
                {
                    if (name == "a") Removed.Add("link");
                    var group = new XElement("g");
                    CopyAttributes(child, group, Presentation);
                    CopyAttributes(child, group, ["transform"]);
                    CopyChildren(child, group, depth + 1);
                    to.Add(group);
                }
                else if (Shapes.Contains(name) || Containers.Contains(name))
                {
                    var copy = new XElement(name);
                    var stops = child;
                    // Drawing programs keep the colours in one gradient and point to it from others. Join them, so no link is needed.
                    for (var i = 0; i < 5 && !stops.HasElements && Linked(stops) is { } next; i++) stops = next;
                    if (stops != child) CopyAttributes(stops, copy, Geometry);
                    CopyAttributes(child, copy, Geometry);
                    CopyAttributes(child, copy, Presentation);
                    if (InternalReference().Match($"url(#{(string?)child.Attribute("id")})") is { Success: true } id)
                        copy.SetAttributeValue("id", _prefix + id.Groups[1].Value);
                    CopyChildren(stops, copy, depth + 1);
                    to.Add(copy);
                }
                else if (!Harmless.Contains(name)) Removed.Add(name);
            }
        }

        /// <summary>Attributes first, then the file's own style rules, then the style attribute: the later one wins.</summary>
        public void CopyAttributes(XElement from, XElement to, HashSet<string> allowed)
        {
            foreach (var a in from.Attributes().Where(a => !a.IsNamespaceDeclaration))
            {
                var name = a.Name.LocalName;
                if (a.Name.NamespaceName.Length == 0) Set(to, allowed, name, a.Value);
                if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase)) Removed.Add(name.ToLowerInvariant());
                if (name == "href" && Linked(from) == null) Removed.Add("link");
            }
            var classes = ((string?)from.Attribute("class") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(c => "." + c).ToHashSet();
            foreach (var rule in _rules.Where(r => r.Selector == from.Name.LocalName).Concat(_rules.Where(r => classes.Contains(r.Selector))))
                foreach (var (name, value) in rule.Values) Set(to, allowed, name, value);
            foreach (var (name, value) in Declarations((string?)from.Attribute("style") ?? "")) Set(to, allowed, name, value);
        }

        /// <summary>The gradient this one takes its colours from.</summary>
        private XElement? Linked(XElement gradient) =>
            gradient.Name.LocalName is "linearGradient" or "radialGradient"
            && gradient.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value is ['#', .. var id] ? _gradients.GetValueOrDefault(id) : null;

        private void Set(XElement to, HashSet<string> allowed, string name, string value)
        {
            if (!allowed.Contains(name)) return;
            value = value.Trim();
            if (InternalReference().Match(value) is { Success: true } reference)
            {
                if (name is "fill" or "stroke" or "clip-path") to.SetAttributeValue(name, $"url(#{_prefix}{reference.Groups[1].Value})");
                return;
            }
            if (value.Contains("url(", StringComparison.OrdinalIgnoreCase)) Removed.Add("outside file");
            else if (name is "fill" or "stroke" or "stop-color")
            {
                if (value != "inherit" && ColorValue().IsMatch(value)) to.SetAttributeValue(name, Color(value));
            }
            else if (value.Length > 0 && value != "inherit" && PlainValue().IsMatch(value)) to.SetAttributeValue(name, value);
        }

        private static List<(string Name, string Value)> Declarations(string css) =>
            css.Split(';').Select(d => d.Split(':', 2)).Where(d => d.Length == 2)
                .Select(d => (d[0].Trim().ToLowerInvariant(), d[1].Replace("!important", "").Trim())).ToList();

        /// <summary>One spelling for the same colour, so "black", "#000" and "#000000" count as one.</summary>
        private static string Color(string value)
        {
            value = value.ToLowerInvariant();
            return value switch
            {
                "transparent" => "none",
                "currentcolor" => "currentColor",
                "black" => "#000000",
                "white" => "#ffffff",
                _ => value.Length == 4 && value[0] == '#' ? $"#{value[1]}{value[1]}{value[2]}{value[2]}{value[3]}{value[3]}" : value,
            };
        }
    }
}
