using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

/// <summary>A design's symbol settings, as the admin panel sends and reads them.</summary>
public class DesignSymbols
{
    public CardTop Top { get; set; }

    /// <summary>The default symbol, when <see cref="Top"/> is a symbol.</summary>
    public Guid? SymbolId { get; set; }

    /// <summary>The symbols families may choose. Null = every visible one.</summary>
    public List<Guid>? AllowedIds { get; set; }

    public static DesignSymbols Of(InvitationTemplate t) =>
        new() { Top = t.DefaultTop, SymbolId = t.DefaultSymbolId, AllowedIds = t.AllowedSymbolIds };

    public void ApplyTo(InvitationTemplate t)
    {
        t.DefaultTop = Top;
        t.DefaultSymbolId = Top == CardTop.Symbol ? SymbolId : null;
        t.AllowedSymbolIds = AllowedIds?.Distinct().ToList();
    }

    /// <summary>What the design's previews show at the top.</summary>
    public static Task<CardHead> HeadAsync(IUnitOfWork uow, DesignSymbols? symbols, CardLanguage language, CardTexts texts, CancellationToken ct) =>
        CardHead.LoadAsync(uow, symbols?.Top ?? CardTop.Line, symbols?.SymbolId, null, language, texts, ct);

    public async Task<List<string>> ProblemsAsync(IUnitOfWork uow, CancellationToken ct)
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Top)) errors.Add("Choose what the card starts with.");
        if (Top == CardTop.Symbol && SymbolId == null) errors.Add("Choose the default symbol.");
        if (Top == CardTop.Symbol && SymbolId is { } id && AllowedIds is { } allowed && !allowed.Contains(id))
            errors.Add("The default symbol must be one of the allowed symbols.");
        var used = (AllowedIds ?? []).Concat(Top == CardTop.Symbol && SymbolId is { } own ? [own] : []).Distinct().ToList();
        if (used.Count > 0 && await uow.Repository<CardSymbol>().Entities().CountAsync(s => used.Contains(s.Id), ct) != used.Count)
            errors.Add("One of the chosen symbols no longer exists. Open the page again.");
        return errors;
    }
}
