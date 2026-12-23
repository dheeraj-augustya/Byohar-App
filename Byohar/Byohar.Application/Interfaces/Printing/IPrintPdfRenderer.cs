using Byohar.Shared.Wrapper;

namespace Byohar.Application.Interfaces.Printing;

/// <summary>Turns a printed-card page into a PDF for the printer.</summary>
public interface IPrintPdfRenderer
{
    /// <summary>Address the page must read its fonts from. It exists only inside the renderer.</summary>
    string FontBaseUrl { get; }

    /// <summary>
    /// The PDF of a page from <c>PrintCardDocument</c>. Fails, with a message for the admin, when the
    /// text doesn't fit or the result isn't two pages of the card's size.
    /// </summary>
    Task<Result<byte[]>> RenderAsync(string html, CancellationToken ct = default);

    /// <summary>
    /// The same page as JPEG pictures, outside then inside, cut to the finished size (no bleed) for the
    /// customer to check. Fails like <see cref="RenderAsync"/> when the text doesn't fit.
    /// </summary>
    Task<Result<List<byte[]>>> PicturesAsync(string html, CancellationToken ct = default);
}
