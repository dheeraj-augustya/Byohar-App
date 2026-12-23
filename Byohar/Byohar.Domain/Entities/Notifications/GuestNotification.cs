using Byohar.Domain.Common;
using Byohar.Domain.Entities.Guests;

namespace Byohar.Domain.Entities.Notifications;

public enum NotificationKind
{
    MorningReminder = 0,
    ShagunThanks = 1,
}

/// <summary>
/// A message for one guest family. Guests read it on their digital card; the owner can also
/// forward it on WhatsApp. <see cref="DedupeKey"/> stops the same reminder being made twice.
/// </summary>
public class GuestNotification : FullAuditableEntity<Guid>
{
    public Guid GuestId { get; set; }
    public Guest? Guest { get; set; }

    public NotificationKind Kind { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;

    /// <summary>e.g. "rem:{eventId}:{guestId}" or "thx:{shagunEntryId}".</summary>
    public string DedupeKey { get; set; } = string.Empty;

    /// <summary>When the guest opened it on their card.</summary>
    public DateTime? ReadOn { get; set; }

    /// <summary>When the owner forwarded it on WhatsApp.</summary>
    public DateTime? SharedOn { get; set; }

    // ── Automatic WhatsApp delivery (only when the server has WhatsApp set up) ──

    /// <summary>When it was delivered on WhatsApp automatically.</summary>
    public DateTime? DeliveredOn { get; set; }

    /// <summary>Automatic sends tried so far; delivery stops after a few failures.</summary>
    public int DeliveryAttempts { get; set; }

    /// <summary>Last automatic delivery error.</summary>
    public string? DeliveryError { get; set; }

    // A non-null claim survives crashes and uncertain provider responses.
    public Guid? DeliveryClaimId { get; set; }
}
