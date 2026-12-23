using System.Reflection;
using Byohar.Application.Features.Symbols;
using Byohar.Domain.Entities.Invitations;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Symbols;

/// <summary>Adds the first symbols when there are none. Runs at start-up. Files live in Invitations/Symbols.</summary>
public static class StarterSymbolSeeder
{
    private sealed record Starter(string File, string NameEn, string NameHi, string Blessing, SymbolCategory Category = SymbolCategory.Hindu);

    private static readonly Starter[] Starters =
    [
        new("ganesh", "Ganesh ji", "गणेश जी", "॥ श्री गणेशाय नमः ॥"),
        new("radha-krishna", "Radha Krishna", "राधा कृष्ण", "॥ श्री राधे कृष्ण ॥"),
        new("shiv", "Shiv ji", "शिव जी", "॥ ॐ नमः शिवाय ॥"),
        new("ram-sita", "Ram Sita", "राम सीता", "॥ श्री सीताराम ॥"),
        new("shiv-parvati", "Shiv Parvati", "शिव पार्वती", "॥ श्री गौरीशंकराय नमः ॥"),
        new("kalash", "Kalash (for everyone)", "कलश", "॥ शुभ मंगलम् ॥", SymbolCategory.Neutral),
    ];

    public static async Task SeedAsync(IServiceProvider services, ILogger log, CancellationToken ct = default)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (!await db.Database.CanConnectAsync(ct) || (await db.Database.GetPendingMigrationsAsync(ct)).Any()
                || await db.CardSymbols.AnyAsync(ct)) return;
            db.CardSymbols.AddRange(Create(DateTime.UtcNow));
            await db.SaveChangesAsync(ct);
            log.LogInformation("Added {Count} starter card symbols", Starters.Length);
        }
        catch (Exception ex)
        {
            // Never stop the API over this: the admin can add symbols by hand.
            log.LogError(ex, "Could not add the starter card symbols");
        }
    }

    /// <summary>The starter symbols, cleaned the same way as an upload.</summary>
    internal static List<CardSymbol> Create(DateTime now) => Starters.Select((s, i) =>
    {
        var (svg, error) = SvgCleaner.Clean(Read(s.File));
        return new CardSymbol
        {
            Id = Guid.NewGuid(), NameEn = s.NameEn, NameHi = s.NameHi, BlessingHi = s.Blessing, BlessingEn = s.Blessing, Category = s.Category,
            Svg = svg?.Markup ?? throw new InvalidOperationException($"Starter symbol {s.File}: {error}"), HasOwnColors = svg.HasOwnColors,
            SortOrder = i, CreatedOn = now, UpdatedOn = now, UpdatedBy = "starter",
        };
    }).ToList();

    private static byte[] Read(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"symbols/{file}.svg")
            ?? throw new InvalidOperationException($"Starter symbol file {file}.svg is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
