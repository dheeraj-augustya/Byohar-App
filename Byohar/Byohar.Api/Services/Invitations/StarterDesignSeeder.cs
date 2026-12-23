using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Domain.Entities.Invitations;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Invitations;

/// <summary>
/// Adds the starter invitation designs when there are none yet, so every wedding has a
/// premium card from day one. Runs at start-up. Once designs exist it only improves starter code the
/// admin never touched; the admin's edits and deletions are never undone. Files live in Invitations/Starters/&lt;key&gt;/:
/// card.html, style.css, script.ts (source), script.js (compiled), message.txt and message.hi.txt (WhatsApp text). The printed card is
/// print/print.html and print/print.css for every design, plus the design's own print-theme.css.
/// </summary>
public static class StarterDesignSeeder
{
    private sealed record Starter(string Key, string Name, string Description, string Category, string Accent);

    private static readonly Starter[] Starters =
    [
        new("royal", "Royal Maroon & Gold",
            "Sindoor maroon and temple gold. Palace doors open with falling petals, a live countdown and the full schedule.",
            "Royal", "#6E1423"),
        new("blush", "Blush Floral",
            "Ivory paper, watercolour blush and floral sprigs with graceful script lettering.",
            "Floral", "#C66573"),
        new("midnight", "Midnight Art Deco",
            "Night blue and gold art-deco lines under a twinkling sky. Modern and grand.",
            "Modern", "#1E2A4A"),
    ];

    /// <summary>Shagun books: book.html, style.css, script.ts, script.js.</summary>
    private static readonly Starter[] Books =
    [
        new("book-royal", "Royal Bahi-Khata",
            "A maharaja's ledger: maroon velvet and gold foil cover, red-ruled ledger pages with brought-forward totals, and a gift register.",
            "Royal", "#6E1423"),
        new("book-ivory", "Ivory Heirloom",
            "Ivory cotton paper, fine gold borders and engraved serif type. Quiet, modern luxury made to be kept for generations.",
            "Heirloom", "#B08A3E"),
    ];

    public static async Task SeedAsync(IServiceProvider services, ILogger log, CancellationToken ct = default)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (!await db.Database.CanConnectAsync(ct) || (await db.Database.GetPendingMigrationsAsync(ct)).Any())
                return; // run "dotnet ef database update" first; seeding waits for the next start
            var now = DateTime.UtcNow;
            await SeedBooksAsync(db, now, log, ct);
            await UpgradeBooksAsync(db, log, ct);
            if (await db.InvitationTemplates.AnyAsync(t => t.Kind == DesignKind.Invitation, ct))
            {
                await AddPrintCodeAsync(db, log, ct);
                await AddHindiMessageAsync(db, log, ct);
                await UpgradeUntouchedAsync(db, log, ct);
                await NumberVersionsAsync(db, ct);
                return;
            }

            for (var i = 0; i < Starters.Length; i++)
            {
                var s = Starters[i];
                db.InvitationTemplates.Add(new InvitationTemplate
                {
                    Id = Guid.NewGuid(),
                    Name = s.Name,
                    Description = s.Description,
                    Category = s.Category,
                    AccentColor = s.Accent,
                    Html = Read(s.Key, "card.html"),
                    Css = Read(s.Key, "style.css"),
                    Script = Read(s.Key, "script.ts"),
                    CompiledScript = Read(s.Key, "script.js"),
                    MessageTemplate = Read(s.Key, "message.txt").Trim(),
                    MessageTemplateHi = Read(s.Key, "message.hi.txt").Trim(),
                    PrintHtml = Read("print", "print.html"),
                    PrintCss = PrintCss(s),
                    IsActive = true,
                    IsDefault = i == 0,
                    SortOrder = i,
                    CreatedOn = now,
                    UpdatedOn = now,
                    UpdatedBy = "starter",
                });
            }
            await db.SaveChangesAsync(ct);
            await NumberVersionsAsync(db, ct);
            log.LogInformation("Added {Count} starter invitation designs", Starters.Length);
        }
        catch (Exception ex)
        {
            // Never stop the API over this: the admin can still create designs by hand.
            log.LogError(ex, "Could not add the starter invitation designs");
        }
    }

    /// <summary>
    /// Every published design has a stored version of what customers see: the first one, and a new one when an update
    /// of the app changed a starter design.
    /// </summary>
    private static async Task NumberVersionsAsync(ApplicationDbContext db, CancellationToken ct)
    {
        foreach (var design in await db.InvitationTemplates.Where(t => t.Version > 0 || t.IsActive).ToListAsync(ct))
        {
            var last = await db.DesignVersions.Where(v => v.DesignId == design.Id && v.Number == design.Version).Select(v => v.ContentJson).FirstOrDefaultAsync(ct);
            if (last == DesignContent.Live(design).ToJson()) continue;
            if (last == null && design.Version > 0) design.Version--;
            db.DesignVersions.Add(SaveInvitationTemplateCommandHandler.NextVersion(design, "Byohar", DateTime.UtcNow));
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Gives starter designs added before printed cards existed their print code. Only where it was
    /// never set (null): print code the admin changed or cleared stays as it is.
    /// </summary>
    private static async Task AddPrintCodeAsync(ApplicationDbContext db, ILogger log, CancellationToken ct)
    {
        var names = Starters.Select(s => s.Name).ToArray();
        var designs = await db.InvitationTemplates
            .Where(t => t.Kind == DesignKind.Invitation && t.PrintHtml == null && t.PrintCss == null && names.Contains(t.Name))
            .ToListAsync(ct);
        if (designs.Count == 0) return;
        foreach (var design in designs)
        {
            design.PrintHtml = Read("print", "print.html");
            design.PrintCss = PrintCss(Starters.First(s => s.Name.Equals(design.Name, StringComparison.OrdinalIgnoreCase)));
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Added print code to {Count} starter invitation designs", designs.Count);
    }

    /// <summary>Gives starter designs their Hindi WhatsApp text, only where it was never set (null).</summary>
    private static async Task AddHindiMessageAsync(ApplicationDbContext db, ILogger log, CancellationToken ct)
    {
        var names = Starters.Select(s => s.Name).ToArray();
        var designs = await db.InvitationTemplates
            .Where(t => t.Kind == DesignKind.Invitation && t.MessageTemplateHi == null && names.Contains(t.Name))
            .ToListAsync(ct);
        if (designs.Count == 0) return;
        foreach (var design in designs)
        {
            var key = Starters.First(s => s.Name.Equals(design.Name, StringComparison.OrdinalIgnoreCase)).Key;
            design.MessageTemplateHi = Read(key, "message.hi.txt").Trim();
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Added the Hindi WhatsApp text to {Count} starter invitation designs", designs.Count);
    }

    /// <summary>
    /// Fingerprints of replaced starter code: before start times, host family and contact, then before
    /// Hindi cards, then before symbols, then before the Theme tab. When starter files change again, add the replaced version here.
    /// </summary>
    private static readonly (string Key, string Html, string Css, string Script)[] OldCards =
    [
        ("royal", "9fbcbca0b31ffd2a", "6720282ce625a268", "225534c06209169e"),
        ("blush", "418e454c5e604ab8", "a6b62ff03cedc388", "566c6eb46290d7ad"),
        ("midnight", "2cb7988c2eb56025", "408b4a691e0f6601", "64556f11c601312f"),
        ("royal", "144128f9ff92e2d7", "43a31cb24006b889", "71577fe5c7fccbd9"),
        ("blush", "ca8877d5f4b2e025", "5cde98e8ccf49f52", "d8e53eb494582f70"),
        ("midnight", "f7319a8ecef8758e", "28bebf286abf717b", "64556f11c601312f"),
        ("royal", "86cd561ff9708e54", "ed78408d32773bce", "50e9a5432092cfb1"),
        ("blush", "76d8a990a07faa17", "82750fa1e6dd5e65", "f372b9ef1d0c438c"),
        ("midnight", "988f1dd3c440df4d", "2c76b2f84748362b", "f0b6533d4e2fc20a"),
        ("midnight", "4d5346e42e723d36", "6a46502e430aefc5", "f0b6533d4e2fc20a"),
        ("royal", "9d93a3a12ee50e78", "f817d40a8b2f5e2f", "50e9a5432092cfb1"),
        ("blush", "2e7ca08d3695ee39", "7e07ff0467852173", "f372b9ef1d0c438c"),
        ("midnight", "4d5346e42e723d36", "a62d07feeaf57d3a", "f0b6533d4e2fc20a"),
    ];

    private static readonly string[] OldPrintHtml = ["1e5f0e75c8106c21", "7651b65c3a7e0141", "8f71074b25e8dec3", "1a0e61102c2dc96c", "f3be7dedcfc1a31c"];

    private static readonly Dictionary<string, string> OldPrintCss = new()
    {
        ["1eef44e549c57b8d"] = "royal", ["c3335fd38ddae249"] = "blush", ["fc6c86055564df47"] = "midnight",
        ["586b1fca9c0fcc5f"] = "royal", ["6bcab6fc55184073"] = "blush", ["1e256e88e930ddb8"] = "midnight",
        ["a861bdca30abe7c8"] = "royal", ["d24acd94f39a1891"] = "blush", ["66f04483b707bcc9"] = "midnight",
    };

    /// <summary>Moves designs that still have the old starter code, letter for letter, to today's version.</summary>
    private static async Task UpgradeUntouchedAsync(ApplicationDbContext db, ILogger log, CancellationToken ct)
    {
        var upgraded = 0;
        foreach (var design in await db.InvitationTemplates.Where(t => t.Kind == DesignKind.Invitation).ToListAsync(ct))
        {
            var changed = false;
            var card = (Fingerprint(design.Html), Fingerprint(design.Css), Fingerprint(design.Script));
            if (OldCards.FirstOrDefault(o => (o.Html, o.Css, o.Script) == card).Key is { } key)
            {
                design.Html = Read(key, "card.html");
                design.Css = Read(key, "style.css");
                design.Script = Read(key, "script.ts");
                design.CompiledScript = Read(key, "script.js");
                changed = true;
            }
            if (design.PrintHtml != null && OldPrintHtml.Contains(Fingerprint(design.PrintHtml)))
            {
                design.PrintHtml = Read("print", "print.html");
                changed = true;
            }
            if (design.PrintCss != null && OldPrintCss.TryGetValue(Fingerprint(design.PrintCss), out var printKey))
            {
                design.PrintCss = PrintCss(Starters.First(s => s.Key == printKey));
                changed = true;
            }
            else if (MovePrintColorsToTheme(design)) changed = true;
            if (changed) upgraded++;
            else if (Starters.FirstOrDefault(s => s.Name == design.Name) is { } starter
                     && Fingerprint(design.Html) != Fingerprint(Read(starter.Key, "card.html")))
                log.LogInformation("{Design} was edited in the admin panel, so it keeps its own code. Use {{{{t.…}}}} texts for Hindi cards", design.Name);
            if (Starters.FirstOrDefault(s => s.Name == design.Name) is { } printed && !string.IsNullOrWhiteSpace(design.PrintHtml)
                && (Fingerprint(design.PrintHtml), Fingerprint(design.PrintCss ?? "")) != (Fingerprint(Read("print", "print.html")), Fingerprint(PrintCss(printed))))
                log.LogInformation("The printed card of {Design} was edited in the admin panel, so it keeps its own code", design.Name);
        }
        if (upgraded == 0) return;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Updated {Count} starter invitation designs to the newest version", upgraded);
    }

    /// <summary>The print colours the old theme picker wrote into the CSS, and their place in a theme.</summary>
    private static readonly (string Variable, string Role)[] PrintColors =
        [("cover", "bg"), ("cover-text", "onbg"), ("metal", "metal"), ("paper", "bg2"), ("ink", "text"), ("accent", "accent"), ("line", "line")];

    /// <summary>What those colours were in each starter.</summary>
    private static readonly Dictionary<string, string[]> OwnPrintColors = new()
    {
        ["royal"] = ["#5a0f1c", "#fbf4e4", "#dcb55c", "#fbf4e4", "#3a1218", "#5a0f1c", "#b98d35"],
        ["blush"] = ["#fdf6f1", "#5c3a40", "#a8434f", "#fffdfa", "#4a2f34", "#a8434f", "#cf9f8f"],
        ["midnight"] = ["#141d3d", "#f3ecd8", "#d9b765", "#f8f5ec", "#1d2747", "#1e2a4a", "#b08d3c"],
    };

    /// <summary>
    /// A print CSS in which only the picker's colours were changed becomes today's CSS, with those colours in the
    /// design's theme: it looks the same, and the Theme tab can change it.
    /// </summary>
    internal static bool MovePrintColorsToTheme(InvitationTemplate design)
    {
        if (design.PrintCss is not { } css) return false;
        var places = PrintColors.Select(p => Regex.Matches(css, $@"(?<![\w-])--{p.Variable}\s*:\s*(#[0-9a-fA-F]{{6}})").LastOrDefault()?.Groups[1]).ToList();
        if (places.Any(p => p == null)) return false;
        foreach (var (key, own) in OwnPrintColors)
        {
            var original = css;
            for (var i = 0; i < places.Count; i++) original = original.Remove(places[i]!.Index, 7).Insert(places[i]!.Index, own[i]);
            if (OldPrintCss.GetValueOrDefault(Fingerprint(original)) != key) continue;

            var theme = DesignTheme.Read(design.Theme) ?? new DesignTheme();
            var colors = theme.Print.Colors ??= [];
            for (var i = 0; i < places.Count; i++)
                if (!places[i]!.Value.Equals(own[i], StringComparison.OrdinalIgnoreCase)) colors.TryAdd(PrintColors[i].Role, places[i]!.Value);
            if (colors.TryGetValue("accent", out var accent)) colors.TryAdd("heading", accent);
            (design.Theme, design.PrintCss) = (theme.ToJson(), PrintCss(Starters.First(s => s.Key == key)));
            return true;
        }
        return false;
    }

    /// <summary>Earlier versions of the starter books (before Hindi and families, then before labels and the server PDF, then before the Theme tab, then before the ledger followed the page margin).</summary>
    private static readonly (string Key, string Html, string Css, string Script)[] OldBooks =
    [
        ("book-royal", "7f6903fd0aa6a6e5", "be0d0180c2b33e87", "0e2b0d57a96af27c"),
        ("book-ivory", "dd5ef14d1761ea9a", "9f5c1fd07c41277a", "c11c88f11f9106bb"),
        ("book-royal", "cf4689fe70b2cbdd", "b39c789f38829cf9", "d01804268e4729a3"),
        ("book-ivory", "ec2b4727eebcfb58", "b50fc2cebfef0ad8", "a8e0dd79e2d831cb"),
        ("book-royal", "71a289e796ccc2ba", "71fb364a5b824ba0", "05135a14299edb5c"),
        ("book-ivory", "398ce242c91676b8", "a6ef0fba83101c08", "426a6c4d80e65e6f"),
        ("book-royal", "be2d62e052fa18c6", "5a89b2bbbb4878a3", "05135a14299edb5c"),
    ];

    /// <summary>Brings starter books nobody edited up to date. A book the admin changed keeps its own code.</summary>
    private static async Task UpgradeBooksAsync(ApplicationDbContext db, ILogger log, CancellationToken ct)
    {
        var upgraded = 0;
        foreach (var design in await db.InvitationTemplates.Where(t => t.Kind == DesignKind.ShagunBook).ToListAsync(ct))
        {
            var code = (Fingerprint(design.Html), Fingerprint(design.Css), Fingerprint(design.Script));
            if (OldBooks.FirstOrDefault(o => (o.Html, o.Css, o.Script) == code).Key is { } key)
            {
                design.Html = Read(key, "book.html");
                design.Css = Read(key, "style.css");
                design.Script = Read(key, "script.ts");
                design.CompiledScript = Read(key, "script.js");
                upgraded++;
            }
            else if (Books.FirstOrDefault(s => s.Name == design.Name) is { } starter
                     && Fingerprint(design.Html) != Fingerprint(Read(starter.Key, "book.html")))
                log.LogInformation("{Design} was edited in the admin panel, so it keeps its own code. Use {{{{t.…}}}} texts and rows for Hindi and families", design.Name);
        }
        if (upgraded == 0) return;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Updated {Count} starter Shagun books to the newest version", upgraded);
    }

    private static string Fingerprint(string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code.Replace("\r\n", "\n"))))[..16];

    /// <summary>The shared layout, then the design's own colours and fonts (the royal design is the layout's default).</summary>
    private static string PrintCss(Starter s) =>
        Read("print", "print.css") + (s.Key == "royal" ? "" : "\n" + Read(s.Key, "print-theme.css"));

    /// <summary>
    /// What a new "Premium arch card" starts with (not saved): the premium printed card, and the web card
    /// of the royal design as it is today.
    /// </summary>
    public static async Task<InvitationTemplate> PremiumArchAsync(ApplicationDbContext db, CancellationToken ct)
    {
        var royal = Starters[0];
        var web = await db.InvitationTemplates.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Kind == DesignKind.Invitation && t.Name == royal.Name, ct);
        return new InvitationTemplate
        {
            Category = "Premium",
            AccentColor = royal.Accent,
            Html = web?.Html ?? Read(royal.Key, "card.html"),
            Css = web?.Css ?? Read(royal.Key, "style.css"),
            Script = web?.Script ?? Read(royal.Key, "script.ts"),
            CompiledScript = web?.CompiledScript ?? Read(royal.Key, "script.js"),
            MessageTemplate = web?.MessageTemplate ?? Read(royal.Key, "message.txt").Trim(),
            MessageTemplateHi = web?.MessageTemplateHi ?? Read(royal.Key, "message.hi.txt").Trim(),
            PrintHtml = Read("print", "print.html"),
            PrintCss = PrintCss(royal),
            IsActive = false,
            SortOrder = 100,
        };
    }

    private static async Task SeedBooksAsync(ApplicationDbContext db, DateTime now, ILogger log, CancellationToken ct)
    {
        if (await db.InvitationTemplates.AnyAsync(t => t.Kind == DesignKind.ShagunBook, ct)) return;
        for (var i = 0; i < Books.Length; i++)
        {
            var s = Books[i];
            db.InvitationTemplates.Add(new InvitationTemplate
            {
                Id = Guid.NewGuid(),
                Kind = DesignKind.ShagunBook,
                Name = s.Name,
                Description = s.Description,
                Category = s.Category,
                AccentColor = s.Accent,
                Html = Read(s.Key, "book.html"),
                Css = Read(s.Key, "style.css"),
                Script = Read(s.Key, "script.ts"),
                CompiledScript = Read(s.Key, "script.js"),
                MessageTemplate = string.Empty,
                IsActive = true,
                IsDefault = i == 0,
                SortOrder = i,
                CreatedOn = now,
                UpdatedOn = now,
                UpdatedBy = "starter",
            });
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Added {Count} starter Shagun book designs", Books.Length);
    }

    private static string Read(string key, string file)
    {
        // RecursiveDir uses "\" on Windows and "/" elsewhere, so match either.
        var assembly = Assembly.GetExecutingAssembly();
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.Replace('\\', '/').Equals($"starters/{key}/{file}", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Starter design file {key}/{file} is missing.");
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }
}
