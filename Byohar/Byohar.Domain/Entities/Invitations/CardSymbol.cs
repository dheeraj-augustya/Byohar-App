namespace Byohar.Domain.Entities.Invitations;

public enum SymbolCategory
{
    Hindu = 0,
    Sikh = 1,
    Jain = 2,
    Buddhist = 3,
    Christian = 4,
    Muslim = 5,

    /// <summary>For every family.</summary>
    Neutral = 6,
}

/// <summary>
/// A symbol (चिह्न) for the top of a card, with its blessing line. Added once by the platform admin and
/// usable on every design. The file is either cleaned SVG markup or a picture, never both.
/// </summary>
public class CardSymbol
{
    public Guid Id { get; set; }
    public string NameEn { get; set; } = string.Empty;
    public string NameHi { get; set; } = string.Empty;

    /// <summary>The line under the symbol on Hindi cards. Null = no line.</summary>
    public string? BlessingHi { get; set; }

    /// <summary>The line under the symbol on English cards. Null = no line.</summary>
    public string? BlessingEn { get; set; }

    public SymbolCategory Category { get; set; }

    /// <summary>Markup from the SVG cleaner, the only kind that may be put into a page as it is.</summary>
    public string? Svg { get; set; }

    /// <summary>A transparent PNG for the printed card.</summary>
    public byte[]? PrintImage { get; set; }

    /// <summary>The same picture, small, for web pages.</summary>
    public byte[]? WebImage { get; set; }

    /// <summary>Keeps its own colours instead of taking the card's gold, so it can't be printed in gold foil.</summary>
    public bool HasOwnColors { get; set; }

    /// <summary>Goes up with every new file, so browsers never show the old picture.</summary>
    public int FileVersion { get; set; } = 1;

    public int SortOrder { get; set; }

    /// <summary>Offered to families. Cards that already have a hidden symbol keep it.</summary>
    public bool IsVisible { get; set; } = true;

    public DateTime CreatedOn { get; set; }
    public DateTime? UpdatedOn { get; set; }
    public string? UpdatedBy { get; set; }
}
