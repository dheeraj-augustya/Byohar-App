using System.Text.RegularExpressions;
using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Application.Features.PrintOrders;

/// <summary>What one printed card says, in one language. Filled from the wedding, then changed by the customer.</summary>
public sealed partial class PrintCardDetails
{
    public const int MaxFunctions = 4;
    private const int MaxName = 80, MaxLine = 80, MaxTitle = 120, MaxPlace = 200, MaxMessage = 500;

    public string? NameOne { get; set; }
    public string? NameTwo { get; set; }
    public string? HostFamily { get; set; }
    public string? Contact { get; set; }
    public DateOnly? MainDate { get; set; }
    public string? Message { get; set; }

    /// <summary>The "Specially for" line, where the guest's name is written by hand.</summary>
    public bool GuestLine { get; set; } = true;

    /// <summary>What stands at the top, for these cards only. Null (an older app) = as on the wedding's own card.</summary>
    public CardTop? Top { get; set; }
    public Guid? SymbolId { get; set; }

    /// <summary>The blessing line; empty = none.</summary>
    public string? Line { get; set; }

    /// <summary>The symbol's name in the card's language when it was ordered. Set by the server.</summary>
    public string? SymbolName { get; set; }

    public List<PrintFunction> Functions { get; set; } = new();

    [GeneratedRegex(@"\s+(?:&|and|weds|और|एवं|संग)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex NameJoiner();

    /// <summary>The wedding's own details, so the customer isn't asked again. Lists every function; they choose which to print.</summary>
    public static PrintCardDetails From(TenantEntity wedding, IEnumerable<Event> events, CardLanguage language, CardTexts texts,
        DateOnly today = default, CardHead? head = null)
    {
        var ordered = events.OrderBy(e => e.Date).ThenBy(e => e.StartTime ?? TimeOnly.MaxValue).ToList();
        var names = NameJoiner().Split(TextTidy.Line(InvitationModels.Pick(language, wedding.NameHi, wedding.Name)));
        var main = ordered.FirstOrDefault(e => InvitationModels.IsWedding(e.Title)) 
            ?? ordered.FirstOrDefault(e => DateOnly.FromDateTime(e.Date) >= today) ?? ordered.FirstOrDefault();
        return new PrintCardDetails
        {
            NameOne = names.Length == 2 ? names[0] : string.Join(" & ", names),
            NameTwo = names.Length == 2 ? names[1] : null,
            HostFamily = TextTidy.LineOrNull(InvitationModels.Pick(language, wedding.HostFamilyHi, wedding.HostFamily)),
            Contact = TextTidy.LineOrNull(wedding.Contact),
            MainDate = main == null ? null : DateOnly.FromDateTime(main.Date),
            Message = texts.In(language, new Dictionary<string, string?>())["message"],
            Top = wedding.CardTop ?? CardTop.Line,
            SymbolId = wedding.CardTop == CardTop.Symbol ? wedding.CardSymbolId : null,
            Line = wedding.CardTop == null ? CardHead.PlainLine(texts, language) : head?.Line,
            Functions = ordered.Select(e =>
            {
                var shown = InvitationModels.Ceremony(e, language, texts);
                return new PrintFunction
                {
                    EventId = e.Id, Title = shown.Title, Date = DateOnly.FromDateTime(e.Date), Time = e.StartTime, Place = shown.Location,
                };
            }).ToList(),
        };
    }

    /// <summary>Cleans what was typed. Call before checking, drawing or saving.</summary>
    public PrintCardDetails Tidy()
    {
        NameOne = TextTidy.LineOrNull(NameOne);
        NameTwo = TextTidy.LineOrNull(NameTwo);
        if (NameOne == null) (NameOne, NameTwo) = (NameTwo, null);
        HostFamily = TextTidy.LineOrNull(HostFamily);
        Contact = TextTidy.LineOrNull(Contact);
        Message = TextTidy.LineOrNull(Message);
        Line = Top == CardTop.Nothing ? null : TextTidy.LineOrNull(Line);
        if (Top != CardTop.Symbol) SymbolId = null;
        Functions ??= new();
        foreach (var f in Functions)
        {
            f.Title = TextTidy.LineOrNull(f.Title);
            f.Place = TextTidy.LineOrNull(f.Place);
        }
        return this;
    }

    /// <summary>What must be fixed before a card can be printed.</summary>
    public List<string> Problems(DateOnly today)
    {
        var errors = new List<string>();
        if (NameOne == null) errors.Add("Enter at least one name for the card.");
        if (MainDate == null) errors.Add("Choose the main date.");
        else if (MainDate < today) errors.Add("The main date has already passed.");
        if (Functions.Count == 0 || Functions.All(f => f.Place == null)) errors.Add("Choose at least one function with a place.");
        if (Functions.Count > MaxFunctions) errors.Add($"Choose up to {MaxFunctions} functions.");
        if (Functions.Any(f => f.Title == null || f.Date == null)) errors.Add("Every function needs a name and a date.");
        if (NameOne?.Length > MaxName || NameTwo?.Length > MaxName || HostFamily?.Length > MaxLine || Contact?.Length > MaxLine
            || Message?.Length > MaxMessage || Functions.Any(f => f.Title?.Length > MaxTitle || f.Place?.Length > MaxPlace))
            errors.Add("Some text is too long for the card. Please make it shorter.");
        if (Line?.Length > CardTopChoice.MaxLine) errors.Add(CardTopChoice.LineTooLong);
        return errors;
    }

    /// <summary>"Aarav &amp; Ananya" or "आरव संग अनन्या".</summary>
    public string Names(CardLanguage language) => NameTwo == null
        ? NameOne ?? ""
        : $"{NameOne} {(language == CardLanguage.Hindi ? "संग" : "&")} {NameTwo}";

    public DateOnly? FirstDate => Functions.Select(f => f.Date).Append(MainDate).Where(d => d != null).Min();

    /// <summary>The same model every design is drawn from, holding exactly these details.</summary>
    /// <param name="symbol">Markup of the chosen symbol.</param>
    public InvitationModel ToModel(CardLanguage language, CardTexts texts, string? symbol = null)
    {
        InvitationCeremony Ceremony(string? title, DateOnly? date, string? place, TimeOnly? time) =>
            InvitationModels.Ceremony(title ?? "", (date ?? default).ToDateTime(TimeOnly.MinValue), place, null, time, null, language, texts);

        var lines = texts.In(language, new Dictionary<string, string?>());
        if (Message != null) lines["message"] = Message;
        return new InvitationModel
        {
            Wedding = new InvitationWedding { Name = Names(language), HostFamily = HostFamily, Contact = Contact },
            Ceremony = Ceremony(null, MainDate, null, null),
            Events = Functions.OrderBy(f => f.Date).ThenBy(f => f.Time ?? TimeOnly.MaxValue)
                .Select(f => Ceremony(f.Title, f.Date, f.Place, f.Time)).ToList(),
            T = lines,
            Head = Top == null ? null : new CardHead(symbol, Line),
            Language = language == CardLanguage.Hindi ? "hi" : "en",
        };
    }

    /// <summary>
    /// "Use these changes in my WhatsApp card too": writes to the wedding only what the customer changed
    /// from <paramref name="before"/>, so a ready-made Hindi name isn't saved as if they had typed it.
    /// The message isn't part of the wedding, so it stays on the printed card.
    /// </summary>
    public void ApplyTo(TenantEntity wedding, IReadOnlyCollection<Event> events, PrintCardDetails before, CardLanguage language)
    {
        var hindi = language == CardLanguage.Hindi;
        if ((NameOne, NameTwo) != (before.NameOne, before.NameTwo))
        {
            if (hindi) wedding.NameHi = Names(language);
            else wedding.Name = Names(language);
        }
        if (HostFamily != before.HostFamily)
        {
            if (hindi) wedding.HostFamilyHi = HostFamily;
            else wedding.HostFamily = HostFamily;
        }
        if (Contact != before.Contact) wedding.Contact = Contact;

        foreach (var f in Functions)
        {
            var old = before.Functions.FirstOrDefault(b => b.EventId != null && b.EventId == f.EventId);
            var saved = old == null ? null : events.FirstOrDefault(e => e.Id == old.EventId);
            if (old == null || saved == null) continue;
            if (f.Title != old.Title)
            {
                if (hindi) saved.TitleHi = f.Title;
                // Two ceremonies of a wedding can't have the same name.
                else if (events.All(e => e.Id == saved.Id || !string.Equals(e.Title, f.Title, StringComparison.OrdinalIgnoreCase))) saved.Title = f.Title!;
            }
            if (f.Place != old.Place)
            {
                if (hindi) saved.LocationHi = f.Place;
                else saved.Location = f.Place;
            }
            if (f.Date != old.Date) saved.Date = DateTime.SpecifyKind(f.Date!.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
            if (f.Time != old.Time) saved.StartTime = f.Time;
        }
    }
}

public sealed class PrintFunction
{
    /// <summary>The wedding's own ceremony; null for one added only to the printed card.</summary>
    public Guid? EventId { get; set; }

    public string? Title { get; set; }
    public DateOnly? Date { get; set; }
    public TimeOnly? Time { get; set; }
    public string? Place { get; set; }
}
