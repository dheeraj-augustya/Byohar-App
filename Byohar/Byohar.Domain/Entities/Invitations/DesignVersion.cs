namespace Byohar.Domain.Entities.Invitations;

/// <summary>One published state of a design. Never changed, so an old version can always be brought back.</summary>
public class DesignVersion
{
    public Guid Id { get; set; }
    public Guid DesignId { get; set; }

    /// <summary>1, 2, 3… for each design.</summary>
    public int Number { get; set; }

    /// <summary>The whole design (DesignContent as JSON).</summary>
    public string ContentJson { get; set; } = string.Empty;

    public DateTime PublishedOn { get; set; }
    public string? PublishedBy { get; set; }
}
