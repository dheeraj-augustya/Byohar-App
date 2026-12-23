using Byohar.Application.Extensions;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

/// <summary>What stands at the top of a card.</summary>
/// <param name="Symbol">Markup of a library symbol for the printed card. Null = no symbol.</param>
/// <param name="Line">The blessing line as plain text. Null = no line.</param>
/// <param name="WebSymbol">The same symbol for the web card, in the design's own colour.</param>
public sealed record CardHead(string? Symbol, string? Line, string? WebSymbol = null)
{
    public static readonly CardHead Nothing = new(null, null);

    /// <summary>The symbol with its line in the card's language. A hidden symbol works too: cards that have it keep it.</summary>
    public static CardHead Of(CardSymbol symbol, CardLanguage language) =>
        new(symbol.Svg ?? Picture(symbol.PrintImage), DefaultLine(symbol, language),
            // Web designs use "foil" for shining text, which would make a drawing invisible.
            symbol.Svg?.Replace("class=\"symbol foil\"", "class=\"symbol\"") ?? Picture(symbol.WebImage));

    public static string? DefaultLine(CardSymbol symbol, CardLanguage language) =>
        language == CardLanguage.Hindi ? symbol.BlessingHi : symbol.BlessingEn;

    /// <summary>The "blessing" card text: the line of a card without a symbol.</summary>
    public static string? PlainLine(CardTexts texts, CardLanguage language) =>
        TextTidy.LineOrNull(texts.In(language, new Dictionary<string, string?>()).GetValueOrDefault("blessing"));

    /// <param name="ownLine">The family's own line. Null = the symbol's (or the card text); empty = no line.</param>
    /// <param name="forWeb">Leaves out the large picture that only the printed card needs.</param>
    public static async Task<CardHead> LoadAsync(IUnitOfWork uow, CardTop top, Guid? symbolId, string? ownLine, CardLanguage language,
        CardTexts texts, CancellationToken ct, bool forWeb = false)
    {
        if (top == CardTop.Nothing) return Nothing;
        var symbol = top != CardTop.Symbol || symbolId == null ? null : await uow.Repository<CardSymbol>().Entities().AsNoTracking()
            .Where(s => s.Id == symbolId)
            .Select(s => new CardSymbol
            {
                Id = s.Id, Svg = s.Svg, BlessingHi = s.BlessingHi, BlessingEn = s.BlessingEn, WebImage = s.WebImage,
                PrintImage = forWeb ? null : s.PrintImage,
            }).FirstOrDefaultAsync(ct);
        var head = symbol == null ? new CardHead(null, PlainLine(texts, language)) : Of(symbol, language);
        return ownLine == null ? head : head with { Line = TextTidy.LineOrNull(ownLine) };
    }

    private static string? Picture(byte[]? png) =>
        png == null ? null : $"<img class=\"symbol\" alt=\"\" src=\"data:image/png;base64,{Convert.ToBase64String(png)}\">";
}
