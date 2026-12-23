using Byohar.Domain.Common;
using Byohar.Domain.Entities.Guests;

namespace Byohar.Domain.Entities.Shagun;

/// <summary>
/// Cash and/or gifts received from an invited guest family (PRD §10).
/// A family can give more than once (e.g. at Haldi and at the wedding).
/// </summary>
public class ShagunEntry : FullAuditableEntity<Guid>
{
    /// <summary>The main (invited) guest: every entry of the family is counted under them.</summary>
    public Guid GuestId { get; set; }
    public Guest? Guest { get; set; }

    /// <summary>Who of the family gave it; null = the main guest.</summary>
    public Guid? GuestMemberId { get; set; }
    public GuestMember? GuestMember { get; set; }

    // Preserve the ceremony at receipt even if the family moves later.
    public Guid ReceiptEventId { get; set; }
    public decimal CashAmount { get; set; }

    /// <summary>All gifts as one line, e.g. "Saree, Silver glass × 2" (written from <see cref="GiftItems"/>, or typed).</summary>
    public string? Gifts { get; set; }
    public string? GiftsHi { get; set; }
    public List<ShagunGift> GiftItems { get; set; } = [];

    public string? Notes { get; set; }
    public string? NotesHi { get; set; }
}
