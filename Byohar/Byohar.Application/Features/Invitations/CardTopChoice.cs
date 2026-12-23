using Byohar.Application.Extensions;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Application.Features.Invitations;

/// <summary>
/// The top of a wedding's card. It is only ever the family's own choice or the design's default:
/// never guess a symbol from a name.
/// </summary>
/// <param name="Top">Null = a wedding from before symbols: its cards stay exactly as they were.</param>
/// <param name="LineEn">The family's own line on English cards. Null = the usual one; empty = none.</param>
/// <param name="ByFamily">False while it is still the design's default.</param>
public sealed record CardTopChoice(CardTop? Top, Guid? SymbolId, string? LineEn, string? LineHi, bool ByFamily)
{
    public const int MaxLine = 60;
    public const int MaxSeal = 24;
    public const string NoSuchTop = "Choose the top of your card.";
    public const string NoSuchSymbol = "That symbol is no longer available for this design. Please choose another.";
    public const string LineTooLong = "The line is too long (60 letters max).";

    public static CardTopChoice Of(TenantEntity w) => new(w.CardTop, w.CardSymbolId, w.CardLineEn, w.CardLineHi, w.CardTopByFamily);

    public static CardTopChoice DefaultOf(InvitationTemplate? design) =>
        new(design?.DefaultTop ?? CardTop.Line, design?.DefaultSymbolId, null, null, false);

    /// <summary>
    /// The choice after moving to another design: the family's own when that design allows it, else the
    /// design's default. An old wedding stays without one.
    /// </summary>
    public CardTopChoice On(InvitationTemplate design) =>
        Top == null || (ByFamily && (Top != CardTop.Symbol || design.AllowedSymbolIds?.Contains(SymbolId ?? default) != false))
            ? this : DefaultOf(design);

    public void ApplyTo(TenantEntity w) =>
        (w.CardTop, w.CardSymbolId, w.CardLineEn, w.CardLineHi, w.CardTopByFamily) =
            (Top, Top == CardTop.Symbol ? SymbolId : null, LineEn, LineHi, ByFamily);

    public string? OwnLine(CardLanguage language) => language == CardLanguage.Hindi ? LineHi : LineEn;

    /// <summary>What the card shows. Null = as before symbols existed.</summary>
    public async Task<CardHead?> HeadAsync(IUnitOfWork uow, CardLanguage language, CardTexts texts, CancellationToken ct, bool forWeb = false) =>
        Top is { } top ? await CardHead.LoadAsync(uow, top, SymbolId, OwnLine(language), language, texts, ct, forWeb) : null;

    /// <summary>Why this top can't be used on the design, or null. A symbol the wedding already has always stays possible.</summary>
    public static async Task<string?> ProblemAsync(IUnitOfWork uow, CardTop top, Guid? symbolId, TenantEntity wedding, InvitationTemplate? design,
        CancellationToken ct)
    {
        if (!Enum.IsDefined(top)) return NoSuchTop;
        if (top != CardTop.Symbol) return null;
        if (symbolId is not { } id) return NoSuchTop;
        if (wedding.CardTop == CardTop.Symbol && wedding.CardSymbolId == id) return null;
        return design?.AllowedSymbolIds?.Contains(id) != false
               && await uow.Repository<CardSymbol>().Entities().AnyAsync(s => s.Id == id && s.IsVisible, ct) ? null : NoSuchSymbol;
    }
}

/// <summary>A symbol the family can choose.</summary>
/// <param name="Svg">Cleaned markup, or null for a picture.</param>
/// <param name="HasOwnColors">A colour picture: it can't be printed in gold foil.</param>
public sealed record CardSymbolOption(Guid Id, string NameEn, string NameHi, string? LineEn, string? LineHi, string? Svg, string? ImageUrl,
    bool HasOwnColors);

/// <summary>Everything "Choose the top of your card" offers.</summary>
/// <param name="PlainLineEn">The line of a card without a symbol.</param>
public sealed record CardTopOptions(List<CardSymbolOption> Symbols, string? PlainLineEn, string? PlainLineHi)
{
    public static string PicturePath(Guid symbolId, int version) => $"/symbols/{symbolId:N}-{version}.png";

    /// <summary>The visible symbols the design allows, and the one the wedding already has.</summary>
    public static async Task<CardTopOptions> LoadAsync(IUnitOfWork uow, IInvitationLinks links, TenantEntity wedding, InvitationTemplate? design,
        CardTexts texts, CancellationToken ct)
    {
        var own = wedding.CardTop == CardTop.Symbol ? wedding.CardSymbolId : null;
        var allowed = design?.AllowedSymbolIds;
        var symbols = await uow.Repository<CardSymbol>().Entities().AsNoTracking().Where(s => s.IsVisible || s.Id == own)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.CreatedOn)
            .Select(s => new { s.Id, s.NameEn, s.NameHi, s.BlessingEn, s.BlessingHi, s.Svg, s.FileVersion, s.HasOwnColors }).ToListAsync(ct);
        return new CardTopOptions(symbols.Where(s => s.Id == own || allowed?.Contains(s.Id) != false)
                .Select(s => new CardSymbolOption(s.Id, s.NameEn, s.NameHi, s.BlessingEn, s.BlessingHi, s.Svg,
                    s.Svg == null ? links.Full(PicturePath(s.Id, s.FileVersion)) : null, s.HasOwnColors)).ToList(),
            CardHead.PlainLine(texts, CardLanguage.English), CardHead.PlainLine(texts, CardLanguage.Hindi));
    }
}
