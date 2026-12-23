namespace Byohar.Domain.Entities.Invitations;

/// <summary>A font file the platform admin added for themes. Files with the same family are its regular, bold…</summary>
public class DesignFont
{
    public Guid Id { get; set; }

    /// <summary>The name themes use.</summary>
    public string Family { get; set; } = string.Empty;

    /// <summary>The stored file, e.g. "0f…9a.woff2".</summary>
    public string FileName { get; set; } = string.Empty;

    public int WeightFrom { get; set; } = 400;

    /// <summary>The same as <see cref="WeightFrom"/> unless the font is variable.</summary>
    public int WeightTo { get; set; } = 400;

    public bool Italic { get; set; }

    /// <summary>Has every Hindi letter and joins them correctly.</summary>
    public bool HasHindi { get; set; }

    /// <summary>Where the right to use it comes from, as the admin wrote it.</summary>
    public string License { get; set; } = string.Empty;

    /// <summary>Offered in themes. A hidden font keeps working where it is used.</summary>
    public bool IsActive { get; set; } = true;

    public DateTime AddedOn { get; set; }
    public string? AddedBy { get; set; }
}
