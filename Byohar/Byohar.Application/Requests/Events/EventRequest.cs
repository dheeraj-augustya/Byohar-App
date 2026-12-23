using Byohar.Application.Extensions;
using Byohar.Domain.Entities.Events;
using System;
using System.Collections.Generic;
using System.Text;

namespace Byohar.Application.Requests.Events;

public class EventRequest
{
    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTime Date { get; set; }

    /// <summary>India time, optional.</summary>
    public TimeOnly? StartTime { get; set; }

    public string? Location { get; set; }

    /// <summary>Google Maps link, optional.</summary>
    public string? MapUrl { get; set; }

    // For Hindi cards. Null (an older app) leaves the saved value alone; empty clears it.
    public string? TitleHi { get; set; }
    public string? LocationHi { get; set; }
    public string? DescriptionHi { get; set; }

    public bool IsActive { get; set; } = true;

    public string? BannerImageUrl { get; set; }

    /// <summary>Removes stray spaces from the name and place before they are compared and saved.</summary>
    public void Tidy()
    {
        Title = TextTidy.Line(Title);
        Location = TextTidy.LineOrNull(Location);
        TitleHi = TitleHi == null ? null : TextTidy.Line(TitleHi);
        LocationHi = LocationHi == null ? null : TextTidy.Line(LocationHi);
        DescriptionHi = DescriptionHi?.Trim();
    }

    /// <summary>What's wrong with the Hindi fields, or null.</summary>
    public string? HindiProblem() =>
        TitleHi?.Length > 120 ? "The Hindi ceremony name is too long (120 characters max)."
        : LocationHi?.Length > 200 ? "The Hindi venue is too long (200 characters max)."
        : DescriptionHi?.Length > 1000 ? "The Hindi details are too long (1000 characters max)."
        : null;

    /// <summary>Puts the Hindi fields that were sent on the ceremony.</summary>
    public void ApplyHindi(Event e)
    {
        if (TitleHi != null) e.TitleHi = TextTidy.LineOrNull(TitleHi);
        if (LocationHi != null) e.LocationHi = TextTidy.LineOrNull(LocationHi);
        if (DescriptionHi != null) e.DescriptionHi = DescriptionHi.Length == 0 ? null : DescriptionHi;
    }
}
