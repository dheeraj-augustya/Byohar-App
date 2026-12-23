using System;
using System.Collections.Generic;
using System.Text;

namespace Byohar.Application.Responses.Events;

public class EventResponse
{
    public Guid Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTime Date { get; set; }

    public TimeOnly? StartTime { get; set; }

    public string? Location { get; set; }

    public string? MapUrl { get; set; }

    public string? TitleHi { get; set; }

    public string? LocationHi { get; set; }

    public string? DescriptionHi { get; set; }

    public bool IsActive { get; set; }

    public string? BannerImageUrl { get; set; }
}
