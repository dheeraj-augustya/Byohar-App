using Byohar.Application.Features.Invitations.Artwork;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.Printing;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;

namespace Byohar.Application.Features.Invitations;

/// <summary>The print PDF of the design being edited (saved or not), with the sample wedding. Platform admins only.</summary>
public class GetSamplePrintPdfQuery : IRequest<Result<byte[]>>
{
    public string? PrintHtml { get; set; }
    public string? PrintCss { get; set; }
    public CardLanguage Language { get; set; }
    public DesignSymbols? Symbols { get; set; }
    public DesignTheme? Theme { get; set; }

    /// <summary>When set, the print code is made from it.</summary>
    public DesignArtwork? Artwork { get; set; }
}

public class GetSamplePrintPdfQueryHandler(IPrintPdfRenderer renderer, IUnitOfWork uow, IDesignFiles files)
    : IRequestHandler<GetSamplePrintPdfQuery, Result<byte[]>>
{
    public async Task<Result<byte[]>> Handle(GetSamplePrintPdfQuery request, CancellationToken ct)
    {
        await DesignFonts.RefreshAsync(uow, ct);
        if (request.Artwork is { } artwork)
        {
            if (artwork.Problems(DesignKind.Invitation) is { Count: > 0 } wrong) return Result<byte[]>.Fail(wrong);
            var code = ArtworkCode.Of(DesignKind.Invitation, artwork);
            (request.PrintHtml, request.PrintCss) = (code.PrintHtml, code.PrintCss);
        }
        if (string.IsNullOrWhiteSpace(request.PrintHtml)) return Result<byte[]>.Fail("Add the Print HTML first.");
        var texts = await CardTexts.LoadAsync(uow, ct);
        var sample = InvitationModels.Sample(language: request.Language, texts: texts,
            head: await DesignSymbols.HeadAsync(uow, request.Symbols, request.Language, texts, ct));
        var errors = PrintCode.Validate(request.PrintHtml, request.PrintCss, sample.ToJson());
        errors.AddRange(request.Theme?.Problems() ?? []);
        if (errors.Count > 0) return Result<byte[]>.Fail(errors);

        return await renderer.RenderAsync(
            PrintCardDocument.Page(request.PrintHtml, request.PrintCss ?? "", sample, renderer.FontBaseUrl, preview: false,
                look: DesignTheme.Read(request.Theme?.ToJson())?.Print, files: DesignFiles.Embedded(files)), ct);
    }
}

/// <summary>Checks shared by saving, previewing and printing. Empty print code is fine: the design just isn't sold printed.</summary>
public static class PrintCode
{
    private const int MaxLength = 200_000;

    public static List<string> Validate(string? html, string? css, System.Text.Json.JsonElement sample)
    {
        var errors = Placeholders.Validate(html ?? "", sample, PrintCardDocument.Drawings).Select(e => "Print HTML: " + e).ToList();
        if ((html?.Length ?? 0) > MaxLength) errors.Add("Print HTML is too large (200,000 characters max).");
        if ((css?.Length ?? 0) > MaxLength) errors.Add("Print CSS is too large (200,000 characters max).");
        return errors;
    }
}
