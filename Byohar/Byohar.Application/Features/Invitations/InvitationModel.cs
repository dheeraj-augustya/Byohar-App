using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Extensions;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Invitations;

namespace Byohar.Application.Features.Invitations;

/// <summary>
/// Everything a design can show. Placeholders read it as <c>{{guest.name}}</c>,
/// <c>{{ceremony.dateText}}</c>, <c>{{#events}}…{{/events}}</c>; scripts read the
/// fields they name from <c>window.INVITATION</c> (see <see cref="ScriptData"/>). Changing a name here changes it for every design, so add, don't rename.
/// </summary>
public sealed class InvitationModel
{
    public InvitationGuest Guest { get; init; } = new();
    public InvitationWedding Wedding { get; init; } = new();

    /// <summary>The ceremony this guest is invited to.</summary>
    public InvitationCeremony Ceremony { get; init; } = new();

    /// <summary>Every active ceremony of the wedding, in date order.</summary>
    public List<InvitationCeremony> Events { get; init; } = new();

    /// <summary>False when there's nothing to list beyond the guest's own ceremony.</summary>
    public bool HasManyEvents => Events.Count > 1;

    public InvitationLinks Links { get; init; } = new();

    /// <summary>The card's fixed lines in its language, by key: <c>{{t.celebrations}}</c>.</summary>
    public Dictionary<string, string> T { get; init; } = CardTexts.Default.In(CardLanguage.English, new Dictionary<string, string?>());

    /// <summary>The symbol and line at the top of the card. Null = only the "blessing" card text, as before symbols existed.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public CardHead? Head { get; init; }

    /// <summary>The line at the top of the card; empty when it has none.</summary>
    public string? Blessing => Head == null ? T.GetValueOrDefault("blessing") : Head.Line;

    /// <summary>
    /// The same line for a design that had none before symbols existed; empty for weddings that haven't
    /// chosen a top, so their cards don't change.
    /// </summary>
    public string? NewBlessing => Head?.Line;

    /// <summary>The family's own words on the round seal; empty = the usual ones. Only for the wedding, on a card without symbol and line.</summary>
    public string? SealText { get; init; }

    /// <summary>"en" or "hi", for the page's lang attribute.</summary>
    public string Language { get; init; } = "en";

    /// <summary>True on design previews (sample guest, not a real invitation).</summary>
    public bool IsSample { get; init; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, Json);
}

public sealed class InvitationGuest
{
    public string Name { get; init; } = string.Empty;
    public string FirstName { get; init; } = string.Empty;
    public int Members { get; init; } = 1;

    /// <summary>"you" for one person, "you and your family" for more ("आप", "आप सपरिवार").</summary>
    public string YouText { get; init; } = "you";

    public string? Relation { get; init; }
    public string? InvitedBy { get; init; }
}

public sealed class InvitationWedding
{
    public string Name { get; init; } = string.Empty;

    /// <summary>The inviting family; empty when the owner hasn't set it, and cards show "The Family".</summary>
    public string? HostFamily { get; init; }

    /// <summary>Who guests can call for help; empty when the owner hasn't set it.</summary>
    public string? Contact { get; init; }
}

public sealed class InvitationCeremony
{
    public string Title { get; init; } = string.Empty;

    /// <summary>yyyy-MM-dd, for scripts (countdowns).</summary>
    public string Date { get; init; } = string.Empty;

    /// <summary>"Wednesday, 10 February 2027".</summary>
    public string DateText { get; init; } = string.Empty;

    public string Weekday { get; init; } = string.Empty;
    public string Day { get; init; } = string.Empty;
    public string Month { get; init; } = string.Empty;
    public string MonthShort { get; init; } = string.Empty;
    public string Year { get; init; } = string.Empty;

    /// <summary>"7:00 PM" or "शाम 7:00 बजे" (India time); empty when the owner hasn't set a time.</summary>
    public string? Time { get; init; }

    /// <summary>The time on a line of its own, worded by the "startsAt" card text ("समय: शाम 7:00 बजे").</summary>
    public string? TimeText { get; init; }

    /// <summary>"19:00" (India time), for scripts (Add to calendar).</summary>
    public string? StartTime { get; init; }

    /// <summary>The wedding itself, not Haldi, Sangeet, a reception… (decided from its name).</summary>
    public bool IsWedding { get; init; } = true;

    public string? Location { get; init; }

    /// <summary>The owner's Google Maps link, else a map search for the location; empty when there's neither.</summary>
    public string? MapUrl { get; init; }

    public string? Description { get; init; }
}

public sealed class InvitationLinks
{
    /// <summary>This invitation card page.</summary>
    public string Invitation { get; init; } = string.Empty;

    /// <summary>The guest's digital card (check-in, schedule, gallery).</summary>
    public string Card { get; init; } = string.Empty;
}

public static partial class InvitationModels
{
    /// <summary>Ceremony dates are stored as UTC midnight of the calendar day.</summary>
    public static InvitationCeremony Ceremony(string title, DateTime date, string? location, string? description,
        TimeOnly? startTime = null, string? mapUrl = null, CardLanguage language = CardLanguage.English, CardTexts? texts = null,
        bool? isWedding = null)
    {
        var time = startTime is { } start ? CardDates.Time(start, language) : null;
        var day = date.Date;
        var place = TextTidy.Place(location);
        var line = (texts ?? CardTexts.Default).TimeLine(language, time);
        var about = ClockTimes.Tidy(description, language, texts ?? CardTexts.Default);
        return new InvitationCeremony
        {
            Title = TextTidy.Line(title),
            Date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateText = CardDates.Full(day, language),
            Weekday = CardDates.Weekday(day, language),
            Day = day.Day.ToString(CultureInfo.InvariantCulture),
            Month = CardDates.Month(day, language),
            MonthShort = CardDates.MonthShort(day, language),
            Year = day.Year.ToString(CultureInfo.InvariantCulture),
            Time = time,
            TimeText = line,
            StartTime = startTime?.ToString("HH:mm", CultureInfo.InvariantCulture),
            IsWedding = isWedding ?? IsWedding(title),
            Location = place,
            MapUrl = mapUrl ?? MapSearch(place),
            Description = about == line ? null : about,
        };
    }

    /// <summary>
    /// The owner's ceremony. The map search and "is this the wedding?" always go by what the owner
    /// typed first, so they are the same in both languages.
    /// </summary>
    public static InvitationCeremony Ceremony(Event e, CardLanguage language = CardLanguage.English, CardTexts? texts = null)
    {
        var known = language == CardLanguage.Hindi ? FunctionNames.Hindi(e.Title, texts ?? CardTexts.Default) : null;
        return Ceremony(Pick(language, e.TitleHi, known ?? e.Title)!, e.Date, Pick(language, e.LocationHi, e.Location),
            Pick(language, e.DescriptionHi, e.Description), e.StartTime, e.MapUrl ?? MapSearch(TextTidy.LineOrNull(e.Location)),
            language, texts, IsWedding(e.Title));
    }

    /// <summary>The owner's Hindi value on a Hindi card, when there is one; otherwise what they typed.</summary>
    public static string? Pick(CardLanguage language, string? hindi, string? typed) =>
        language == CardLanguage.Hindi && !string.IsNullOrWhiteSpace(hindi) ? hindi : typed;

    private static string? MapSearch(string? place) =>
        place == null ? null : "https://www.google.com/maps/search/?api=1&query=" + Uri.EscapeDataString(place);

    [GeneratedRegex(@"wedding|marriage|viv+a+h|vibah|sha+di|nika+h|phera|anand karaj|kalyanam|विवाह|शादी|निकाह|फेरे", RegexOptions.IgnoreCase)]
    private static partial Regex WeddingWord();

    [GeneratedRegex(@"pre[\s-]?wedding|post[\s-]?wedding|reception|anniversary|haldi|me?h[ea]?ndi|sangeet|engagement|sagai|roka|tilak|\bring\b|cocktail|party|birthday|puja|pooja|रिसेप्शन|वर्षगांठ|हल्दी|मेहंदी|मेंहदी|संगीत|सगाई|रोका|तिलक|पूजा", RegexOptions.IgnoreCase)]
    private static partial Regex OtherFunctionWord();

    [GeneratedRegex(@"[&+,/]|\band\b|\baur\b|और", RegexOptions.IgnoreCase)]
    private static partial Regex Joiner();

    /// <summary>"Shubh Vivah" and "Wedding & Reception" are the wedding; "Wedding Reception" and "Haldi" aren't.</summary>
    internal static bool IsWedding(string title) =>
        Joiner().Split(title).Any(part => WeddingWord().IsMatch(part) && !OtherFunctionWord().IsMatch(part));

    /// <summary>By day, then start time; ceremonies without a time come last that day.</summary>
    private static List<Event> InOrder(IEnumerable<Event> events) =>
        events.OrderBy(e => e.Date).ThenBy(e => e.StartTime ?? TimeOnly.MaxValue).ToList();

    private static InvitationWedding Wedding(string name, string? hostFamily, string? contact) => new()
    {
        Name = TextTidy.Line(name),
        HostFamily = TextTidy.LineOrNull(hostFamily),
        Contact = TextTidy.LineOrNull(contact),
    };

    private static string You(int members, CardLanguage language) => language == CardLanguage.Hindi
        ? (members > 1 ? "आप सपरिवार" : "आप")
        : (members > 1 ? "you and your family" : "you");

    private static string? Seal(CardHead? head, InvitationCeremony ceremony, string? text) =>
        head == CardHead.Nothing && ceremony.IsWedding ? TextTidy.LineOrNull(text) : null;

    private static string Code(CardLanguage language) => language == CardLanguage.Hindi ? "hi" : "en";

    /// <summary>The fixed lines, with what they say about this guest and ceremony filled in.</summary>
    private static Dictionary<string, string> Texts(CardTexts? texts, CardLanguage language, InvitationGuest guest,
        InvitationCeremony ceremony) => (texts ?? CardTexts.Default).In(language, new Dictionary<string, string?>
        {
            ["name"] = guest.Name,
            ["you"] = guest.YouText,
            ["date"] = ceremony.DateText,
            ["time"] = ceremony.Time,
        });

    /// <summary>A real guest's invitation. <paramref name="events"/> are the wedding's active ceremonies.</summary>
    public static InvitationModel ForGuest(Guest guest, string weddingName, IReadOnlyList<Event> events,
        InvitationLinks links, string? hostFamily = null, string? contact = null,
        CardLanguage language = CardLanguage.English, CardTexts? texts = null, CardHead? head = null, string? sealText = null)
    {
        var ordered = InOrder(events);
        var own = ordered.FirstOrDefault(e => e.Id == guest.EventId) ?? guest.Event ?? ordered.FirstOrDefault();
        var hindiName = Pick(language, TextTidy.LineOrNull(guest.NameHi), null);
        var invited = new InvitationGuest
        {
            Name = hindiName ?? TextTidy.Line($"{guest.FirstName} {guest.LastName}"),
            // One field in Hindi ("श्री राजेश वर्मा"): its first word may only be a title, so the whole name is used.
            FirstName = hindiName ?? guest.FirstName.Trim(),
            Members = guest.TotalMembers,
            YouText = You(guest.TotalMembers, language),
            Relation = guest.Relation,
            InvitedBy = guest.InvitedBy == null ? null
                : Pick(language, guest.InvitedBy.NameHi, $"{guest.InvitedBy.FirstName} {guest.InvitedBy.LastName}".Trim()),
        };
        var ceremony = own == null ? new InvitationCeremony() : Ceremony(own, language, texts);
        return new InvitationModel
        {
            Guest = invited,
            Wedding = Wedding(weddingName, hostFamily, contact),
            Ceremony = ceremony,
            Events = ordered.Select(e => Ceremony(e, language, texts)).ToList(),
            Links = links,
            T = Texts(texts, language, invited, ceremony),
            Language = Code(language),
            Head = head,
            SealText = Seal(head, ceremony, sealText),
        };
    }

    /// <summary>
    /// Preview data: a sample family, and the given wedding's name and ceremonies when known
    /// (an owner previewing designs), otherwise a sample wedding.
    /// </summary>
    public static InvitationModel Sample(string? weddingName = null, IReadOnlyList<Event>? events = null,
        InvitationLinks? links = null, string? hostFamily = null, string? contact = null,
        CardLanguage language = CardLanguage.English, CardTexts? texts = null, CardHead? head = null,
        string? sealText = null)
    {
        var hindi = language == CardLanguage.Hindi;
        var ceremonies = events is { Count: > 0 }
            ? InOrder(events).Select(e => Ceremony(e, language, texts)).ToList()
            : SampleCeremonies(language, texts);
        // The wedding itself shows everything a design has, the round seal's own words included.
        var ceremony = ceremonies.Find(c => c.IsWedding) ?? (ceremonies.Count > 2 ? ceremonies[2] : ceremonies[^1]);
        var guest = new InvitationGuest
        {
            Name = hindi ? "शर्मा परिवार" : "Sharma Parivar",
            FirstName = hindi ? "शर्मा" : "Sharma",
            Members = 4,
            YouText = You(4, language),
            Relation = hindi ? "पारिवारिक मित्र" : "Family friends",
            InvitedBy = hindi ? "राजेश वर्मा" : "Rajesh Verma",
        };
        return new InvitationModel
        {
            Guest = guest,
            Wedding = !string.IsNullOrWhiteSpace(weddingName) ? Wedding(weddingName, hostFamily, contact)
                : hindi ? Wedding("आरव संग अनन्या", "वर्मा परिवार", "राजेश वर्मा, 98765 43210")
                : Wedding("Aarav & Ananya", "Verma Parivar", "Rajesh Verma, 98765 43210"),
            Ceremony = ceremony,
            Events = ceremonies,
            Links = links ?? new InvitationLinks { Invitation = "#", Card = "#" },
            T = Texts(texts, language, guest, ceremony),
            Language = Code(language),
            IsSample = true,
            Head = head,
            SealText = Seal(head, ceremony, sealText),
        };
    }

    private static List<InvitationCeremony> SampleCeremonies(CardLanguage language, CardTexts? texts)
    {
        var start = DateTime.UtcNow.Date.AddDays(45);
        InvitationCeremony Hindi(string title, int day, string place, string? about, int hour, int minute = 0) =>
            Ceremony(title, start.AddDays(day), place, about, new TimeOnly(hour, minute), null, language, texts);
        if (language == CardLanguage.Hindi)
            return
            [
                Hindi("हल्दी", 0, "शुभ वाटिका, जयपुर", "हल्दी, फूल और हँसी-खुशी भरी सुबह।", 10),
                Hindi("मेहंदी और संगीत", 0, "शुभ वाटिका, जयपुर", "मेहंदी, गीत और नृत्य की शाम।", 18, 30),
                Hindi("शुभ विवाह", 1, "द लीला पैलेस, जयपुर", "शुभ मुहूर्त में फेरे, उसके बाद प्रीतिभोज।", 19),
                Hindi("आशीर्वाद समारोह", 2, "रामबाग पैलेस, जयपुर", null, 20),
            ];
        return
        [
            Ceremony("Haldi", start, "Shubh Vatika, Jaipur", "A morning of turmeric, flowers and laughter.", new TimeOnly(10, 0)),
            Ceremony("Mehndi & Sangeet", start, "Shubh Vatika, Jaipur", "Henna, music and dance under the stars.", new TimeOnly(18, 30)),
            Ceremony("Shubh Vivah", start.AddDays(1), "The Leela Palace, Jaipur", "Pheras at the auspicious muhurat, followed by dinner.", new TimeOnly(19, 0)),
            Ceremony("Reception", start.AddDays(2), "Rambagh Palace, Jaipur", null, new TimeOnly(20, 0)),
        ];
    }
}
