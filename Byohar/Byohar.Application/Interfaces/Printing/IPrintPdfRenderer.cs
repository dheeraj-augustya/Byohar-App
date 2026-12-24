using Byohar.Application.Features.Invitations;
using Byohar.Shared.Wrapper;

namespace Byohar.Application.Interfaces.Printing;

/// <summary>What a page is, for the "Test" button.</summary>
public enum FitPage { Card, Print, Book }

/// <param name="Pages">Every page as a JPEG picture, covers included.</param>
/// <param name="InsidePages">Pages without the covers.</param>
public sealed record BookDrawing(byte[] Pdf, List<byte[]> Pages, int InsidePages);

/// <summary>Turns printed cards and Shagun books into PDFs.</summary>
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

    /// <summary>
    /// A Shagun book from <c>ShagunBookDocument.PdfPage</c>: portrait A4, one page per sheet, fonts embedded.
    /// Fails rather than give a file with a wrong font, a wrong size or an empty page.
    /// </summary>
    Task<Result<byte[]>> RenderBookAsync(string html, CancellationToken ct = default);

    /// <summary>The PDF of <see cref="RenderBookAsync"/> together with a picture of each page, for the customer to check before buying.</summary>
    Task<Result<BookDrawing>> DrawBookAsync(string html, CancellationToken ct = default);

    /// <summary>Every place on the page where text is cut or runs over an edge. A web card is drawn on a small phone.</summary>
    Task<Result<List<FitProblem>>> FitProblemsAsync(string html, FitPage kind, CancellationToken ct = default);
}
