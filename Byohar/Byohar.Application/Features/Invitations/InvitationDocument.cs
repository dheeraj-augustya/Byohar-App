using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations.Themes;

namespace Byohar.Application.Features.Invitations;

/// <summary>The parts of a design needed to draw it (a saved template or the admin's unsaved draft).</summary>
public sealed record InvitationDesign(string Html, string Css, string CompiledScript, string MessageTemplate,
    string? CoverImageUrl)
{
    /// <summary>The theme of this page. Null = the design as its code says.</summary>
    public DesignLook? Look { get; init; }

    /// <summary>Where the theme's fonts and pictures are.</summary>
    public Func<string, string?>? Files { get; init; }
}

/// <summary>Turns a design plus a guest's data into the invitation page and the WhatsApp text.</summary>
public static partial class InvitationDocument
{
    /// <summary>
    /// Content-Security-Policy for the invitation page. <c>sandbox</c> gives the page an opaque
    /// origin, so a design's script can't read the API's cookies or storage or call it as the
    /// page. Images, fonts and scripts may come from https CDNs (Google Fonts, GSAP…).
    /// Downloads and https reads are allowed for "Download card", which fetches the design's
    /// fonts and images to draw them into the picture.
    /// </summary>
    public const string ContentSecurityPolicy =
        "sandbox allow-scripts allow-popups allow-popups-to-escape-sandbox allow-downloads; " +
        "default-src 'none'; " +
        "img-src https: http: data: blob:; media-src https: data: blob:; font-src https: data:; " +
        "style-src 'unsafe-inline' https:; script-src 'unsafe-inline' https:; " +
        "connect-src https: data: blob:; form-action 'none'; base-uri 'none'";

    /// <summary>The policy also lets a page read theme fonts from this server when it runs without https (a test computer).</summary>
    public static string PolicyFor(string policy, string server) => !server.StartsWith("http://", StringComparison.Ordinal) ? policy
        : policy.Replace("font-src https:", $"font-src {server} https:").Replace("connect-src https:", $"connect-src {server} https:");

    /// <summary>What <c>{{{name}}}</c> can insert in a card's HTML.</summary>
    public static readonly IReadOnlyList<string> Drawings = ["symbol"];

    /// <summary>The symbol's size and line style on every design; a design only gives it a colour and its space.</summary>
    private const string SymbolCss =
        "<style>.symbol{display:block;flex:none;width:130px;height:auto;max-width:100%;max-height:112px;margin:0 auto 14px;object-fit:contain;" +
        "fill:none;stroke:currentColor;stroke-width:2.6;stroke-linecap:round;stroke-linejoin:round}</style>\n";

    private static readonly Lazy<string> SaveCardCss = new(() => Asset("save-card.css"));
    private static readonly Lazy<string> SaveCardJs = new(() => Asset("save-card.js"));
    private static readonly Lazy<string> HtmlToImage = new(() => Asset("html-to-image.js"));

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExtraBlankLines();

    /// <summary>The complete HTML page for one guest.</summary>
    public static string Page(InvitationDesign design, InvitationModel model)
    {
        var data = model.ToJson();
        var body = Placeholders.Render(ThemeStyle.Html(design.Html, design.Look, model.Language == "hi"), data, htmlEncode: true,
            new Dictionary<string, string> { ["symbol"] = model.Head?.WebSymbol ?? "" });

        var t = model.T;
        var title = string.IsNullOrWhiteSpace(model.Ceremony.Title)
            ? $"{model.Wedding.Name} · {t["invitation"]}"
            : $"{model.Wedding.Name} · {model.Ceremony.Title}";
        var description = t[string.IsNullOrEmpty(model.Ceremony.DateText) ? "shareLineNoDate" : "shareLine"];

        // System.Text.Json escapes <, > and & by default, so the data can't close the script tag.
        var json = JsonSerializer.Serialize(ScriptData.For(data, design.CompiledScript));
        var fileName = string.Join(" - ", new[] { t["invitation"], model.Wedding.Name, model.Guest.Name }.Where(p => p.Length > 0));

        var page = new StringBuilder(body.Length + design.Css.Length + design.CompiledScript.Length + 2048);
        page.Append("<!DOCTYPE html>\n<html lang=\"").Append(model.Language).Append(model.Head == null ? "\">" : "\" data-top>").Append("\n<head>\n")
            .Append("<meta charset=\"utf-8\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1, viewport-fit=cover\">\n")
            .Append("<meta name=\"robots\" content=\"noindex, nofollow\">\n")
            .Append("<title>").Append(Encode(title)).Append("</title>\n")
            .Append("<meta property=\"og:type\" content=\"website\">\n")
            .Append("<meta property=\"og:title\" content=\"").Append(Encode(title)).Append("\">\n")
            .Append("<meta property=\"og:description\" content=\"").Append(Encode(description)).Append("\">\n");
        if (IsWebUrl(design.CoverImageUrl))
            page.Append("<meta property=\"og:image\" content=\"").Append(Encode(design.CoverImageUrl!)).Append("\">\n")
                .Append("<meta name=\"twitter:card\" content=\"summary_large_image\">\n");
        // What "Download card" calls the picture.
        page.Append("<meta name=\"invitation-file\" content=\"").Append(Encode(fileName)).Append("\">\n");
        // The base rule keeps the hidden attribute working even when a design sets display on that element.
        page.Append("<style>[hidden]{display:none!important}</style>\n");
        if (model.Head?.WebSymbol != null) page.Append(SymbolCss);
        page.Append("<style>\n").Append(Guard(ThemeStyle.WithFiles(design.Css, design.Files), "</style")).Append("\n</style>\n")
            .Append(ThemeStyle.Css(design.Look, design.Html, design.Css, model.Language == "hi", design.Files))
            .Append("</head>\n<body>\n")
            .Append(body)
            .Append("\n<script>window.INVITATION = ").Append(json).Append(";</script>\n");
        if (!string.IsNullOrWhiteSpace(design.CompiledScript))
            page.Append("<script>\n").Append(Guard(design.CompiledScript, "</script")).Append("\n</script>\n");
        if (Artwork.ArtworkCode.FitScript(design.Html) is { Length: > 0 } fit) page.Append("<script>\n").Append(fit).Append("</script>\n");
        AppendSaveCard(page, t);
        page.Append("</body>\n</html>\n");
        return page.ToString();
    }

    /// <summary>The WhatsApp text for one guest (plain text, no escaping; WhatsApp *bold* works).</summary>
    public static string Message(InvitationDesign design, InvitationModel model)
    {
        var text = Placeholders.Render(design.MessageTemplate, model.ToJson(), htmlEncode: false);
        return ExtraBlankLines().Replace(text.Replace("\r\n", "\n"), "\n\n").Trim();
    }

    /// <summary>The "Download card" button, its sheet and the scripts behind them (see Assets/save-card.js).</summary>
    private static void AppendSaveCard(StringBuilder page, Dictionary<string, string> t)
    {
        string Text(string key) => Encode(t[key]);
        const string downloadIcon =
            "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" " +
            "stroke-linejoin=\"round\" aria-hidden=\"true\"><path d=\"M12 3v12m0 0-5-5m5 5 5-5M5 21h14\"/></svg>";
        const string shareIcon =
            "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" " +
            "stroke-linejoin=\"round\" aria-hidden=\"true\"><path d=\"M12 15V3m0 0L7 8m5-5 5 5M5 12v7a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-7\"/></svg>";

        page.Append("<style>\n").Append(SaveCardCss.Value).Append("</style>\n")
            .Append("<button id=\"inv-save\" type=\"button\">").Append(downloadIcon).Append("<span>").Append(Text("downloadCard")).Append("</span></button>\n")
            .Append("<div id=\"inv-sheet\" role=\"dialog\" aria-modal=\"true\" aria-label=\"").Append(Text("cardReady"))
            // The words save-card.js shows as it goes.
            .Append("\" data-working=\"").Append(Text("preparingCard")).Append("\" data-ready=\"").Append(Text("cardReady"))
            .Append("\" data-error=\"").Append(Text("cardFailed")).Append("\" data-hint=\"").Append(Text("saveHint"))
            .Append("\" data-hint-apple=\"").Append(Text("saveHintApple")).Append("\" data-failed=\"").Append(Text("saveError"))
            .Append("\" hidden>")
            .Append("<div class=\"inv-panel\">")
            .Append("<div class=\"inv-head\"><h2>").Append(Text("preparingCard")).Append("</h2>")
            .Append("<button class=\"inv-close\" type=\"button\" aria-label=\"").Append(Text("close")).Append("\">×</button></div>")
            .Append("<div class=\"inv-shot\" aria-live=\"polite\"></div>")
            .Append("<p class=\"inv-hint\" hidden></p>")
            .Append("<div class=\"inv-actions\">")
            .Append("<a class=\"inv-btn primary\" data-action=\"download\" href=\"#\" hidden>").Append(downloadIcon).Append(Text("download")).Append("</a>")
            .Append("<button class=\"inv-btn secondary\" data-action=\"share\" type=\"button\" hidden>").Append(shareIcon).Append(Text("share")).Append("</button>")
            .Append("</div></div></div>\n")
            .Append("<script>\n").Append(HtmlToImage.Value).Append("\n</script>\n")
            .Append("<script>\n").Append(SaveCardJs.Value).Append("</script>\n");
    }

    /// <summary>The script of the "Test" button; see Assets/fit-test.js.</summary>
    public static string FitTest => Asset("fit-test.js");

    internal static string Asset(string name)
    {
        using var stream = typeof(InvitationDocument).Assembly.GetManifestResourceStream("invitation-assets/" + name)
            ?? throw new InvalidOperationException($"Invitation asset {name} is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static bool IsWebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    internal static string Encode(string text) => WebUtility.HtmlEncode(text);

    /// <summary>Stops CSS or script text from ending its own tag early.</summary>
    internal static string Guard(string code, string closingTag) =>
        code.Replace(closingTag, "<\\/" + closingTag[2..], StringComparison.OrdinalIgnoreCase);
}
