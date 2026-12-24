using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Invitations.Themes;

namespace Byohar.Application.Features.ShagunBook;

/// <summary>Turns a Shagun book design plus a wedding's blessings into the book page.</summary>
public static class ShagunBookDocument
{
    /// <summary>
    /// Same isolation as invitation cards (opaque origin: a design's script can't reach the API),
    /// plus <c>allow-downloads</c> for "Save as PDF".
    /// </summary>
    public const string ContentSecurityPolicy =
        "sandbox allow-scripts allow-popups allow-popups-to-escape-sandbox allow-downloads; " +
        "default-src 'none'; " +
        "img-src https: http: data: blob:; media-src https: data: blob:; font-src https: data:; " +
        "style-src 'unsafe-inline' https:; script-src 'unsafe-inline' https:; " +
        "connect-src https: data: blob:; form-action 'none'; base-uri 'none'";

    /// <summary>
    /// For every Hindi book, whatever its design: a Devanagari typeface, and no letter spacing (it tears
    /// joined Hindi letters apart).
    /// </summary>
    private const string HindiStyle = """
        <style>@import url('https://fonts.googleapis.com/css2?family=Tiro+Devanagari+Hindi&display=swap');
        html[lang="hi"] body, html[lang="hi"] body *:not(#book-tools, #book-tools *, #book-hint) {
          font-family: var(--t-font-text, 'Tiro Devanagari Hindi', 'Noto Serif Devanagari', 'Nirmala UI', Georgia, serif) !important;
          letter-spacing: 0 !important; text-transform: none !important; font-style: normal !important;
        }
        html[lang="hi"] body [data-names]:not(#book-hint), html[lang="hi"] body [data-names] *:not(#book-hint) {
          font-family: var(--t-font-names, 'Tiro Devanagari Hindi', 'Noto Serif Devanagari', 'Nirmala UI', Georgia, serif) !important;
        }</style>

        """;

    private static readonly Lazy<string> Tools = new(() => new StringBuilder()
        .Append("<style>\n").Append(InvitationDocument.Asset("book-tools.css")).Append("</style>\n")
        .Append("<div id=\"book-tools\" role=\"toolbar\" aria-label=\"Book\">")
        .Append("<a href=\"?lang=@other\" lang=\"@other\">@otherName</a>")
        .Append("<a href=\"?lang=@lang&amp;file=pdf\" data-action=\"pdf\">")
        .Append("<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" ")
        .Append("stroke-linejoin=\"round\" aria-hidden=\"true\"><path d=\"M12 3v12m0 0-5-5m5 5 5-5M5 21h14\"/></svg>")
        .Append("<span>@save</span></a></div>\n")
        .Append("<div id=\"book-hint\" role=\"status\" data-making=\"@making\" hidden></div>\n")
        .Append("<script>\n").Append(InvitationDocument.Asset("book-tools.js")).Append("</script>\n")
        .ToString());

    /// <summary>"Save as PDF", and a link that opens the same book in the other language.</summary>
    // A sample has no PDF of its own: the server makes one only through a wedding's private link.
    private static string ToolsIn(ShagunBookModel model) => (model.IsSample
            ? Regex.Replace(Tools.Value, "<a [^>]*data-action=\"pdf\".*?</a>", "", RegexOptions.Singleline)
            : Tools.Value)
        .Replace("@otherName", model.IsHindi ? "English" : "हिन्दी").Replace("@other", model.IsHindi ? "en" : "hi")
        .Replace("@lang", model.Language)
        .Replace("@save", InvitationDocument.Encode(model.T["savePdf"])).Replace("@making", InvitationDocument.Encode(model.T["makingPdf"]));

    /// <summary>One sheet is exactly one A4 page: no white strip at its foot and no empty page after it.</summary>
    private const string PdfStyle = """
        <style>@page { size: 210mm 297mm; margin: 0; }
        @media print {
          html, body { margin: 0 !important; padding: 0 !important; }
          .sheet, .sheet.flow { width: 210mm !important; height: 297mm !important; min-height: 0 !important; margin: 0 !important; overflow: hidden !important; }
        }
        *, *::before, *::after { animation: none !important; transition: none !important; }</style>

        """;

    /// <summary>The page the server turns into the PDF: no buttons, no animation.</summary>
    public static string PdfPage(InvitationDesign design, ShagunBookModel model) => Page(design, model, withTools: false, forPdf: true);

    /// <summary>The book for the printer: all its pages, bleed and binding room. Drawn by <c>IPrintPdfRenderer.DrawBookAsync</c>.</summary>
    public static string PressPage(InvitationDesign design, ShagunBookModel model, BookPress press) =>
        Page(design, model, withTools: false, forPdf: true, press);

    /// <param name="withTools">False for files saved to Google Drive, which are opened and printed from Drive.</param>
    public static string Page(InvitationDesign design, ShagunBookModel model, bool withTools = true, bool forPdf = false, BookPress? press = null)
    {
        var data = model.ToJson();
        var body = Placeholders.Render(ThemeStyle.Html(design.Html, design.Look, model.IsHindi), data, htmlEncode: true);
        var title = $"{model.Wedding.Name} · {model.T["theBook"]}";
        var json = JsonSerializer.Serialize(data);

        // Stored Royal templates predate this print fallback. Avoid full-sheet tiled
        // artwork and blur filters in Windows print jobs without changing the preview.
        const string royalPrint = """
            <style media="print">
              .sheet.cover { background: var(--maroon); }
              .sheet.parchment { background: var(--paper); box-shadow: none; }
              .sheet .foil { background: none; color: var(--gold-light); filter: none; }
              .sheet .mandala { filter: none; }
              .sheet .lines { background-image: none; }
              .sheet .line { box-sizing: border-box; border-bottom: .25mm solid var(--line); }
              .sheet .line .who, .sheet .line .amt { border-left: .3mm double var(--rule); }
            </style>
            """;
        var page = new StringBuilder(body.Length + design.Css.Length + design.CompiledScript.Length + 4096);
        page.Append($"<!DOCTYPE html>\n<html lang=\"{model.Language}\">\n<head>\n")
            .Append("<meta charset=\"utf-8\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1, viewport-fit=cover\">\n")
            .Append("<meta name=\"robots\" content=\"noindex, nofollow\">\n")
            .Append("<title>").Append(InvitationDocument.Encode(title)).Append("</title>\n")
            .Append("<style>[hidden]{display:none!important}")
            // Print the design's colours and backgrounds even when "Background graphics" is off.
            .Append("*{-webkit-print-color-adjust:exact;print-color-adjust:exact}</style>\n")
            .Append("<style>\n").Append(InvitationDocument.Guard(ThemeStyle.WithFiles(design.Css, design.Files), "</style")).Append("\n</style>\n")
            .Append(design.Html.Contains("id=\"rb-gold\"", StringComparison.Ordinal) ? royalPrint : string.Empty)
            .Append(model.IsHindi ? HindiStyle : string.Empty)
            .Append(ThemeStyle.Css(design.Look, design.Html, design.Css, model.IsHindi, design.Files))
            .Append(forPdf ? PdfStyle : string.Empty)
            .Append("</head>\n<body>\n")
            .Append(body)
            .Append("\n<script>window.SHAGUN_BOOK = ").Append(json).Append(";</script>\n");
        if (!string.IsNullOrWhiteSpace(design.CompiledScript))
            page.Append("<script>\n").Append(InvitationDocument.Guard(design.CompiledScript, "</script")).Append("\n</script>\n");
        if (press != null)
            page.Append("<script>window.BOOK_PRESS = ").Append(press.ToJson(model.T["blessings"])).Append(";</script>\n<script>\n")
                .Append(InvitationDocument.Asset("book-press.js")).Append("</script>\n");
        page.Append("<script>\n").Append(Invitations.Artwork.ArtworkCode.FitScript(design.Html)).Append(InvitationDocument.Asset("book-pages.js")).Append("</script>\n");
        if (withTools) page.Append(ToolsIn(model));
        page.Append("</body>\n</html>\n");
        return page.ToString();
    }
}
