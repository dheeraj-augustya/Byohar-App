using Byohar.Domain.Entities.Invitations;

namespace Byohar.Application.Features.Invitations.Artwork;

/// <summary>Something a box can show.</summary>
/// <param name="Html">Filled like any design's HTML. Our own code only: never typed by an admin.</param>
/// <param name="Kind">"text", "list" (as long as the wedding makes it) or "drawing".</param>
public sealed record ArtworkField(string Key, string Name, string Html, string Kind = "text")
{
    public decimal LeastWidth { get; init; }
    public decimal LeastHeight { get; init; }

    /// <summary>0 = no limit of its own.</summary>
    public decimal MostSize { get; init; }
    public bool Required { get; init; }
    public bool OnePerPage { get; init; }

    /// <summary>Its rows go on to a new page when the box is full.</summary>
    public bool Flows { get; init; }

    /// <summary>Only known on a page that has rows: left out when the book is still empty.</summary>
    public bool NeedsRows { get; init; }
}

/// <param name="Optional">The design can leave this page out.</param>
public sealed record ArtworkPaperPage(string Key, string Name, List<ArtworkField> Fields, bool Optional = false, bool NeedsPicture = false);

/// <summary>The finished size of a page in millimetres, and which pages there are.</summary>
/// <param name="Bleed">How far a picture goes over the cut line on every side.</param>
/// <param name="Safe">Text closer to the edge than this may be cut.</param>
public sealed record ArtworkPaper(decimal Width, decimal Height, decimal Bleed, decimal Safe, List<ArtworkPaperPage> Pages)
{
    public const int MaxBoxes = 40;
    public const string OwnText = "text";

    /// <summary>The guest's name line of the printed card; the WhatsApp card has the guest's name below the picture.</summary>
    public const string GuestLine = "guestLine";

    private static readonly ArtworkField Own = new(OwnText, "Your own text", "");
    private const string Family = "{{#wedding.hostFamily}}{{wedding.hostFamily}}{{/wedding.hostFamily}}{{^wedding.hostFamily}}{{t.theFamily}}{{/wedding.hostFamily}}";

    private static readonly List<ArtworkField> CardFields =
    [
        new("names", "Couple's names, one below the other", "<p data-couple=\"lines\">{{wedding.name}}</p>"),
        new("namesLine", "Couple's names in one line", "<p class=\"aw-one\">{{wedding.name}}</p>"),
        new("name1", "First name", "<p class=\"aw-one\" data-couple=\"1\">{{wedding.name}}</p>"),
        new("name2", "Second name", "<p class=\"aw-one\" data-couple=\"2\">{{wedding.name}}</p>"),
        new("date", "Date", "<p>{{ceremony.day}} {{ceremony.month}} {{ceremony.year}}</p>"),
        new("dateDay", "Date with the day", "<p>{{ceremony.dateText}}</p>"),
        new("time", "Time", "<p>{{ceremony.timeText}}</p>"),
        new("place", "Place", "<p>{{ceremony.location}}</p>"),
        new("function", "Name of the function", "<p>{{ceremony.title}}</p>"),
        new("functions", "All functions", "<div class=\"aw-events\">{{#events}}<div><h3>{{title}}</h3><p>{{dateText}}{{#timeText}} · {{timeText}}{{/timeText}}</p>{{#location}}<p>{{location}}</p>{{/location}}</div>{{/events}}</div>", "list") { LeastWidth = 40, LeastHeight = 30 },
        new("family", "Parents or family", $"<p>{Family}</p>"),
        new("regards", "Greeting and family", $"<p class=\"aw-small\">{{{{t.regards}}}}</p><p>{Family}</p>"),
        new("blessing", "Blessing line", "{{#blessing}}<p>{{blessing}}</p>{{/blessing}}"),
        new("symbol", "Symbol", "{{{symbol}}}", "drawing"),
        new("together", "“Together with their families”", "<p>{{t.together}}</p>"),
        new("message", "Invitation message", "<p>{{t.message}}</p>"),
        new("celebrations", "Heading of the functions", "<p>{{t.celebrations}}</p>"),
        new(GuestLine, "Line for the guest's name", "<p>{{t.speciallyFor}}</p><p class=\"aw-line\"></p>"),
        new("contact", "Help and phone number", "{{#wedding.contact}}<p class=\"aw-small\">{{t.contact}}</p><p>{{wedding.contact}}</p>{{/wedding.contact}}"),
        Own,
    ];

    private static readonly List<ArtworkField> BookFields =
    [
        new("names", "Couple's names, one below the other", "<p data-couple=\"lines\">{{wedding.name}}</p>"),
        new("namesLine", "Couple's names in one line", "<p class=\"aw-one\">{{wedding.name}}</p>"),
        new("name1", "First name", "<p class=\"aw-one\" data-couple=\"1\">{{wedding.name}}</p>"),
        new("name2", "Second name", "<p class=\"aw-one\" data-couple=\"2\">{{wedding.name}}</p>"),
        new("date", "Wedding date", "<p>{{wedding.dateText}}</p>"),
        new("ceremonies", "Names of the functions", "<p>{{wedding.ceremoniesText}}</p>"),
        new("title", "Name of the book", "<p>{{t.bookTitle}}</p>"),
        new("subtitle", "Line below the name", "<p>{{t.bookSubtitle}}</p>"),
        new("preparedOn", "Date the book was made", "<p>{{t.preparedOn}} {{wedding.preparedOn}}</p>"),
        Own,
    ];

    private static readonly List<ArtworkField> SummaryFields =
    [
        new("heading", "Heading", "<p>{{t.summary}}</p>"),
        new("totalLabel", "“Total shagun received”", "<p>{{t.totalReceived}}</p>"),
        new("total", "Total shagun", "<p class=\"aw-one\">{{totals.cashText}}</p>"),
        new("totalWords", "Total in words", "<p>{{totals.cashWords}}</p>"),
        new("entries", "Number of blessings", "<p>{{totals.entriesText}}</p>"),
        new("families", "Number of families", "<p>{{totals.familiesText}}</p>"),
        new("giftCount", "Number of gifts", "<p>{{totals.giftsText}}</p>"),
        new("byFunction", "Total of each function", "{{#hasCeremonies}}<h3>{{t.byCeremony}}</h3><ul class=\"aw-sums\">{{#ceremonies}}<li><span>{{title}}<small>{{entriesText}}</small></span><b>{{cashText}}</b></li>{{/ceremonies}}</ul>{{/hasCeremonies}}", "list") { LeastWidth = 60, LeastHeight = 30 },
        new("byRelation", "Total of each relation", "{{#hasRelations}}<h3>{{t.byRelation}}</h3><ul class=\"aw-sums\">{{#relations}}<li><span>{{name}}<small>{{entries}}</small></span><b>{{cashText}}</b></li>{{/relations}}</ul>{{/hasRelations}}", "list") { LeastWidth = 60, LeastHeight = 30 },
    ];

    private const string LedgerTable = """
        <div class="aw-cols"><span>{{t.no}}</span><span>{{t.nameRelation}}</span><span>{{t.ceremony}}</span><span>{{t.gift}}</span><span>{{t.shagunRs}}</span></div>
        <div class="aw-carry">{{#broughtForwardText}}<span>{{t.broughtForward}}</span><b>{{broughtForwardText}}</b>{{/broughtForwardText}}</div>
        <div class="aw-rows">
        {{#rows}}<div class="aw-row{{#isChild}} aw-child{{/isChild}}"><span>{{no}}</span><span><strong>{{name}}</strong>{{#detail}}<em>{{detail}}</em>{{/detail}}</span>
          {{#isFamily}}<span class="aw-fam">{{t.familyTotal}} <b>{{familyTotalText}}</b></span>{{/isFamily}}{{^isFamily}}<span><strong>{{ceremony}}</strong><em>{{dateText}}</em></span><span class="aw-gift">{{gifts}}</span>{{/isFamily}}
          <span class="aw-sum">{{cashText}}</span></div>
        {{/rows}}
        </div>
        <div class="aw-carry"><span>{{t.pageTotal}}</span><b>{{pageTotalText}}</b></div>
        <div class="aw-carry aw-total"><span>{{#isLast}}{{t.grandTotal}}{{/isLast}}{{^isLast}}{{t.carriedForward}}{{/isLast}}</span><b>{{carriedForwardText}}</b></div>
        """;

    private static readonly List<ArtworkField> LedgerFields =
    [
        new("ledger", "Table of blessings", LedgerTable, "list") { LeastWidth = 160, LeastHeight = 210, MostSize = 12, Required = true, OnePerPage = true, NeedsRows = true },
        new("page", "Page number", "<p>{{t.page}} {{page}} {{t.of}} {{totals.pages}}</p>") { NeedsRows = true },
    ];

    private static readonly List<ArtworkField> GiftFields =
    [
        new("gifts", "List of gifts", "<ol class=\"aw-gifts\">{{#giftEntries}}<li><span>{{ref}}</span><div><strong>{{gifts}}</strong><em>{{t.from}} {{name}}{{#by}} · {{by}}{{/by}}{{#relation}} · {{relation}}{{/relation}}</em></div><time>{{dateText}}</time></li>{{/giftEntries}}</ol>", "list") { LeastWidth = 100, LeastHeight = 80, MostSize = 20, Required = true, OnePerPage = true, Flows = true },
        new("heading", "Heading", "<p>{{t.giftRegister}}</p>"),
    ];

    private static readonly List<ArtworkField> BackFields =
    [
        new("thanks", "“Thank you”", "<p>{{t.thanks}}</p>"),
        new("note", "Thank-you note", "<p>{{t.note}}</p>"),
        new("letter", "Letter with the number of families", "<p>{{t.letterStart}} {{wedding.name}}</p><p>{{totals.familiesText}} · {{totals.entriesText}}</p><p>{{t.letterEnd}}</p>"),
        new("behalf", "“On behalf of the family”", "<p>{{t.onBehalf}}</p>"),
    ];

    private static readonly ArtworkPaper Card = new(127, 177.8m, 3, 5,
    [
        new("front", "Front", CardFields, NeedsPicture: true),
        new("left", "Inside left", CardFields),
        new("right", "Inside right", CardFields),
        new("back", "Back", CardFields),
    ]);

    private static readonly ArtworkPaper Book = new(210, 297, 0, 10,
    [
        new("cover", "Cover", BookFields, NeedsPicture: true),
        new("summary", "Summary", [.. SummaryFields, .. BookFields], Optional: true),
        new("ledger", "Ledger", [.. LedgerFields, .. BookFields]),
        new("gifts", "Gifts", [.. GiftFields, .. BookFields], Optional: true),
        new("last", "Last page", [.. BackFields, .. BookFields]),
    ]);

    public static ArtworkPaper Of(DesignKind kind) => kind == DesignKind.ShagunBook ? Book : Card;

    /// <summary>What a new design starts with: ready boxes on every page, so one uploaded picture is already a whole card.</summary>
    public static DesignArtwork Start(DesignKind kind)
    {
        const string script = "Great Vibes", hindi = "Amita", serif = "Cormorant Garamond";
        ArtworkBox Box(string shows, decimal x, decimal y, decimal w, decimal h, decimal size, string color = "#3a1218") =>
            new() { Shows = shows, X = x, Y = y, W = w, H = h, Size = size, Color = color, Font = serif, FontHi = "Tiro Devanagari Hindi" };
        ArtworkBox Name(string shows, decimal x, decimal y, decimal w, decimal h, decimal size) =>
            new() { Shows = shows, X = x, Y = y, W = w, H = h, Size = size, Color = "#7a1b2d", Font = script, FontHi = hindi, Bold = true };
        ArtworkPage Page(params ArtworkBox[] boxes) => new() { Color = "#fbf6ea", Boxes = [.. boxes] };
        if (kind != DesignKind.ShagunBook)
            return new DesignArtwork
            {
                Pages = new()
                {
                    ["front"] = Page(Box("blessing", 18, 20, 91, 10, 14), Box("together", 18, 48, 91, 8, 12), Name("names", 14, 58, 99, 62, 46),
                        Box("date", 18, 126, 91, 10, 17), Box("place", 18, 138, 91, 14, 13)),
                    ["left"] = Page(Box(GuestLine, 20, 36, 87, 24, 13), Box("message", 18, 68, 91, 48, 14), Box("regards", 18, 122, 91, 22, 15)),
                    ["right"] = Page(Name("celebrations", 15, 16, 97, 15, 25), Box("functions", 15, 35, 97, 125, 17)),
                    ["back"] = Page(Box("contact", 20, 138, 87, 16, 13)),
                },
            };
        var ledger = Box("ledger", 14, 36, 182, 246, 11);
        var gifts = Box("gifts", 20, 48, 170, 226, 13);
        (ledger.Align, ledger.Vertical, gifts.Align, gifts.Vertical) = ("left", "top", "left", "top");
        return new DesignArtwork
        {
            Pages = new()
            {
                ["cover"] = Page(Name("title", 25, 60, 160, 28, 48), Box("subtitle", 30, 90, 150, 12, 17), Name("names", 25, 118, 160, 76, 50), Box("date", 30, 204, 150, 12, 18)),
                ["summary"] = Page(Name("heading", 25, 24, 160, 20, 32), Box("totalLabel", 30, 52, 150, 10, 14), Name("total", 25, 62, 160, 22, 40), Box("totalWords", 30, 86, 150, 12, 13),
                    Box("families", 25, 104, 52, 10, 14), Box("entries", 79, 104, 52, 10, 14), Box("giftCount", 133, 104, 52, 10, 14), Box("byFunction", 25, 122, 160, 74, 13), Box("byRelation", 25, 200, 160, 72, 12)),
                ["ledger"] = Page(Name("title", 35, 10, 140, 15, 24), Box("page", 35, 25, 140, 7, 10), ledger),
                ["gifts"] = Page(Name("heading", 25, 22, 160, 18, 30), gifts),
                ["last"] = Page(Name("thanks", 25, 92, 160, 26, 46), Box("letter", 30, 124, 150, 48, 16), Box("behalf", 30, 182, 150, 12, 14)),
            },
        };
    }
}
