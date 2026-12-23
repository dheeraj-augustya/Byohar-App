using Byohar.Domain.Common;
using Byohar.Domain.Entities.Guests;

namespace Byohar.Domain.Entities.Shagun;

/// <summary>
/// Cash and/or gifts received from an invited guest family (PRD §10).
/// A family can give more than once (e.g. at Haldi and at the wedding).
/// </summary>
public class ShagunEntry : FullAuditableEntity<Guid>
{
    public Guid GuestId { get; set; }
    public Guest? Guest { get; set; }

    // Preserve the ceremony at receipt even if the family moves later.
    public Guid ReceiptEventId { get; set; }
    public decimal CashAmount { get; set; }

    /// <summary>Free text, e.g. "Silver glass set, saree".</summary>
    public string? Gifts { get; set; }

    public string? Notes { get; set; }
}
