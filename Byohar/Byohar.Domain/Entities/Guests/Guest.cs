using Byohar.Domain.Common;
using Byohar.Domain.Entities.Addresses;
using Byohar.Domain.Entities.Events;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace Byohar.Domain.Entities.Guests;

public class Guest:FullAuditableEntity<Guid>
{

    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;

    /// <summary>The full name on Hindi cards; null = the name as typed.</summary>
    public string? NameHi { get; set; }

    public string? MobileNumber { get; set; }

    public string? Relation { get; set; }

    public int TotalMembers { get; set; } = 1;

    public Guid? AddressId { get; set; }

    public Address? Address { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>When the family was checked in at the venue; null = not arrived yet.</summary>
    public DateTime? ArrivedOn { get; set; }

    /// <summary>The guest who invited this family (e.g. Manjeet came with Raju's invite).</summary>
    public Guid? InvitedByGuestId { get; set; }
    public Guest? InvitedBy { get; set; }

    /// <summary>True when the guest registered themselves by scanning the wedding QR.</summary>
    public bool SelfRegistered { get; set; }

    /// <summary>Private code for this guest's digital card link.</summary>
    public string? CardCode { get; set; }

    /// <summary>When the invitation card was sent on WhatsApp; null = not invited yet.</summary>
    public DateTime? InvitationSentOn { get; set; }

    /// <summary>Failed automatic WhatsApp sends; the automatic job stops trying after a few.</summary>
    public int InvitationAttempts { get; set; }

    /// <summary>
    /// Added from an uploaded guest list with "I'll send invitations myself": the automatic job
    /// leaves them alone. Sending their invitation by hand clears it.
    /// </summary>
    public bool InvitationOnHold { get; set; }

    // A non-null claim survives crashes and uncertain provider responses.
    public Guid? InvitationClaimId { get; set; }
}
