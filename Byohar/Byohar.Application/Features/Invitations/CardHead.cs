using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

/// <summary>What stands at the top of a card.</summary>
/// <param name="Symbol">Markup of a library symbol, ready to put into a page. Null = no symbol.</param>
/// <param name="Line">The blessing line as plain text. Null = no line.</param>
public sealed record CardHead(string? Symbol, string? Line)
{
    public static readonly CardHead Nothing = new(null, null);

    /// <summary>The symbol with its line in the card's language. A hidden symbol works too: cards that have it keep it.</summary>
    public static CardHead Of(CardSymbol symbol, CardLanguage language) =>
        new(Markup(symbol), language == CardLanguage.Hindi ? symbol.BlessingHi : symbol.BlessingEn);

    /// <summary>Null = only the card text line (also when the symbol no longer exists).</summary>
    public static async Task<CardHead?> LoadAsync(IUnitOfWork uow, CardTop top, Guid? symbolId, CardLanguage language, CancellationToken ct)
    {
        if (top == CardTop.Nothing) return Nothing;
        if (top != CardTop.Symbol || symbolId == null) return null;
        var symbol = await uow.Repository<CardSymbol>().Entities().AsNoTracking().FirstOrDefaultAsync(s => s.Id == symbolId, ct);
        return symbol == null ? null : Of(symbol, language);
    }

    private static string? Markup(CardSymbol symbol) =>
        symbol.Svg ?? (symbol.PrintImage == null ? null
            : $"<img class=\"symbol\" alt=\"\" src=\"data:image/png;base64,{Convert.ToBase64String(symbol.PrintImage)}\">");
}
