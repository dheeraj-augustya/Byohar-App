using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations.Themes;

namespace Byohar.Application.Features.Invitations;

/// <summary>
/// The printed version of an invitation card: a design's Print HTML and Print CSS, the wedding's
/// details, our own copies of the fonts and the Fit script (Assets/print-fit.js). Two flat sheets,
/// outside then inside. The admin's preview and the PDF are built from the same page.
/// </summary>
public static partial class PrintCardDocument
{
    /// <summary>Two closed cards of 5 x 7 inches side by side, plus 3 mm bleed on every edge.</summary>
    public const double PageWidthMm = 260;
    public const double PageHeightMm = 183.8;
    public const int PageCount = 2;

    public const string TooLongMessage = "Too many functions or too much text for one card";

    /// <summary>What the Fit script leaves in <c>document.body.dataset.ready</c>.</summary>
    public const string ReadyOk = "ok";

    /// <summary>Body class that leaves out the element with class "guest" (the "Specially for" line).</summary>
    public const string NoGuestLine = "noguest";

    /// <summary>What <c>{{{name}}}</c> can insert in Print HTML: the card's symbol and our ornaments (Assets/art-*.svg).</summary>
    public static readonly IReadOnlyList<string> Drawings = ["symbol", "artCover", "artInner", "artBack"];

    private const string ResourcePrefix = "print-fonts/";

    [GeneratedRegex(@"^([A-Za-z]+)-(\d{3})(i?)\.ttf$")]
    private static partial Regex FontFileName();

    /// <summary>File name to @font-face values, read from the names of the embedded files.</summary>
    private static readonly Dictionary<string, (string Family, string Weight, bool Italic)> Fonts =
        typeof(PrintCardDocument).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Select(n => FontFileName().Match(n[ResourcePrefix.Length..]))
            .Where(m => m.Success)
            .ToDictionary(m => m.Value, m => (Words(m.Groups[1].Value), m.Groups[2].Value, m.Groups[3].Length > 0));

    internal static IEnumerable<(string Family, string File, int Weight, bool Italic)> BuiltInFonts =>
        Fonts.Select(f => (f.Value.Family, f.Key, int.Parse(f.Value.Weight), f.Value.Italic));

    /// <summary>The bytes of one of our print fonts; null when there is no such font.</summary>
    public static byte[]? Font(string fileName)
    {
        if (!Fonts.ContainsKey(fileName)) return null;
        using var stream = typeof(PrintCardDocument).Assembly.GetManifestResourceStream(ResourcePrefix + fileName)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>The complete print page.</summary>
    /// <param name="fontBaseUrl">Where the page reads its fonts from; nothing else can be loaded.</param>
    /// <param name="preview">Adds the cut and fold lines and scales the sheets to the window. Never for a PDF.</param>
    /// <param name="look">The theme of the printed card; its files must be data, as the page can load nothing.</param>
    /// <param name="bodyClass">"nofoil" or "foilonly" for the two files of a gold foil card, and <see cref="NoGuestLine"/>.</param>
    public static string Page(string printHtml, string printCss, InvitationModel model, string fontBaseUrl, bool preview,
        string bodyClass = "", DesignLook? look = null, Func<string, string?>? files = null)
    {
        var hindi = model.Language == "hi";
        var body = Placeholders.Render(ThemeStyle.Html(printHtml, look, hindi), model.ToJson(), htmlEncode: true, new Dictionary<string, string>
        {
            ["symbol"] = model.Head?.Symbol ?? "",
            ["artCover"] = InvitationDocument.Asset("art-cover.svg"),
            ["artInner"] = InvitationDocument.Asset("art-inner.svg"),
            ["artBack"] = InvitationDocument.Asset("art-back.svg"),
        });
        // Only our own scripts carry the nonce, so scripts typed into Print HTML don't run.
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var csp = $"default-src 'none'; style-src 'unsafe-inline'; img-src data:; font-src {fontBaseUrl}/ data:; " +
                  $"script-src 'nonce-{nonce}'; base-uri 'none'; form-action 'none'";

        var page = new StringBuilder(body.Length + printCss.Length + 8192);
        page.Append("<!DOCTYPE html>\n<html lang=\"").Append(model.Language).Append("\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"").Append(InvitationDocument.Encode(csp)).Append("\">\n")
            .Append("<title>").Append(InvitationDocument.Encode(model.Wedding.Name)).Append("</title>\n")
            .Append("<style>\n").Append(FontFaces(fontBaseUrl)).Append("</style>\n")
            .Append("<style>\n").Append(InvitationDocument.Guard(ThemeStyle.WithFiles(printCss, files), "</style")).Append("\n</style>\n")
            .Append(ThemeStyle.Css(look, printHtml, printCss, hindi, files, hasBuiltInFonts: true))
            .Append("<style>body.").Append(NoGuestLine).Append(" .guest{display:none!important}</style>\n");
        if (preview) page.Append("<style>\n").Append(InvitationDocument.Asset("print-preview.css")).Append("</style>\n");
        page.Append("</head>\n<body class=\"").Append(InvitationDocument.Encode(bodyClass)).Append('"').Append(preview ? " data-preview" : "").Append(">\n")
            .Append(body)
            .Append("\n<script nonce=\"").Append(nonce).Append("\">\n").Append(Artwork.ArtworkCode.FitScript(printHtml)).Append(InvitationDocument.Asset("print-fit.js")).Append("</script>\n");
        if (preview)
            page.Append("<script nonce=\"").Append(nonce).Append("\">\n").Append(InvitationDocument.Asset("print-preview.js")).Append("</script>\n");
        return page.Append("</body>\n</html>\n").ToString();
    }

    private static string FontFaces(string baseUrl)
    {
        var css = new StringBuilder();
        foreach (var (file, font) in Fonts)
            css.Append("@font-face{font-family:'").Append(font.Family).Append("';font-weight:").Append(font.Weight)
                .Append(";font-style:").Append(font.Italic ? "italic" : "normal")
                .Append(";font-display:block;src:url('").Append(baseUrl).Append('/').Append(file).Append("') format('truetype')}\n");
        return css.ToString();
    }

    /// <summary>"GreatVibes" to "Great Vibes".</summary>
    private static string Words(string name) => Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
}
