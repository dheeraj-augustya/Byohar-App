using Byohar.Domain.Common;
using System;
using System.Collections.Generic;
using System.Text;

namespace Byohar.Domain.Entities.Events;

public class Event : AuditableEntity<Guid>
{
    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTime Date { get; set; }

    /// <summary>India time. Null = not decided yet, so cards show only the date.</summary>
    public TimeOnly? StartTime { get; set; }

    public string? Location { get; set; }

    /// <summary>The owner's own Google Maps link. Null = cards link to a map search for the location.</summary>
    public string? MapUrl { get; set; }

    // For Hindi cards. Null = a common function name is translated (Haldi), anything else is shown as typed.
    public string? TitleHi { get; set; }
    public string? LocationHi { get; set; }
    public string? DescriptionHi { get; set; }

    public bool IsActive { get; set; } = true;

    public new Guid? TenantId { get; set; }

    public string? BannerImageUrl { get; set; }
}
