namespace Byohar.Domain.Entities.Invitations;

/// <summary>What a design draws. Each kind has its own default and its own list in the admin panel.</summary>
public enum DesignKind
{
    /// <summary>The invitation card a guest opens from WhatsApp.</summary>
    Invitation = 0,

    /// <summary>The owner's Shagun book: every blessing received, as a keepsake to print or save as PDF.</summary>
    ShagunBook = 1,
}

/// <summary>What stands at the top of a card.</summary>
public enum CardTop
{
    /// <summary>Only the blessing line, without a symbol.</summary>
    Line = 0,

    /// <summary>A symbol from the library with its line.</summary>
    Symbol = 1,

    /// <summary>Neither.</summary>
    Nothing = 2,
}

/// <summary>
/// An invitation card design. Global (not per wedding): the platform admin builds it in the
/// admin panel from HTML, CSS and TypeScript, and every wedding can choose it.
/// The HTML and the WhatsApp message use {{placeholders}} filled from the guest and wedding.
/// </summary>
public class InvitationTemplate
{
    public Guid Id { get; set; }

    /// <summary>Set when the design is created; never changes.</summary>
    public DesignKind Kind { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>Free label used to group designs, e.g. "Royal", "Floral", "Minimal".</summary>
    public string? Category { get; set; }

    /// <summary>Hex colour (#RRGGBB) used for the design's tile in the apps.</summary>
    public string AccentColor { get; set; } = "#6E1423";

    /// <summary>Image shown as the link preview on WhatsApp (og:image). Optional.</summary>
    public string? CoverImageUrl { get; set; }

    /// <summary>Card body markup with {{placeholders}}.</summary>
    public string Html { get; set; } = string.Empty;

    public string Css { get; set; } = string.Empty;

    /// <summary>TypeScript as the admin wrote it (kept for editing).</summary>
    public string Script { get; set; } = string.Empty;

    /// <summary>JavaScript compiled from <see cref="Script"/> in the admin panel; this is what runs.</summary>
    public string CompiledScript { get; set; } = string.Empty;

    /// <summary>WhatsApp text sent with the card link, with {{placeholders}}. Empty for Shagun books.</summary>
    public string MessageTemplate { get; set; } = string.Empty;

    /// <summary>
    /// The WhatsApp text for Hindi cards. Empty = Hindi cards use <see cref="MessageTemplate"/>.
    /// Null = never set, so a starter design may still receive its Hindi text at start-up.
    /// </summary>
    public string? MessageTemplateHi { get; set; }

    /// <summary>
    /// The printed card (outside and inside sheets), with {{placeholders}}. Empty = not available printed.
    /// Null = never set, so a starter design may still receive its print code at start-up.
    /// </summary>
    public string? PrintHtml { get; set; }

    public string? PrintCss { get; set; }

    /// <summary>Colours, fonts, sizes, pictures and sections chosen in the Theme tab (DesignTheme as JSON). Null = as the code says.</summary>
    public string? Theme { get; set; }

    /// <summary>
    /// The pictures and boxes of a design made from a designer's artwork (DesignArtwork as JSON); its HTML and CSS are
    /// made from them. Null = a design written as code.
    /// </summary>
    public string? Artwork { get; set; }

    /// <summary>The published version customers see. 0 = never published.</summary>
    public int Version { get; set; }

    /// <summary>Changes that aren't published yet (DesignContent as JSON). Null = none.</summary>
    public string? DraftJson { get; set; }

    public DateTime? DraftOn { get; set; }
    public string? DraftBy { get; set; }

    /// <summary>The top a new wedding's card starts with. The design's previews show it too.</summary>
    public CardTop DefaultTop { get; set; }

    /// <summary>Set only when <see cref="DefaultTop"/> is a symbol.</summary>
    public Guid? DefaultSymbolId { get; set; }

    /// <summary>The symbols families may choose on this design. Null = every visible one.</summary>
    public List<Guid>? AllowedSymbolIds { get; set; }

    /// <summary>Offered to owners. Hidden designs keep working for weddings that already use them.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Used by weddings that haven't chosen a design. Exactly one design is the default.</summary>
    public bool IsDefault { get; set; }

    public int SortOrder { get; set; }

    public DateTime CreatedOn { get; set; }
    public DateTime? UpdatedOn { get; set; }
    public string? UpdatedBy { get; set; }
}
