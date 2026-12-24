using System.Text.Json;

namespace Byohar.Application.Features.ShagunBook;

/// <summary>A family photo for the printed book. <paramref name="File"/> is its stored name, which never gets another picture.</summary>
public sealed record BookPhoto(Guid Id, string File, int Width, int Height, string? Caption);

/// <summary>What the printer needs, from the admin's "Printer settings".</summary>
/// <param name="BleedMm">How far an inside page's background goes past the cut line.</param>
/// <param name="BindingMm">Extra room on the side where the pages are bound.</param>
/// <param name="CoverBleedMm">The same as <paramref name="BleedMm"/>, for the front and back cover.</param>
/// <param name="PageMultiple">The number of inside pages can be divided by this.</param>
/// <param name="IncludedPages">A shorter book is filled with photos and lined pages up to this many inside pages.</param>
public sealed record BookPress(decimal BleedMm, decimal BindingMm, decimal CoverBleedMm, int PageMultiple, int IncludedPages, IReadOnlyList<BookPhoto> Photos)
{
    /// <summary>Not a real address: the PDF maker answers it itself.</summary>
    public const string PhotoAddress = "https://print.invalid/photo/";

    // The default encoder also escapes < and >, so a caption can't end the script.
    internal string ToJson(string title) => JsonSerializer.Serialize(new
    {
        title, bleed = BleedMm, binding = BindingMm, coverBleed = CoverBleedMm, multiple = PageMultiple, included = IncludedPages,
        photos = Photos.Select(p => new { src = PhotoAddress + p.File, width = p.Width, height = p.Height, caption = p.Caption }),
    });
}
