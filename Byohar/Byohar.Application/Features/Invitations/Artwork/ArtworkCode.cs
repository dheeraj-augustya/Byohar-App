using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Domain.Entities.Invitations;

namespace Byohar.Application.Features.Invitations.Artwork;

/// <summary>
/// The code of a design made from artwork: the printed card's sheets, the WhatsApp card (the front picture on the first
/// screen of our Royal card, with its opening doors) or the book's A4 pages. Every measure hangs on <c>--mm</c>, one
/// millimetre of the finished page, so the same box is at the same place on paper and on a phone.
/// </summary>
public sealed partial record ArtworkCode(string Html, string Css, string Script, string? PrintHtml, string? PrintCss)
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// <summary>The script that fits text into the boxes; only pages with boxes get it.</summary>
    public static string FitScript(string html) => html.Contains(" data-box", StringComparison.Ordinal) ? InvitationDocument.Asset("box-fit.js") : "";

    [GeneratedRegex(@"<section class=""hero"">.*?</section>", RegexOptions.Singleline)]
    private static partial Regex Hero();

    public static ArtworkCode Of(DesignKind kind, DesignArtwork artwork)
    {
        var paper = ArtworkPaper.Of(kind);
        return kind == DesignKind.ShagunBook ? Book(paper, artwork) : Card(paper, artwork);
    }

    // ─────────────────────────────── Card ───────────────────────────────

    private static ArtworkCode Card(ArtworkPaper paper, DesignArtwork artwork)
    {
        string Panel(string key, string side) => $"""
              <div class="aw-panel aw-{side} aw-p-{key}">
                <i class="aw-paper"></i>
            {Boxes(paper, artwork, key)}  </div>

            """;
        var print = "<section class=\"sheet outside\">\n" + Panel("back", "l") + Panel("front", "r") + "</section>\n"
            + "<section class=\"sheet inside\">\n" + Panel("left", "l") + Panel("right", "r") + "</section>\n";
        var printCss = Shared + PrintStyle + string.Concat(paper.Pages.Select(p => PageCss(paper, artwork, p.Key, builtInFonts: true)));

        var front = $"""
            <section class="hero aw-hero">
                <div class="aw-front aw-p-front">
                  <i class="aw-paper"></i>
            {Boxes(paper, artwork, "front", ArtworkPaper.GuestLine)}    </div>
                <p class="for">{"{{t.speciallyFor}}"}</p>
                <p class="guest">{"{{guest.name}}"}</p>
              </section>
            """;
        var web = Hero().Replace(InvitationDocument.Asset("royal-card.html"), _ => front, 1);
        var css = InvitationDocument.Asset("royal-card.css") + "\n" + Shared + WebStyle + PageCss(paper, artwork, "front", builtInFonts: false);
        return new(web, css, InvitationDocument.Asset("royal-card.js"), print, printCss);
    }

    // ─────────────────────────────── Book ───────────────────────────────

    private static ArtworkCode Book(ArtworkPaper paper, DesignArtwork artwork)
    {
        bool Shown(string key) => artwork.Pages?.GetValueOrDefault(key) is not { Hidden: true };
        string Sheet(string key, string label, string? instead = null)
        {
            var flows = Flowing(paper, artwork, key);
            return $"""
                  <section class="sheet aw-p-{key}{(flows == null ? "" : " flow")}" aria-label="{label}">
                    <i class="aw-paper" data-keep></i>
                {Boxes(paper, artwork, key, instead: instead)}  </section>

                """;
        }
        var html = "<main class=\"book\">\n"
            + Sheet("cover", "Cover")
            + (Shown("summary") ? Sheet("summary", "Summary") : "")
            + "  {{#ledgerPages}}\n" + Sheet("ledger", "Ledger page {{page}}") + "  {{/ledgerPages}}\n"
            + "  {{^hasEntries}}\n" + Sheet("ledger", "Ledger", instead: "<p class=\"aw-empty\">{{t.emptyNote}}</p>") + "  {{/hasEntries}}\n"
            + (Shown("gifts") ? "  {{#hasGifts}}\n" + Sheet("gifts", "Gifts") + "  {{/hasGifts}}\n" : "")
            + Sheet("last", "Thank you")
            + "</main>\n";
        var css = Shared + BookStyle + string.Concat(paper.Pages.Where(p => Shown(p.Key)).Select(p => PageCss(paper, artwork, p.Key, builtInFonts: false)));
        return new(html, css, BookScript, null, null);
    }

    /// <summary>The box whose rows go on to new pages; it is laid out by the page's margins instead of a fixed place.</summary>
    private static ArtworkBox? Flowing(ArtworkPaper paper, DesignArtwork artwork, string key) =>
        Good(paper, artwork, key).Select(b => b.Box).FirstOrDefault(b => FieldOf(paper, key, b).Flows);

    // ─────────────────────────────── Boxes ───────────────────────────────

    /// <summary>Only boxes without a problem are drawn, whatever was stored.</summary>
    private static IEnumerable<(ArtworkBox Box, string Name)> Good(ArtworkPaper paper, DesignArtwork artwork, string key)
    {
        var page = paper.Pages.First(p => p.Key == key);
        return (artwork.Pages?.GetValueOrDefault(key)?.Boxes ?? []).Take(ArtworkPaper.MaxBoxes)
            .Select((b, i) => (Box: b, Name: $"aw-{key}-{i + 1}"))
            .Where(b => b.Box != null && b.Box.Problem(paper, page) == null);
    }

    private static ArtworkField FieldOf(ArtworkPaper paper, string key, ArtworkBox box) =>
        paper.Pages.First(p => p.Key == key).Fields.First(f => f.Key == box.Shows);

    /// <param name="without">A field this page doesn't show.</param>
    /// <param name="instead">For the ledger of an empty book: takes the place of the table.</param>
    private static string Boxes(ArtworkPaper paper, DesignArtwork artwork, string key, string? without = null, string? instead = null)
    {
        var html = new StringBuilder();
        foreach (var (box, name) in Good(paper, artwork, key))
        {
            var field = FieldOf(paper, key, box);
            if (field.Key == without) continue;
            var content = field.Key == ArtworkPaper.OwnText ? OwnText(paper, box) : field.Html;
            if (instead != null && field.NeedsRows)
            {
                if (field.Key != "ledger") continue;
                content = instead;
            }
            var classes = new StringBuilder("aw-box ").Append(name).Append(" aw-f-").Append(field.Key);
            if (box.Foil) classes.Append(" foil-print");
            if (box.Lines) classes.Append(" aw-lined");
            if (field.Key == ArtworkPaper.GuestLine) classes.Append(" guest-line");
            if (field.Flows) html.Append($"    {content.Replace("class=\"", $"class=\"{classes.Replace("aw-box ", "")} ")}\n");
            else html.Append($"    <div class=\"{classes}\" data-keep data-box{(box.Shrink ? "=\"shrink\"" : "")}><div>{content}</div></div>\n");
        }
        return html.ToString();
    }

    private static string OwnText(ArtworkPaper paper, ArtworkBox box)
    {
        // Typed words are only words: no markup, and no {{placeholders}}.
        static string Words(string text) => InvitationDocument.Encode(text.Trim().Replace("\r", "")).Replace("{", "&#123;").Replace("}", "&#125;").Replace("\n", "<br>");
        var (en, hi) = (box.Text, box.TextHi);
        en = string.IsNullOrWhiteSpace(en) ? hi : en;
        hi = string.IsNullOrWhiteSpace(hi) ? en : hi;
        return en == hi ? $"<p>{Words(en!)}</p>" : $"<p class=\"aw-en\">{Words(en!)}</p><p class=\"aw-hi\">{Words(hi!)}</p>";
    }

    // ─────────────────────────────── Styles ───────────────────────────────

    private static string Mm(decimal value) => $"calc({value.ToString("0.###", Plain)} * var(--mm))";

    private static string PageCss(ArtworkPaper paper, DesignArtwork artwork, string key, bool builtInFonts)
    {
        var art = artwork.Pages?.GetValueOrDefault(key) ?? new ArtworkPage();
        var css = new StringBuilder($".aw-p-{key} > .aw-paper {{ background-color: {(ArtworkBox.IsColor(art.Color) ? art.Color : "#ffffff")};");
        if (DesignArtwork.ThemePicture(art.Picture)) css.Append($" background-image: url('{ThemeStyle.FileMark}{art.Picture}');");
        css.Append(" }\n");
        var faces = new HashSet<string>();
        foreach (var (box, name) in Good(paper, artwork, key))
        {
            var field = FieldOf(paper, key, box);
            css.Append($".{name} {{ color: {box.Color}; text-align: {box.Align}; {Fonts(box.Font, box.FontHi)} --aw-pt: {box.Size.ToString("0.###", Plain)}; --aw-size: {Mm(box.Size * 25.4m / 72)}; {(box.Bold ? "--aw-weight: 700; " : "")}");
            if (field.Flows)
                // Its rows run between these margins on every page it needs.
                css.Append($"}}\n.sheet.aw-p-{key} {{ padding: {Mm(box.Y)} {Mm(paper.Width - box.X - box.W)} {Mm(paper.Height - box.Y - box.H)} {Mm(box.X)}; }}\n");
            else
                css.Append($"left: {Mm(box.X)}; top: {Mm(box.Y)}; width: {Mm(box.W)}; height: {Mm(box.H)}; justify-content: {(box.Vertical switch { "top" => "flex-start", "bottom" => "flex-end", _ => "center" })}; }}\n");
            css.Append($"html[lang='hi'] .{name} {{ {Fonts(box.FontHi, box.Font)} }}\n");
            foreach (var family in new[] { box.Font, box.FontHi, "Tiro Devanagari Hindi" })
                if (family != null && DesignFonts.Find(family) is { } known && !(builtInFonts && known.IsBuiltIn)) AddFace(known, box.Bold);
        }
        return css.ToString();

        void AddFace(FontFamily family, bool bold)
        {
            var wanted = bold ? 700 : 400;
            var face = family.Faces.Where(f => !f.Italic).DefaultIfEmpty(family.Faces[0])
                .MinBy(f => wanted < f.WeightFrom ? f.WeightFrom - wanted : wanted > f.WeightTo ? wanted - f.WeightTo : 0)!;
            if (!faces.Add(face.File)) return;
            css.Insert(0, $"@font-face {{ font-family: '{family.Name}'; font-weight: {face.WeightFrom}{(face.WeightTo > face.WeightFrom ? " " + face.WeightTo : "")}; font-display: block; src: url('{ThemeStyle.FileMark}{face.File}'); }}\n");
        }
    }

    /// <summary>The page's own language first; letters it doesn't have come from the other.</summary>
    private static string Fonts(params string?[] families)
    {
        var known = families.Select(f => f == null ? null : DesignFonts.Find(f)?.Name).OfType<string>().Append("Tiro Devanagari Hindi").Distinct();
        return $"--t-font-text: {string.Join(", ", known.Select(f => $"'{f}'"))}, serif;";
    }

    /// <summary>What a box and its lists look like, on every page and in every document.</summary>
    private const string Shared = """

        /* Made from the Artwork tab. Changes here are lost: change the boxes instead. */
        .aw-paper { position: absolute; background: center / cover no-repeat; }
        .aw-box { position: absolute; display: flex; flex-direction: column; overflow: clip; overflow-clip-margin: calc(4 * var(--mm)); box-sizing: border-box; }
        .aw-box > div { flex: none; width: 100%; }
        .aw-box, .aw-gifts { font-size: calc(var(--aw-size) * var(--k, 1)); line-height: 1.2; font-weight: var(--aw-weight, 400) !important; font-style: normal; font-synthesis: none; letter-spacing: 0; text-transform: none; }
        .aw-box *, .aw-gifts * { box-sizing: border-box; margin: 0; padding: 0; font-family: var(--t-font-text) !important; font-weight: inherit !important; font-style: normal; }
        .aw-box, .aw-gifts { font-family: var(--t-font-text) !important; }
        html[lang='hi'] .aw-box, html[lang='hi'] .aw-gifts { line-height: 1.4; }
        .aw-box p, .aw-box h3 { font-size: 1em; overflow-wrap: break-word; }
        .aw-box .aw-one, .aw-box [data-couple] span { white-space: nowrap; }
        .aw-box [data-couple] span { display: block; }
        .aw-box [data-couple] .aw-and { font-size: .5em; line-height: 1.3; }
        .aw-box .aw-small { font-size: max(.75em, calc(2.83 * var(--mm))); }
        .aw-box .aw-line { height: 1.7em; border-bottom: calc(.25 * var(--mm)) solid currentColor; }
        html[lang='hi'] .aw-en, html:not([lang='hi']) .aw-hi { display: none; }
        .aw-f-symbol > div { height: 100%; }
        .aw-f-symbol .symbol { display: block; width: 100%; height: 100%; max-width: none; max-height: none; margin: 0; color: inherit; object-fit: contain; fill: none; stroke: currentColor; stroke-width: 2.6; stroke-linecap: round; stroke-linejoin: round; }
        .aw-events > div { padding: .32em 0; }
        .aw-events p { font-size: max(.68em, calc(2.83 * var(--mm))); line-height: 1.35; }
        .aw-lined .aw-events > div + div, .aw-lined .aw-sums li, .aw-lined.aw-gifts li { border-top: calc(.2 * var(--mm)) solid; border-color: color-mix(in srgb, currentColor 35%, transparent); }
        .aw-sums { list-style: none; margin-top: .3em; }
        .aw-sums li { display: flex; justify-content: space-between; align-items: baseline; gap: 1em; padding: .28em 0; text-align: left; }
        .aw-sums small { margin-left: .8em; font-size: max(.8em, calc(2.83 * var(--mm))); opacity: .75; }
        .aw-sums b { white-space: nowrap; }

        """;

    private const string PrintStyle = """
        @page { size: 260mm 183.8mm; margin: 0; }
        :root { --mm: 1mm; }
        body { margin: 0; -webkit-print-color-adjust: exact; print-color-adjust: exact; font-variant-numeric: lining-nums; }
        .sheet { position: relative; width: 260mm; height: 183.8mm; overflow: hidden; break-after: page; }
        .sheet:last-of-type { break-after: auto; }
        /* Each picture has 3 mm to cut off on every side; at the fold the next page begins instead. */
        .aw-panel { position: absolute; top: 3mm; width: 127mm; height: 177.8mm; }
        .aw-l { left: 3mm; } .aw-r { left: 130mm; }
        .aw-panel > .aw-paper { inset: -3mm; }
        .aw-l > .aw-paper { clip-path: inset(0 3mm 0 0); } .aw-r > .aw-paper { clip-path: inset(0 0 0 3mm); }
        /* Foil orders: the server adds one of these classes to <body> */
        body.noguest .guest-line { display: none; }
        body.nofoil .foil-print { visibility: hidden; }
        body.foilonly .aw-paper, body.foilonly .aw-box { visibility: hidden; }
        body.foilonly .foil-print, body.foilonly .foil-print * { visibility: visible; color: #000 !important; }

        """;

    private const string WebStyle = """
        .aw-hero { overflow: visible; padding: 24px 0 40px; margin: 0 calc(-22px * var(--t-margin, 1)); align-items: center; }
        .aw-front { --mm: calc(min(100vw, 560px, 66vh) / 127); position: relative; flex: none; width: calc(127 * var(--mm)); height: calc(177.8 * var(--mm)); overflow: hidden; margin-bottom: 30px; box-shadow: 0 24px 60px rgba(0, 0, 0, .45); }
        .aw-front > .aw-paper { inset: calc(-3 * var(--mm)); }
        .inv-capturing .aw-hero { padding-top: 0; }
        .inv-capturing .aw-front { --mm: calc(min(100vw, 560px) / 127); }

        """;

    private const string BookStyle = """
        :root { --mm: 1mm; --fit: 1; }
        html, body { margin: 0; padding: 0; }
        body { background: #2b2622; font-variant-numeric: lining-nums tabular-nums; }
        .book { display: flex; flex-direction: column; align-items: center; gap: 28px; padding: 28px 12px 110px; }
        .sheet { position: relative; box-sizing: border-box; width: 210mm; height: 296.5mm; overflow: hidden; zoom: var(--fit); box-shadow: 0 30px 70px rgba(0, 0, 0, .45); isolation: isolate; }
        .sheet.flow { height: auto; min-height: 296.5mm; }
        .sheet > .aw-paper { inset: 0; z-index: -1; }
        .aw-empty { margin-top: 30%; text-align: center; }
        .aw-f-ledger > div { height: 100%; display: flex; flex-direction: column; }
        .aw-cols, .aw-row { display: grid; grid-template-columns: 7% minmax(0, 1fr) 18% 20% 17%; align-items: center; text-align: left; }
        .aw-cols { flex: none; height: 9mm; font-size: max(.85em, 8pt); border-block: .4mm solid; }
        .aw-cols > span, .aw-row > span { min-width: 0; padding: 0 1.6mm; }
        .aw-cols > :first-child, .aw-row > :first-child { text-align: center; padding: 0; }
        .aw-cols > :last-child, .aw-sum { text-align: right; }
        .aw-row > :first-child { font-size: max(.8em, 8pt); }
        /* Always room for 18 rows, so the lines are at the same place on every page. */
        .aw-rows { flex: 1; min-height: 0; display: grid; grid-template-rows: repeat(18, minmax(0, 1fr)); }
        .aw-lined .aw-row, .aw-lined .aw-carry { border-bottom: .2mm solid; border-color: color-mix(in srgb, currentColor 35%, transparent); }
        .aw-row strong, .aw-row em { display: block; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; line-height: 1.12; }
        .aw-row em { font-size: max(.78em, 8pt); opacity: .8; }
        html[lang='hi'] .aw-row strong, html[lang='hi'] .aw-row em { line-height: 1.32; }
        .aw-gift { font-size: max(.88em, 8pt); line-height: 1.12; display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
        .aw-row .aw-sum { white-space: nowrap; }
        .aw-row .aw-fam { grid-column: 3 / 5; text-align: right; white-space: nowrap; }
        .aw-child > :nth-child(2) { padding-left: 6mm; }
        .aw-carry { flex: none; height: 7.6mm; display: flex; justify-content: space-between; align-items: center; padding: 0 1.6mm; }
        .aw-carry.aw-total { border-block: .4mm solid; }
        .aw-gifts { list-style: none; margin: 0; padding: 0; }
        .aw-gifts li { display: grid; grid-template-columns: 12mm minmax(0, 1fr) auto; gap: 3mm; align-items: baseline; padding: 2.4mm 0; break-inside: avoid; }
        .aw-gifts strong { display: block; overflow-wrap: anywhere; }
        .aw-gifts em, .aw-gifts time, .aw-gifts li > span { font-size: max(.82em, 8pt); opacity: .85; }
        .aw-gifts li > span { text-align: center; }
        @page { size: A4; margin: 0; }
        @media print {
          body { background: none; }
          .book { display: block; padding: 0; }
          .sheet { zoom: 1; box-shadow: none; break-after: page; }
          .sheet:last-child { break-after: auto; }
        }

        """;

    /// <summary>Makes the A4 pages as wide as the phone; printing always uses their real size.</summary>
    private const string BookScript = """
        (() => {
          const root = document.documentElement;
          const fit = () => root.style.setProperty('--fit', String(Math.max(0.3, Math.min(1, (Math.min(innerWidth, root.clientWidth) - 24) / (210 * 96 / 25.4)))));
          fit();
          addEventListener('resize', fit);
        })();
        """;
}
