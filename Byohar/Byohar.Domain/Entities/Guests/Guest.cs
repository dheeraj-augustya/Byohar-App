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

}
