using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;

namespace Byohar.Application.Features.Invitations.Artwork;

/// <param name="Sample">Its text for the sample wedding, one entry a line. Empty for lists and drawings.</param>
public record ArtworkFieldDto(string Key, string Name, string Kind, decimal LeastWidth, decimal LeastHeight, decimal MostSize,
    bool Required, bool OnePerPage, List<string> Sample, List<string> SampleHi);

public record ArtworkPageDto(string Key, string Name, bool Optional, List<ArtworkFieldDto> Fields);

/// <summary>What the Artwork tab offers. Measures are millimetres.</summary>
public record ArtworkOptions(decimal Width, decimal Height, decimal Bleed, decimal Safe, List<ArtworkPageDto> Pages, DesignArtwork Start);

public class GetArtworkOptionsQuery : IRequest<Result<ArtworkOptions>>
{
    public DesignKind Kind { get; set; }
}

public partial class GetArtworkOptionsHandler(IUnitOfWork uow) : IRequestHandler<GetArtworkOptionsQuery, Result<ArtworkOptions>>
{
    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+(?:&|and|weds|और|एवं|संग)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Joiner();

    public async Task<Result<ArtworkOptions>> Handle(GetArtworkOptionsQuery request, CancellationToken ct)
    {
        var texts = await CardTexts.LoadAsync(uow, ct);
        var paper = ArtworkPaper.Of(request.Kind);
        var (en, hi) = (InvitationTemplateMapping.SampleJson(request.Kind, texts), InvitationTemplateMapping.SampleJson(request.Kind, texts, CardLanguage.Hindi));
        return Result<ArtworkOptions>.Success(new ArtworkOptions(paper.Width, paper.Height, paper.Bleed, paper.Safe,
            paper.Pages.Select(p => new ArtworkPageDto(p.Key, p.Name, p.Optional,
                p.Fields.Select(f => new ArtworkFieldDto(f.Key, f.Name, f.Kind, f.LeastWidth, f.LeastHeight, f.MostSize, f.Required, f.OnePerPage,
                    Sample(f, en, "&"), Sample(f, hi, "संग"))).ToList())).ToList(),
            ArtworkPaper.Start(request.Kind)));
    }

    private static List<string> Sample(ArtworkField field, JsonElement model, string joiner)
    {
        if (field.Kind != "text") return [];
        // The page number is only known inside the ledger.
        if (field.Key == "page") model = Merge(model, model.GetProperty("ledgerPages")[0]);
        var lines = Placeholders.Render(field.Html, model, htmlEncode: true).Split("</p>")
            .Select(l => WebUtility.HtmlDecode(Tag().Replace(l, "")).Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0 || !field.Key.StartsWith("name", StringComparison.Ordinal) || field.Key == "namesLine") return lines;
        var names = Joiner().Split(lines[0]);
        return field.Key switch
        {
            "name1" => [names[0]],
            "name2" => names.Length > 1 ? [names[1]] : [],
            _ => names.SelectMany((n, i) => i == 0 ? [n] : new[] { joiner, n }).ToList(),
        };
    }

    private static JsonElement Merge(JsonElement whole, JsonElement page)
    {
        var all = whole.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        foreach (var p in page.EnumerateObject()) all[p.Name] = p.Value;
        return JsonSerializer.SerializeToElement(all);
    }
}
