using System.Globalization;
using System.Text.Json;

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

    /// <summary>Every blessing, oldest first, numbered from 1.</summary>
    public List<BookEntry> Entries { get; init; } = new();

    /// <summary>
    /// The same entries cut into ledger pages of <see cref="ShagunBookBuilder.RowsPerPage"/>, each with the total
    /// brought forward from earlier pages and carried to the next, as in a bahi-khata.
    /// </summary>
    public List<BookLedgerPage> LedgerPages { get; init; } = new();

    /// <summary>Entries with a gift, for the gift register.</summary>
    public List<BookEntry> GiftEntries { get; init; } = new();

    /// <summary>The five largest cash blessings.</summary>
    public List<BookEntry> Top { get; init; } = new();

    /// <summary>Blessings grouped by relation ("Mama ji", "Friends"…), largest first.</summary>
    public List<BookGroup> Relations { get; init; } = new();

    public bool HasGifts => GiftEntries.Count > 0;
    public bool HasTop => Top.Count > 0;
    public bool HasCeremonies => Ceremonies.Count > 0;
    public bool HasRelations => Relations.Count > 0;
    public bool HasEntries => Entries.Count > 0;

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
    public decimal Cash { get; init; }
    public string CashText { get; init; } = "₹0";

    /// <summary>Share of all cash, 0–100 (for bars).</summary>
    public int Share { get; init; }
}

public sealed class BookEntry
{
    /// <summary>1, 2, 3… in the order received.</summary>
    public int No { get; init; }

    public string Name { get; init; } = string.Empty;
    public string Initials { get; init; } = string.Empty;
    public string? Relation { get; init; }
    public string? City { get; init; }
    public string? Mobile { get; init; }
    public string? Ceremony { get; init; }
    public decimal Cash { get; init; }
    public bool HasCash => Cash > 0;

    /// <summary>"₹11,000", or "—" when only a gift was given.</summary>
    public string CashText { get; init; } = "—";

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

    /// <summary>Cash on this page.</summary>
    public string PageTotalText { get; init; } = "₹0";

    /// <summary>Total of all earlier pages (empty on the first page).</summary>
    public string BroughtForwardText { get; init; } = string.Empty;

    /// <summary>Running total at the end of this page.</summary>
    public string CarriedForwardText { get; init; } = "₹0";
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
    decimal Cash, string? Gifts, string? Notes, DateTime ReceivedOnUtc);

/// <summary>A ceremony as stored.</summary>
public sealed record BookCeremonySource(string Title, DateTime Date, string? Location);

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

    public static ShagunBookModel Build(string weddingName, IReadOnlyList<BookSource> sources,
        IReadOnlyList<BookCeremonySource> ceremonies, DateTime nowIndia, bool isSample = false)
    {
        var ordered = sources.OrderBy(s => s.ReceivedOnUtc).ToList();
        var entries = ordered.Select((s, i) => Entry(s, i + 1, 0)).ToList();
        var total = ordered.Sum(s => s.Cash);

        var top = entries.Where(e => e.HasCash).OrderByDescending(e => e.Cash).ThenBy(e => e.No).Take(5)
            .Select((e, i) => Entry(ordered[e.No - 1], e.No, i + 1)).ToList();

        var pages = new List<BookLedgerPage>();
        decimal running = 0;
        var chunks = entries.Chunk(RowsPerPage).ToList();
        for (var p = 0; p < chunks.Count; p++)
        {
            var before = running;
            var pageTotal = chunks[p].Sum(e => e.Cash);
            running += pageTotal;
            pages.Add(new BookLedgerPage
            {
                Page = p + 1,
                IsFirst = p == 0,
                IsLast = p == chunks.Count - 1,
                Entries = chunks[p].ToList(),
                PageTotalText = Rupees(pageTotal),
                BroughtForwardText = p == 0 ? string.Empty : Rupees(before),
                CarriedForwardText = Rupees(running),
            });
        }

        var orderedCeremonies = ceremonies.OrderBy(c => c.Date).ToList();
        var bookCeremonies = orderedCeremonies
            .Select(c =>
            {
                var mine = ordered.Where(s => string.Equals(s.Ceremony, c.Title, StringComparison.OrdinalIgnoreCase)).ToList();
                var cash = mine.Sum(s => s.Cash);
                return new BookCeremony
                {
                    Title = c.Title,
                    DateText = c.Date.ToString("d MMMM yyyy", India),
                    Location = string.IsNullOrWhiteSpace(c.Location) ? null : c.Location.Trim(),
                    Entries = mine.Count,
                    Cash = cash,
                    CashText = Rupees(cash),
                    Share = Share(cash, total),
                };
            })
            .Where(c => c.Entries > 0)
            .ToList();

        var relations = ordered
            .GroupBy(s => string.IsNullOrWhiteSpace(s.Relation) ? "Other blessings" : Title(s.Relation!))
            .Select(g => (Name: g.Key, Count: g.Count(), Cash: g.Sum(s => s.Cash)))
            .OrderByDescending(g => g.Cash).ThenByDescending(g => g.Count)
            .Take(8)
            .Select(g => new BookGroup { Name = g.Name, Entries = g.Count, CashText = Rupees(g.Cash), Share = Share(g.Cash, total) })
            .ToList();

        var withCash = entries.Where(e => e.HasCash).ToList();
        var mainDay = orderedCeremonies.LastOrDefault();
        return new ShagunBookModel
        {
            Wedding = new BookWedding
            {
                Name = weddingName,
                DateText = mainDay == null ? string.Empty : mainDay.Date.ToString("d MMMM yyyy", India),
                Year = (mainDay?.Date ?? nowIndia).Year.ToString(CultureInfo.InvariantCulture),
                CeremoniesText = string.Join(" · ", orderedCeremonies.Select(c => c.Title)),
                PreparedOn = nowIndia.ToString("d MMMM yyyy", India),
            },
            Totals = new BookTotals
            {
                Cash = total,
                CashText = Rupees(total),
                CashWords = RupeesInWords(total),
                Entries = entries.Count,
                Families = ordered.Select(s => s.Name.Trim().ToLowerInvariant()).Distinct().Count(),
                Gifts = entries.Count(e => e.Gifts != null),
                Pages = pages.Count,
                AverageText = Rupees(withCash.Count == 0 ? 0 : Math.Round(total / withCash.Count, 0)),
                HighestText = Rupees(withCash.Count == 0 ? 0 : withCash.Max(e => e.Cash)),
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

    private static BookEntry Entry(BookSource s, int no, int rank)
    {
        var name = s.Name.Trim();
        return new BookEntry
        {
            No = no,
            Name = name,
            Initials = Initials(name),
            Relation = Clean(s.Relation),
            City = Clean(s.City),
            Mobile = Clean(s.Mobile),
            Ceremony = Clean(s.Ceremony),
            Cash = s.Cash,
            CashText = s.Cash > 0 ? Rupees(s.Cash) : "—",
            Gifts = Clean(s.Gifts),
            Notes = Clean(s.Notes),
            DateText = s.ReceivedOnUtc.AddMinutes(330).ToString("d MMM yyyy", India),
            Rank = rank,
        };
    }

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
    public static string RupeesInWords(decimal amount)
    {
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

    // ───────────── Preview data ─────────────

    /// <summary>A believable book for design previews: 26 blessings over four ceremonies.</summary>
    public static ShagunBookModel Sample(string? weddingName = null)
    {
        var start = DateTime.UtcNow.Date.AddDays(-20);
        BookCeremonySource[] ceremonies =
        [
            new("Haldi", start, "Shubh Vatika, Jaipur"),
            new("Mehndi & Sangeet", start.AddDays(1), "Shubh Vatika, Jaipur"),
            new("Shubh Vivah", start.AddDays(2), "The Leela Palace, Jaipur"),
            new("Reception", start.AddDays(3), "Rambagh Palace, Jaipur"),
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
            ("Kishore Lal Sethi", "Dada ji's friend", "Jaipur", 11000, null, 2),
        ];
        var sources = rows.Select((r, i) => new BookSource(r.name, r.relation, r.city, null,
            ceremonies[r.day].Title, r.cash, r.gifts, null, ceremonies[r.day].Date.AddHours(6 + i % 9).AddMinutes(i * 7)))
            .ToList();
        return Build(string.IsNullOrWhiteSpace(weddingName) ? "Aarav & Ananya" : weddingName, sources, ceremonies,
            DateTime.UtcNow.AddMinutes(330), isSample: true);
    }
}
