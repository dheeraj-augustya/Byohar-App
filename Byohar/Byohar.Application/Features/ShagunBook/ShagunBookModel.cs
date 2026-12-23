using System.Globalization;
using System.Text.Json;
using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Shagun;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.Shagun;

namespace Byohar.Application.Features.ShagunBook;

/// <summary>
/// Everything a Shagun book design can show. Placeholders read it as <c>{{totals.cashText}}</c>,
/// <c>{{#ledgerPages}}…{{/ledgerPages}}</c>; scripts read the same data from <c>window.SHAGUN_BOOK</c>.
/// Add fields, never rename: every saved design depends on these names.
/// </summary>
public sealed class ShagunBookModel
{
    public BookWedding Wedding { get; init; } = new();
    public BookTotals Totals { get; init; } = new();

    /// <summary>Ceremonies that received shagun, in date order.</summary>
    public List<BookCeremony> Ceremonies { get; init; } = new();

    /// <summary>Every blessing, numbered from 1: families in the order they first gave, each family's together.</summary>
    public List<BookEntry> Entries { get; init; } = new();

    /// <summary>
    /// The same entries cut into ledger pages of <see cref="ShagunBookBuilder.RowsPerPage"/>, each with the total
    /// brought forward from earlier pages and carried to the next, as in a bahi-khata.
    /// </summary>
    public List<BookLedgerPage> LedgerPages { get; init; } = new();

    /// <summary>Entries with a gift, for the gift register.</summary>
    public List<BookEntry> GiftEntries { get; init; } = new();

    /// <summary>The five families who gave the most cash, each with its total.</summary>
    public List<BookEntry> Top { get; init; } = new();

    /// <summary>Blessings grouped by relation ("Mama ji", "Friends"…), largest first.</summary>
    public List<BookGroup> Relations { get; init; } = new();

    public bool HasGifts => GiftEntries.Count > 0;
    public bool HasTop => Top.Count > 0;
    public bool HasCeremonies => Ceremonies.Count > 0;
    public bool HasRelations => Relations.Count > 0;
    public bool HasEntries => Entries.Count > 0;

    /// <summary>False with a single entry or no cash: then the highest, the average and percentages say nothing.</summary>
    public bool HasFigures => Entries.Count > 1 && Totals.Cash > 0;

    /// <summary>"en" or "hi": the language of every text in this model.</summary>
    public string Language { get; init; } = "en";
    public bool IsHindi => Language == "hi";
    public bool IsEnglish => !IsHindi;

    /// <summary>The book's own words in its language, for <c>{{t.families}}</c> (Assets/book-texts.json).</summary>
    public Dictionary<string, string> T { get; init; } = new();

    /// <summary>True on design previews (sample families, not real blessings).</summary>
    public bool IsSample { get; init; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, Json);
}

public sealed class BookWedding
{
    public string Name { get; init; } = string.Empty;

    /// <summary>The wedding's main day: "10 February 2027" (the last ceremony), or empty.</summary>
    public string DateText { get; init; } = string.Empty;

    public string Year { get; init; } = string.Empty;

    /// <summary>"Haldi · Sangeet · Shubh Vivah".</summary>
    public string CeremoniesText { get; init; } = string.Empty;

    /// <summary>"22 December 2026": when this book was made.</summary>
    public string PreparedOn { get; init; } = string.Empty;
}

public sealed class BookTotals
{
    public decimal Cash { get; init; }

    /// <summary>"₹4,51,100".</summary>
    public string CashText { get; init; } = "₹0";

    /// <summary>"Four Lakh Fifty-One Thousand One Hundred Rupees Only".</summary>
    public string CashWords { get; init; } = string.Empty;

    public int Entries { get; init; }

    /// <summary>Different families who gave.</summary>
    public int Families { get; init; }

    public int Gifts { get; init; }

    /// <summary>"Family" or "Families", for a label beside the number.</summary>
    public string EntriesLabel { get; init; } = string.Empty;
    public string FamiliesLabel { get; init; } = string.Empty;
    public string GiftsLabel { get; init; } = string.Empty;

    /// <summary>"1 family", "26 families", for use in a sentence.</summary>
    public string EntriesText { get; init; } = string.Empty;
    public string FamiliesText { get; init; } = string.Empty;
    public string GiftsText { get; init; } = string.Empty;
    public int Pages { get; init; }
    public string AverageText { get; init; } = "₹0";
    public string HighestText { get; init; } = "₹0";
}

public sealed class BookCeremony
{
    public string Title { get; init; } = string.Empty;
    public string DateText { get; init; } = string.Empty;
    public string? Location { get; init; }
    public int Entries { get; init; }

    /// <summary>"1 blessing", "12 blessings".</summary>
    public string EntriesText { get; init; } = string.Empty;
    public decimal Cash { get; init; }
    public string CashText { get; init; } = "₹0";

    /// <summary>Share of all cash, 0–100 (for bars).</summary>
    public int Share { get; init; }
}

public sealed class BookEntry
{
    /// <summary>1, 2, 3… in the order received.</summary>
    public int No { get; init; }

    /// <summary>The number in the family-grouped ledger: "1", or "1.2" for the family's second entry.</summary>
    public string Ref { get; init; } = string.Empty;

    /// <summary>The main guest, under whom the family is recorded.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>"by Ramesh (son)" when someone else of the family gave it.</summary>
    public string? By { get; init; }
    public string Initials { get; init; } = string.Empty;
    public string? Relation { get; init; }
    public string? City { get; init; }
    public string? Mobile { get; init; }
    public string? Ceremony { get; init; }
    public decimal Cash { get; init; }
    public bool HasCash => Cash > 0;

    /// <summary>"₹11,000", or "–" when only a gift was given.</summary>
    public string CashText { get; init; } = "–";

    public string? Gifts { get; init; }
    public string? Notes { get; init; }

    /// <summary>"10 Feb 2027".</summary>
    public string DateText { get; init; } = string.Empty;

    /// <summary>Position in the top list (1–5); 0 elsewhere.</summary>
    public int Rank { get; init; }
}

public sealed class BookLedgerPage
{
    /// <summary>1-based ledger page number.</summary>
    public int Page { get; init; }

    public bool IsFirst { get; init; }
    public bool IsLast { get; init; }
    public List<BookEntry> Entries { get; init; } = new();

    /// <summary>
    /// The page grouped by family, at most <see cref="ShagunBookBuilder.RowsPerPage"/> rows: a family that gave
    /// once is one row; one that gave more has a heading row (<c>isFamily</c>) and a row for each blessing (<c>isChild</c>).
    /// </summary>
    public List<BookRow> Rows { get; init; } = new();

    /// <summary>Cash on this page.</summary>
    public string PageTotalText { get; init; } = "₹0";

    /// <summary>Total of all earlier pages (empty on the first page).</summary>
    public string BroughtForwardText { get; init; } = string.Empty;

    /// <summary>Running total at the end of this page.</summary>
    public string CarriedForwardText { get; init; } = "₹0";
}

public sealed class BookRow
{
    /// <summary>"1", "1.1", "1.2", "2"…</summary>
    public string No { get; init; } = string.Empty;
    public bool IsFamily { get; init; }
    public bool IsChild { get; init; }
    public string Name { get; init; } = string.Empty;

    /// <summary>Relation, city and who handed it over, in one line.</summary>
    public string? Detail { get; init; }
    public string? Ceremony { get; init; }
    public string? DateText { get; init; }
    public string? Gifts { get; init; }

    /// <summary>Empty on a heading row, so the column adds up to the page total.</summary>
    public string? CashText { get; init; }

    /// <summary>Only on a heading row: everything the family gave.</summary>
    public string? FamilyTotalText { get; init; }
}

public sealed class BookGroup
{
    public string Name { get; init; } = string.Empty;
    public int Entries { get; init; }
    public string CashText { get; init; } = "₹0";
    public int Share { get; init; }
}

/// <summary>One blessing as stored, before it is shaped for the book.</summary>
public sealed record BookSource(string Name, string? Relation, string? City, string? Mobile, string? Ceremony,
    decimal Cash, string? Gifts, string? Notes, DateTime ReceivedOnUtc)
{
    /// <summary>The main guest's id; entries of the same family are shown together. Null = by name.</summary>
    public Guid? Family { get; init; }
    public string? NameHi { get; init; }
    public string? CityHi { get; init; }

    /// <summary>Who of the family gave it; null = the main guest.</summary>
    public string? Giver { get; init; }
    public string? GiverHi { get; init; }
    public MemberRelation? GiverRelation { get; init; }
    public string? CeremonyHi { get; init; }
    public string? GiftsHi { get; init; }
    public string? NotesHi { get; init; }
}

/// <summary>A ceremony as stored.</summary>
public sealed record BookCeremonySource(string Title, DateTime Date, string? Location, string? TitleHi = null, string? LocationHi = null);

/// <summary>The words printed in the book, in both languages.</summary>
public static class BookTexts
{
    private sealed record Line(string Key, string English, string Hindi);

    private static readonly List<Line> Lines =
        JsonSerializer.Deserialize<List<Line>>(InvitationDocument.Asset("book-texts.json"), JsonSerializerOptions.Web)!;

    public static Dictionary<string, string> In(CardLanguage language) =>
        Lines.ToDictionary(l => l.Key, l => language == CardLanguage.Hindi ? l.Hindi : l.English);
}

public static class ShagunBookBuilder
{
    public const int RowsPerPage = 18;

    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

    /// <summary>₹ with Indian grouping: ₹1,01,000. Paise are shown only when there are any.</summary>
    public static string Rupees(decimal amount)
    {
        var whole = decimal.Truncate(amount) == amount;
        return "₹" + amount.ToString(whole ? "#,##,##0" : "#,##,##0.00", India);
    }

    private sealed record Family(int No, List<BookSource> Gave)
    {
        public decimal Cash => Gave.Sum(s => s.Cash);
        public string Ref(int i) => Gave.Count == 1 ? $"{No}" : $"{No}.{i + 1}";
    }

    public static ShagunBookModel Build(string weddingName, IReadOnlyList<BookSource> sources,
        IReadOnlyList<BookCeremonySource> ceremonies, DateTime nowIndia, bool isSample = false,
        CardLanguage language = CardLanguage.English)
    {
        var hindi = language == CardLanguage.Hindi;
        var t = BookTexts.In(language);
        string Day(DateTime d) => $"{d.Day} {CardDates.Month(d, language)} {d.Year}";
        // People and places are printed as the owner wrote them; ordinary words are put into the book's language.
        string? Name(string? value, string? valueHi) => Clean(ShagunRules.NameIn(value, valueHi, hindi));
        string? Text(string? value, string? valueHi) => Clean(ShagunRules.WordsIn(value, valueHi, hindi));
        string Blessings(int n) => Plural.Count(n, t["blessingOne"], t["blessings"]);

        var families = sources.OrderBy(s => s.ReceivedOnUtc)
            .GroupBy(s => s.Family?.ToString() ?? s.Name.Trim().ToLowerInvariant())
            .Select((g, i) => new Family(i + 1, g.ToList())).ToList();
        var ordered = families.SelectMany(f => f.Gave.Select((s, i) => (Family: f, Source: s, Ref: f.Ref(i)))).ToList();
        var total = sources.Sum(s => s.Cash);

        string? By(BookSource s)
        {
            if (Name(s.Giver, s.GiverHi) is not { } giver) return null;
            var relation = s.GiverRelation is { } r and not MemberRelation.Other ? $" ({t[Key(r)]})" : "";
            return string.Format(CultureInfo.InvariantCulture, t["by"], giver + relation);
        }

        // A ceremony may carry a person's name ("Rahul's Sangeet"): convert it only when every word is known.
        string? CeremonyName(string? title, string? titleHi) => Clean(!hindi ? Name(title, titleHi)
            : TextTidy.LineOrNull(titleHi) ?? FunctionNames.Hindi(title, CardTexts.Default)
                ?? (Hinglish.AllKnown(TextTidy.Line(title)) ? Hinglish.ToHindi(TextTidy.Line(title)) : TextTidy.Line(title)));

        BookEntry Entry(BookSource s, int no, string reference, int rank = 0, decimal? cash = null)
        {
            var name = Name(s.Name, s.NameHi) ?? t["guest"];
            var amount = cash ?? s.Cash;
            return new BookEntry
            {
                No = no,
                Ref = reference,
                Name = name,
                By = By(s),
                Initials = Initials(name),
                Relation = Text(s.Relation, null),
                City = TextTidy.Place(Name(s.City, s.CityHi)),
                Mobile = Clean(s.Mobile),
                Ceremony = CeremonyName(s.Ceremony, s.CeremonyHi),
                Cash = amount,
                CashText = amount > 0 ? Rupees(amount) : "–",
                Gifts = Text(s.Gifts, s.GiftsHi),
                Notes = Text(s.Notes, s.NotesHi),
                DateText = ShortDay(s.ReceivedOnUtc.AddMinutes(330), language),
                Rank = rank,
            };
        }

        var entries = ordered.Select((o, i) => Entry(o.Source, i + 1, o.Ref)).ToList();

        // Rows, then pages: a family's heading never stands alone at the foot of a page.
        var pageRows = new List<List<(BookRow Row, BookEntry? Entry)>>();
        void Put(BookRow row, BookEntry? entry, int needs)
        {
            if (pageRows.Count == 0 || pageRows[^1].Count + needs > RowsPerPage) pageRows.Add([]);
            pageRows[^1].Add((row, entry));
        }
        var at = 0;
        foreach (var family in families)
        {
            var first = entries[at];
            var about = Join(first.Relation, first.City);
            var several = family.Gave.Count > 1;
            if (several)
                Put(new BookRow { No = $"{family.No}", IsFamily = true, Name = first.Name, Detail = about, FamilyTotalText = Rupees(family.Cash) }, null, 2);
            foreach (var source in family.Gave)
            {
                var e = entries[at++];
                var giver = Name(source.Giver, source.GiverHi);
                Put(new BookRow
                {
                    No = e.Ref,
                    IsChild = several,
                    Name = several ? giver ?? e.Name : e.Name,
                    Detail = !several ? Join(e.By, about) : giver == null ? t["mainGuest"] : t[Key(source.GiverRelation ?? MemberRelation.Other)],
                    Ceremony = e.Ceremony,
                    DateText = e.DateText,
                    Gifts = e.Gifts,
                    CashText = e.CashText,
                }, e, 1);
            }
        }

        var pages = new List<BookLedgerPage>();
        decimal running = 0;
        for (var p = 0; p < pageRows.Count; p++)
        {
            var before = running;
            var onPage = pageRows[p].Select(r => r.Entry).OfType<BookEntry>().ToList();
            var pageTotal = onPage.Sum(e => e.Cash);
            running += pageTotal;
            pages.Add(new BookLedgerPage
            {
                Page = p + 1,
                IsFirst = p == 0,
                IsLast = p == pageRows.Count - 1,
                Entries = onPage,
                Rows = pageRows[p].Select(r => r.Row).ToList(),
                PageTotalText = Rupees(pageTotal),
                BroughtForwardText = p == 0 ? string.Empty : Rupees(before),
                CarriedForwardText = Rupees(running),
            });
        }

        var top = families.Where(f => f.Cash > 0).OrderByDescending(f => f.Cash).ThenBy(f => f.No).Take(5)
            .Select((f, i) =>
            {
                var gifts = string.Join(", ", f.Gave.Select(s => Text(s.Gifts, s.GiftsHi)).OfType<string>());
                var one = f.Gave.Count == 1;
                return Entry(f.Gave[0] with
                {
                    Gifts = gifts, GiftsHi = gifts,
                    Giver = one ? f.Gave[0].Giver : null, GiverHi = one ? f.Gave[0].GiverHi : null,
                }, f.No, $"{f.No}", i + 1, f.Cash);
            }).ToList();

        var orderedCeremonies = ceremonies.OrderBy(c => c.Date).ToList();
        var bookCeremonies = orderedCeremonies
            .Select(c =>
            {
                var mine = sources.Where(s => string.Equals(s.Ceremony, c.Title, StringComparison.OrdinalIgnoreCase)).ToList();
                var cash = mine.Sum(s => s.Cash);
                return new BookCeremony
                {
                    Title = CeremonyName(c.Title, c.TitleHi) ?? string.Empty,
                    DateText = Day(c.Date),
                    // A venue is a proper name, often in English: only the owner's own Hindi is used.
                    Location = TextTidy.Place(Name(c.Location, c.LocationHi)),
                    Entries = mine.Count,
                    EntriesText = Blessings(mine.Count),
                    Cash = cash,
                    CashText = Rupees(cash),
                    Share = Share(cash, total),
                };
            })
            .Where(c => c.Entries > 0)
            .ToList();

        var relations = sources
            .GroupBy(s => Text(s.Relation, null) is { } r ? Title(r) : t["otherBlessings"])
            .Select(g => (Name: g.Key, Count: g.Count(), Cash: g.Sum(s => s.Cash)))
            .OrderByDescending(g => g.Cash).ThenByDescending(g => g.Count)
            .Take(8)
            .Select(g => new BookGroup { Name = g.Name, Entries = g.Count, CashText = Rupees(g.Cash), Share = Share(g.Cash, total) })
            .ToList();

        var gifts = entries.Count(e => e.Gifts != null);
        var withCash = families.Where(f => f.Cash > 0).ToList();
        var mainDay = orderedCeremonies.LastOrDefault();
        return new ShagunBookModel
        {
            Language = hindi ? "hi" : "en",
            T = t,
            Wedding = new BookWedding
            {
                Name = weddingName,
                DateText = mainDay == null ? string.Empty : Day(mainDay.Date),
                Year = (mainDay?.Date ?? nowIndia).Year.ToString(CultureInfo.InvariantCulture),
                CeremoniesText = string.Join(" · ", orderedCeremonies.Select(c => CeremonyName(c.Title, c.TitleHi))),
                PreparedOn = Day(nowIndia),
            },
            Totals = new BookTotals
            {
                Cash = total,
                CashText = Rupees(total),
                CashWords = RupeesInWords(total, language),
                Entries = entries.Count,
                Families = families.Count,
                Gifts = gifts,
                EntriesLabel = Plural.Word(entries.Count, t["blessingOne"], t["blessings"]),
                FamiliesLabel = Plural.Word(families.Count, t["familyOne"], t["families"]),
                GiftsLabel = Plural.Word(gifts, t["giftOne"], t["gifts"]),
                EntriesText = Blessings(entries.Count),
                FamiliesText = Plural.Count(families.Count, t["familyOne"], t["families"]),
                GiftsText = Plural.Count(gifts, t["giftOne"], t["gifts"]),
                Pages = pages.Count,
                AverageText = Rupees(withCash.Count == 0 ? 0 : Math.Round(total / withCash.Count, 0)),
                HighestText = Rupees(withCash.Count == 0 ? 0 : withCash.Max(f => f.Cash)),
            },
            Ceremonies = bookCeremonies,
            Entries = entries,
            LedgerPages = pages,
            GiftEntries = entries.Where(e => e.Gifts != null).ToList(),
            Top = top,
            Relations = relations,
            IsSample = isSample,
        };
    }

    private static string ShortDay(DateTime day, CardLanguage language) => $"{day.Day} {CardDates.MonthShort(day, language)} {day.Year}";

    private static string Key(MemberRelation relation) => relation.ToString().ToLowerInvariant();

    private static string? Join(params string?[] parts) => Clean(string.Join(" · ", parts.Where(p => p != null)));

    private static int Share(decimal part, decimal total) =>
        total <= 0 ? 0 : (int)Math.Round(part * 100 / total, MidpointRounding.AwayFromZero);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        var first = char.ToUpperInvariant(parts[0][0]);
        return parts.Length == 1 ? first.ToString() : $"{first}{char.ToUpperInvariant(parts[^1][0])}";
    }

    private static string Title(string text)
    {
        var t = text.Trim();
        return t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t[1..];
    }

    // ───────────── Amount in words, Indian system (lakh, crore) ─────────────

    private static readonly string[] Ones =
    [
        "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve",
        "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen",
    ];

    private static readonly string[] Tens =
        ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];

    /// <summary>"One Lakh Eleven Thousand One Hundred Rupees Only", as written on a cheque.</summary>
    public static string RupeesInWords(decimal amount, CardLanguage language = CardLanguage.English)
    {
        if (language == CardLanguage.Hindi) return RupeesInHindi(Math.Abs(amount));
        var rupees = (long)decimal.Truncate(Math.Abs(amount));
        var paise = (int)Math.Round((Math.Abs(amount) - rupees) * 100);
        var words = rupees == 0 ? "Zero" : Words(rupees);
        var text = $"{words} Rupee{(rupees == 1 ? "" : "s")}";
        if (paise > 0) text += $" and {Words(paise)} Paise";
        return text + " Only";
    }

    private static string Words(long n)
    {
        var parts = new List<string>();
        void Add(long value, string unit)
        {
            if (value > 0) parts.Add(Below100((int)value) + (unit.Length > 0 ? " " + unit : ""));
        }

        var crore = n / 10_000_000;
        n %= 10_000_000;
        if (crore > 0) parts.Add((crore >= 100 ? Words(crore) : Below100((int)crore)) + " Crore");
        Add(n / 100_000, "Lakh");
        n %= 100_000;
        Add(n / 1_000, "Thousand");
        n %= 1_000;
        Add(n / 100, "Hundred");
        n %= 100;
        if (n > 0) parts.Add(Below100((int)n));
        return string.Join(" ", parts);
    }

    private static string Below100(int n) =>
        n < 20 ? Ones[n] : Tens[n / 10] + (n % 10 > 0 ? "-" + Ones[n % 10] : "");

    private static readonly string[] HindiNumbers = (
        "शून्य एक दो तीन चार पाँच छह सात आठ नौ दस ग्यारह बारह तेरह चौदह पंद्रह सोलह सत्रह अठारह उन्नीस " +
        "बीस इक्कीस बाईस तेईस चौबीस पच्चीस छब्बीस सत्ताईस अट्ठाईस उनतीस तीस इकतीस बत्तीस तैंतीस चौंतीस पैंतीस छत्तीस सैंतीस अड़तीस उनतालीस " +
        "चालीस इकतालीस बयालीस तैंतालीस चवालीस पैंतालीस छियालीस सैंतालीस अड़तालीस उनचास पचास इक्यावन बावन तिरपन चौवन पचपन छप्पन सत्तावन अट्ठावन उनसठ " +
        "साठ इकसठ बासठ तिरसठ चौंसठ पैंसठ छियासठ सड़सठ अड़सठ उनहत्तर सत्तर इकहत्तर बहत्तर तिहत्तर चौहत्तर पचहत्तर छिहत्तर सतहत्तर अठहत्तर उन्यासी " +
        "अस्सी इक्यासी बयासी तिरासी चौरासी पचासी छियासी सत्तासी अट्ठासी नवासी नब्बे इक्यानवे बानवे तिरानवे चौरानवे पंचानवे छियानवे सत्तानवे अट्ठानवे निन्यानवे").Split(' ');

    /// <summary>"एक लाख ग्यारह हज़ार एक सौ रुपये मात्र".</summary>
    private static string RupeesInHindi(decimal amount)
    {
        var rupees = (long)decimal.Truncate(amount);
        var paise = (int)Math.Round((amount - rupees) * 100);
        return $"{HindiWords(rupees)} {(rupees == 1 ? "रुपया" : "रुपये")}{(paise > 0 ? $" और {HindiNumbers[paise]} पैसे" : "")} मात्र";
    }

    private static string HindiWords(long n)
    {
        if (n < 100) return HindiNumbers[n];
        foreach (var (size, unit) in new[] { (10_000_000L, "करोड़"), (100_000L, "लाख"), (1_000L, "हज़ार"), (100L, "सौ") })
            if (n >= size) return $"{HindiWords(n / size)} {unit}{(n % size > 0 ? " " + HindiWords(n % size) : "")}";
        return HindiNumbers[0];
    }

    // ───────────── Preview data ─────────────

    /// <summary>A believable book for design previews: 28 blessings of 26 families over four ceremonies.</summary>
    public static ShagunBookModel Sample(string? weddingName = null, CardLanguage language = CardLanguage.English)
    {
        var start = DateTime.UtcNow.Date.AddDays(-20);
        BookCeremonySource[] ceremonies =
        [
            new("Haldi", start, "Shubh Vatika, Jaipur", null, "शुभ वाटिका, जयपुर"),
            new("Mehndi & Sangeet", start.AddDays(1), "Shubh Vatika, Jaipur", null, "शुभ वाटिका, जयपुर"),
            new("Shubh Vivah", start.AddDays(2), "The Leela Palace, Jaipur", null, "द लीला पैलेस, जयपुर"),
            new("Reception", start.AddDays(3), "Rambagh Palace, Jaipur", null, "रामबाग पैलेस, जयपुर"),
        ];
        (string name, string relation, string city, decimal cash, string? gifts, int day)[] rows =
        [
            ("Rajesh & Sunita Verma", "Mama ji", "Jaipur", 51000, "Gold kangan pair", 2),
            ("Sharma Parivar", "Family friends", "Delhi", 11000, null, 2),
            ("Dr. Anil Kapoor", "Phupha ji", "Lucknow", 21000, "Silver dinner set", 2),
            ("Meena Agarwal", "Mausi", "Kota", 5100, "Banarasi saree", 0),
            ("Vikram Singh Rathore", "Chacha ji", "Udaipur", 31000, null, 2),
            ("Pooja & Rohit Jain", "Friends", "Mumbai", 5100, null, 1),
            ("Gupta Parivar", "Neighbours", "Jaipur", 2100, "Dinner set", 0),
            ("Kavita Mehra", "Bua ji", "Chandigarh", 11000, "Gold earrings", 2),
            ("Suresh Khandelwal", "Business partner", "Ahmedabad", 21000, null, 3),
            ("Nair Family", "Friends", "Kochi", 5100, null, 3),
            ("Harish Malhotra", "Office colleagues", "Gurugram", 3100, null, 3),
            ("Asha Devi", "Nani ji", "Bikaner", 101000, "Heirloom gold necklace", 2),
            ("Ramesh Choudhary", "Tau ji", "Jodhpur", 51000, null, 2),
            ("Anjali & Karan Bhatia", "Cousins", "Pune", 11000, "Silver idols", 1),
            ("Prakash Joshi", "Neighbours", "Jaipur", 1100, null, 0),
            ("The Saxena Family", "Family friends", "Bhopal", 5100, null, 2),
            ("Deepak Yadav", "Chacha ji", "Lucknow", 21000, null, 2),
            ("Ritu Arora", "College friends", "Delhi", 2100, "Crystal vase", 3),
            ("Manoj Tiwari", "Office colleagues", "Noida", 2100, null, 3),
            ("Sunil & Neeta Bansal", "Mama ji", "Agra", 31000, "Silver thali set", 2),
            ("Iqbal Qureshi", "Family friends", "Jaipur", 5100, null, 3),
            ("Gurpreet Kaur", "Friends", "Amritsar", 3100, "Phulkari dupatta", 1),
            ("Mahesh Purohit", "Pandit ji", "Jaipur", 1100, null, 2),
            ("Lata Singhania", "Mausi", "Kolkata", 21000, "Diamond pendant", 2),
            ("Arjun Reddy", "College friends", "Hyderabad", 5100, null, 3),
            ("Kishore Lal Sethi", "Tau ji", "Jaipur", 11000, null, 2),
        ];
        var sources = rows.Select((r, i) => new BookSource(r.name, r.relation, r.city, null,
            ceremonies[r.day].Title, r.cash, r.gifts, null, ceremonies[r.day].Date.AddHours(6 + i % 9).AddMinutes(i * 7)))
            .ToList();
        // One family that gave three times: the main guest, his son and his daughter.
        var family = sources[0];
        sources.Add(family with { Cash = 2100, Gifts = null, Giver = "Rohan", GiverRelation = MemberRelation.Son });
        sources.Add(family with
        {
            Cash = 1100, Gifts = "Silver glass", Giver = "Neha", GiverRelation = MemberRelation.Daughter,
            Ceremony = "Reception", ReceivedOnUtc = start.AddDays(3).AddHours(14),
        });
        var hindi = language == CardLanguage.Hindi;
        var name = !string.IsNullOrWhiteSpace(weddingName) ? weddingName : hindi ? "आरव संग अनन्या" : "Aarav & Ananya";
        // The sample family has already checked its Hindi names.
        if (hindi) sources = sources.Select(s => s with { NameHi = Hinglish.ToHindi(s.Name), CityHi = Hinglish.ToHindi(s.City), GiverHi = s.Giver == null ? null : Hinglish.ToHindi(s.Giver) }).ToList();
        return Build(name, sources, ceremonies,
            DateTime.UtcNow.AddMinutes(330), isSample: true, language);
    }
}
