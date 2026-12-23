using Byohar.Application.Interfaces.Billing;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Features;

/// <param name="PlanLimited">True when "Always on" also lifts the plan's end date and limits.</param>
public record FeatureInfo(string Code, string Name, string Description, bool PlanLimited);

/// <param name="Access">This wedding's own setting (Default = follows the platform-wide one).</param>
/// <param name="Everyone">The platform-wide setting.</param>
/// <param name="Effective">What the wedding actually gets.</param>
public record FeatureState(string Code, string Name, string Description, bool PlanLimited,
    FeatureAccess Access, FeatureAccess Everyone, FeatureAccess Effective, string? Reason, string? UpdatedBy,
    DateTime? UpdatedOn);

public record FeatureUpdate(string Code, FeatureAccess Access, string? Reason);

/// <summary>What an owner's app needs: which features are switched off.</summary>
public record OwnerFeature(string Code, bool Enabled);

/// <summary>
/// On/off switches the platform admin sets per wedding, or for every wedding at once.
/// "Off" stops the feature with a support message; "Always on" lets a wedding keep using a
/// plan-limited feature after its plan ends or is full (pausing a wedding still stops everything).
/// </summary>
public class WeddingFeatureService : IWeddingFeatures
{
    public const string SwitchedOff =
        "This feature has been switched off for your wedding by Shagun support. Please contact support if you need it.";

    public static readonly IReadOnlyList<FeatureInfo> Catalog =
    [
        new(WeddingFeatures.AddGuests, "Add guests", "The owner adds guest families by hand.", true),
        new(WeddingFeatures.ImportGuests, "Upload guest list", "Add many families at once from a CSV or Excel file.", true),
        new(WeddingFeatures.QrJoin, "Guests join by QR", "Guests add their own family by scanning the wedding QR.", true),
        new(WeddingFeatures.AddCeremonies, "Add ceremonies", "Create new ceremonies (Haldi, Sangeet…).", true),
        new(WeddingFeatures.Gallery, "Photo uploads", "The owner and guests add photos to the gallery.", true),
        new(WeddingFeatures.SendInvitations, "Send invitations", "Send invitation cards on WhatsApp.", false),
        new(WeddingFeatures.AutoMessages, "Automatic WhatsApp", "Invitations, ceremony-morning reminders and thank-yous sent by the server.", false),
        new(WeddingFeatures.DriveBackup, "Google Drive backup", "Connect the owner's Google Drive and back up every night.", false),
        new(WeddingFeatures.DownloadBackup, "Download backup", "Download all wedding data as an Excel file.", false),
        new(WeddingFeatures.ShagunBook, "Shagun book", "Open, print and save the Shagun book as a PDF keepsake.", false),
    ];

    private readonly ApplicationDbContext _db;

    public WeddingFeatureService(ApplicationDbContext db) => _db = db;

    public static bool IsKnown(string code) => Catalog.Any(f => f.Code == code);

    private static FeatureAccess Resolve(FeatureAccess own, FeatureAccess everyone) =>
        own != FeatureAccess.Default ? own : everyone;

    public async Task<FeatureAccess> AccessAsync(Guid tenantId, string feature, CancellationToken ct)
    {
        var settings = await _db.TenantFeatureSettings.AsNoTracking()
            .Where(s => s.Feature == feature && (s.TenantId == tenantId || s.TenantId == WeddingFeatures.Everyone))
            .Select(s => new { s.TenantId, s.Access })
            .ToListAsync(ct);
        var own = settings.FirstOrDefault(s => s.TenantId == tenantId && tenantId != WeddingFeatures.Everyone)?.Access
                  ?? FeatureAccess.Default;
        var everyone = settings.FirstOrDefault(s => s.TenantId == WeddingFeatures.Everyone)?.Access ?? FeatureAccess.Default;
        return Resolve(own, everyone);
    }

    public async Task<string?> BlockedAsync(Guid tenantId, string feature, CancellationToken ct) =>
        await AccessAsync(tenantId, feature, ct) == FeatureAccess.Blocked ? SwitchedOff : null;

    /// <summary>Weddings where a feature is off (their own setting, or everyone's when they have none).</summary>
    public static IQueryable<Guid> BlockedWeddings(ApplicationDbContext db, string feature)
    {
        var everyoneBlocked = db.TenantFeatureSettings.Any(s => s.TenantId == WeddingFeatures.Everyone
                                                                && s.Feature == feature && s.Access == FeatureAccess.Blocked);
        return db.Tenants.Where(t =>
                db.TenantFeatureSettings.Any(s => s.TenantId == t.Id && s.Feature == feature && s.Access == FeatureAccess.Blocked)
                || (everyoneBlocked && !db.TenantFeatureSettings.Any(s => s.TenantId == t.Id && s.Feature == feature
                                                                          && s.Access != FeatureAccess.Default)))
            .Select(t => t.Id);
    }

    /// <summary>Every feature for one wedding, or the platform-wide settings (tenantId = Guid.Empty).</summary>
    public async Task<List<FeatureState>> ListAsync(Guid tenantId, CancellationToken ct)
    {
        var rows = await _db.TenantFeatureSettings.AsNoTracking()
            .Where(s => s.TenantId == tenantId || s.TenantId == WeddingFeatures.Everyone)
            .ToListAsync(ct);
        var isEveryone = tenantId == WeddingFeatures.Everyone;
        return Catalog.Select(f =>
        {
            var everyone = rows.FirstOrDefault(r => r.TenantId == WeddingFeatures.Everyone && r.Feature == f.Code);
            var own = isEveryone ? everyone : rows.FirstOrDefault(r => r.TenantId == tenantId && r.Feature == f.Code);
            var ownAccess = own?.Access ?? FeatureAccess.Default;
            var everyoneAccess = everyone?.Access ?? FeatureAccess.Default;
            return new FeatureState(f.Code, f.Name, f.Description, f.PlanLimited, ownAccess, everyoneAccess,
                Resolve(ownAccess, everyoneAccess), own?.Reason, own?.UpdatedBy, own?.UpdatedOn);
        }).ToList();
    }

    public async Task<List<OwnerFeature>> ForOwnerAsync(Guid tenantId, CancellationToken ct) =>
        (await ListAsync(tenantId, ct)).Select(f => new OwnerFeature(f.Code, f.Effective != FeatureAccess.Blocked)).ToList();

    /// <summary>How many weddings have their own setting for each feature (admin's "Features" page).</summary>
    public async Task<Dictionary<string, int>> OverrideCountsAsync(CancellationToken ct) =>
        await _db.TenantFeatureSettings.AsNoTracking()
            .Where(s => s.TenantId != WeddingFeatures.Everyone && s.Access != FeatureAccess.Default)
            .GroupBy(s => s.Feature)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    /// <summary>Sets one feature. Default removes the wedding's own setting.</summary>
    public async Task<Result<List<FeatureState>>> SetAsync(Guid tenantId, FeatureUpdate update, string adminEmail,
        CancellationToken ct)
    {
        if (!IsKnown(update.Code)) return Result<List<FeatureState>>.Fail("Unknown feature.");
        if (!Enum.IsDefined(update.Access)) return Result<List<FeatureState>>.Fail("Choose Default, Always on or Off.");
        var reason = update.Reason?.Trim();
        if (reason?.Length > 300) return Result<List<FeatureState>>.Fail("Reason is too long (300 characters max).");
        if (update.Access == FeatureAccess.Blocked && string.IsNullOrEmpty(reason))
            return Result<List<FeatureState>>.Fail("Give a reason for switching this off.");
        if (tenantId != WeddingFeatures.Everyone && !await _db.Tenants.AnyAsync(t => t.Id == tenantId, ct))
            return Result<List<FeatureState>>.Fail("Wedding not found.");

        var row = await _db.TenantFeatureSettings
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.Feature == update.Code, ct);
        if (update.Access == FeatureAccess.Default)
        {
            if (row != null) _db.TenantFeatureSettings.Remove(row);
        }
        else
        {
            if (row == null)
            {
                row = new TenantFeatureSetting { Id = Guid.NewGuid(), TenantId = tenantId, Feature = update.Code };
                _db.TenantFeatureSettings.Add(row);
            }
            row.Access = update.Access;
            row.Reason = string.IsNullOrEmpty(reason) ? null : reason;
            row.UpdatedBy = adminEmail;
            row.UpdatedOn = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);

        var name = Catalog.First(f => f.Code == update.Code).Name;
        var state = update.Access switch
        {
            FeatureAccess.Allowed => "is always on",
            FeatureAccess.Blocked => "is off",
            _ => "follows the default",
        };
        return Result<List<FeatureState>>.Success(await ListAsync(tenantId, ct), $"{name} {state}.");
    }
}
