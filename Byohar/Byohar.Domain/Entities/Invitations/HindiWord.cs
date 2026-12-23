namespace Byohar.Domain.Entities.Invitations;

/// <summary>
/// The Hindi of an English word or short phrase, set by the platform admin. Used before any automatic
/// conversion. Only words the admin changed or added are stored; the rest come from the built-in list.
/// </summary>
public class HindiWord
{
    /// <summary>Small letters: "vip", "family friends".</summary>
    public string English { get; set; } = string.Empty;

    public string Hindi { get; set; } = string.Empty;
    public DateTime UpdatedOn { get; set; }
    public string? UpdatedBy { get; set; }
}
