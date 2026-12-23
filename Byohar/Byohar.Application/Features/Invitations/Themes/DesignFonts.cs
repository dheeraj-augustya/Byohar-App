using System.Collections.Frozen;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations.Themes;

public record FontFace(string File, int WeightFrom, int WeightTo, bool Italic);

public record FontFamily(string Name, List<FontFace> Faces, bool HasHindi, string License, bool IsBuiltIn, bool IsActive);

/// <summary>Our font list: the fonts that come with the app and those the admin added. Themes can use only these.</summary>
public static class DesignFonts
{
    private static readonly List<FontFamily> BuiltIn = PrintCardDocument.BuiltInFonts
        .GroupBy(f => f.Family)
        .Select(g => new FontFamily(g.Key, g.Select(f => new FontFace(f.File, f.Weight, f.Weight, f.Italic)).ToList(),
            HasHindi: g.Key is "Amita" or "Tiro Devanagari Hindi", "SIL Open Font License 1.1", true, true))
        .OrderBy(f => f.Name).ToList();

    private static FrozenDictionary<string, FontFamily> _all = Index([]);
    private static DateTime _read;

    public static IReadOnlyCollection<FontFamily> All => _all.Values;

    public static FontFamily? Find(string family) => _all.GetValueOrDefault(family);

    public static bool IsBuiltIn(string family) => BuiltIn.Any(f => f.Name.Equals(family, StringComparison.OrdinalIgnoreCase));

    public static void Use(IEnumerable<DesignFont> added) => _all = Index(added);

    private static FrozenDictionary<string, FontFamily> Index(IEnumerable<DesignFont> added) => BuiltIn
        .Concat(added.GroupBy(f => f.Family, StringComparer.OrdinalIgnoreCase).Select(g => new FontFamily(g.Key,
            g.OrderBy(f => f.WeightFrom).Select(f => new FontFace(f.FileName, f.WeightFrom, f.WeightTo, f.Italic)).ToList(),
            g.All(f => f.HasHindi), g.First().License, false, g.Any(f => f.IsActive))))
        .ToFrozenDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the admin's fonts again when the list is over a minute old, so every server sees new ones.</summary>
    public static async Task RefreshAsync(IUnitOfWork uow, CancellationToken ct, bool now = false)
    {
        if (!now && DateTime.UtcNow - _read < TimeSpan.FromMinutes(1)) return;
        Use(await uow.Repository<DesignFont>().Entities().AsNoTracking().ToListAsync(ct));
        _read = DateTime.UtcNow;
    }
}
