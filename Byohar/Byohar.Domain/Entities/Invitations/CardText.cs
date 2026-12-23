namespace Byohar.Domain.Entities.Invitations;

/// <summary>The language a card is written in.</summary>
public enum CardLanguage
{
    English = 0,
    Hindi = 1,
}

/// <summary>
/// A fixed line of the designs in both languages, shown with <c>{{t.key}}</c>. Only lines the platform
/// admin changed or added are stored; the rest come from the built-in list.
/// </summary>
public class CardText
{
    /// <summary>The name used in designs, e.g. "celebrations".</summary>
    public string Key { get; set; } = string.Empty;

    public string English { get; set; } = string.Empty;
    public string Hindi { get; set; } = string.Empty;
    public DateTime UpdatedOn { get; set; }
    public string? UpdatedBy { get; set; }
}
