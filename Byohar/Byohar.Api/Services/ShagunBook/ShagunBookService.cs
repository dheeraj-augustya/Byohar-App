using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Notifications;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.Billing;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.ShagunBook;

/// <summary>A book design the owner can choose.</summary>
public record BookDesignOption(Guid Id, string Name, string? Description, string? Category, string AccentColor,
    bool IsDefault);

public record BookOverview(List<BookDesignOption> Designs, Guid? SelectedId, bool Allowed, int Entries,
    string CashText);

public record BookLinkRequest(Guid? TemplateId);

/// <summary>
/// The owner's Shagun book: every blessing received, drawn with a design made in the admin panel.
/// The book opens in the browser from a private link that expires, so it can be printed or saved
/// as a PDF without the app's login; the link carries the wedding and design, signed and time-limited.
/// </summary>
public class ShagunBookService
{
    /// <summary>How long an opened book link keeps working (long enough to print a big book).</summary>
    private static readonly TimeSpan LinkLife = TimeSpan.FromHours(2);

    private readonly ApplicationDbContext _db;
    private readonly IWeddingFeatures _features;
    private readonly ITimeLimitedDataProtector _links;

    public ShagunBookService(ApplicationDbContext db, IWeddingFeatures features, IDataProtectionProvider protection)
    {
        _db = db;
        _features = features;
        _links = protection.CreateProtector("Shagun.Book.Link").ToTimeLimitedDataProtector();
    }

    private IQueryable<InvitationTemplate> BookDesigns =>
        _db.InvitationTemplates.AsNoTracking().Where(t => t.Kind == DesignKind.ShagunBook);

    public async Task<BookOverview> OverviewAsync(Guid tenantId, CancellationToken ct)
    {
        var chosen = await _db.Tenants.Where(t => t.Id == tenantId).Select(t => t.ShagunBookTemplateId).FirstOrDefaultAsync(ct);
        var designs = await BookDesigns.Where(t => t.IsActive || t.Id == chosen)
            .OrderByDescending(t => t.IsDefault).ThenBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new BookDesignOption(t.Id, t.Name, t.Description, t.Category, t.AccentColor, t.IsDefault))
            .ToListAsync(ct);
        var entries = _db.ShagunEntries.Where(s => s.TenantId == tenantId && !s.IsDeleted);
        var cash = await entries.SumAsync(s => (decimal?)s.CashAmount, ct) ?? 0;
        var selected = designs.FirstOrDefault(d => d.Id == chosen)?.Id ?? designs.FirstOrDefault(d => d.IsDefault)?.Id
            ?? designs.FirstOrDefault()?.Id;
        return new BookOverview(designs, selected,
            await _features.BlockedAsync(tenantId, WeddingFeatures.ShagunBook, ct) == null,
            await entries.CountAsync(ct), ShagunBookBuilder.Rupees(cash));
    }

    /// <summary>Remembers the design and returns a private link that opens the book.</summary>
    public async Task<Result<string>> LinkAsync(Guid tenantId, Guid? templateId, string apiBase, CancellationToken ct)
    {
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.ShagunBook, ct) is { } off) return Result<string>.Fail(off);

        var wedding = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (wedding == null) return Result<string>.Fail("Wedding not found.");
        var design = templateId is { } id
            ? await BookDesigns.FirstOrDefaultAsync(t => t.Id == id && (t.IsActive || t.Id == wedding.ShagunBookTemplateId), ct)
            : await DesignForAsync(wedding.ShagunBookTemplateId, ct);
        if (design == null) return Result<string>.Fail("No Shagun book design is set up yet. Please contact Shagun support.");

        if (templateId != null && wedding.ShagunBookTemplateId != design.Id)
        {
            wedding.ShagunBookTemplateId = design.Id;
            await _db.SaveChangesAsync(ct);
        }
        var token = _links.Protect($"{tenantId:N}|{design.Id:N}", LinkLife);
        return new Result<string> { Succeeded = true, Data = $"{apiBase}/book/{Uri.EscapeDataString(token)}" };
    }

    /// <summary>The book page behind a link; null when the link is wrong, expired or switched off.</summary>
    public async Task<string?> PageAsync(string token, CancellationToken ct)
    {
        Guid tenantId, designId;
        try
        {
            var parts = _links.Unprotect(token).Split('|');
            tenantId = Guid.ParseExact(parts[0], "N");
            designId = Guid.ParseExact(parts[1], "N");
        }
        catch (Exception)
        {
            return null;
        }
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.ShagunBook, ct) != null) return null;
        var design = await BookDesigns.FirstOrDefaultAsync(t => t.Id == designId, ct) ?? await DesignForAsync(null, ct);
        var model = await ModelAsync(tenantId, ct);
        return design == null || model == null ? null : ShagunBookDocument.Page(design.ToDesign(), model);
    }

    /// <summary>The book with the wedding's chosen design, for the Google Drive backup (no buttons).</summary>
    public async Task<(string Html, string FileName)?> ForBackupAsync(Guid tenantId, CancellationToken ct)
    {
        var chosen = await _db.Tenants.Where(t => t.Id == tenantId).Select(t => t.ShagunBookTemplateId).FirstOrDefaultAsync(ct);
        var design = await DesignForAsync(chosen, ct);
        var model = await ModelAsync(tenantId, ct);
        if (design == null || model == null || !model.HasEntries) return null;
        var safe = string.Concat(model.Wedding.Name.Split(Path.GetInvalidFileNameChars())).Trim();
        return (ShagunBookDocument.Page(design.ToDesign(), model, withTools: false), $"Shagun Book - {safe}.html");
    }

    private async Task<InvitationTemplate?> DesignForAsync(Guid? chosenId, CancellationToken ct)
    {
        if (chosenId is { } id && await BookDesigns.FirstOrDefaultAsync(t => t.Id == id, ct) is { } chosen) return chosen;
        return await BookDesigns.OrderByDescending(t => t.IsDefault).ThenByDescending(t => t.IsActive)
            .ThenBy(t => t.SortOrder).FirstOrDefaultAsync(ct);
    }

    public async Task<ShagunBookModel?> ModelAsync(Guid tenantId, CancellationToken ct)
    {
        var name = await _db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(ct);
        if (name == null) return null;

        var sources = await _db.ShagunEntries.AsNoTracking()
            .Where(s => s.TenantId == tenantId && !s.IsDeleted)
            .Select(s => new BookSource(
                s.Guest == null ? "Guest" : (s.Guest.FirstName + " " + s.Guest.LastName).Trim(),
                s.Guest == null ? null : s.Guest.Relation,
                s.Guest == null || s.Guest.Address == null ? null : s.Guest.Address.City,
                s.Guest == null ? null : s.Guest.MobileNumber,
                _db.Set<Event>().Where(e => e.Id == s.ReceiptEventId).Select(e => e.Title).FirstOrDefault(),
                s.CashAmount, s.Gifts, s.Notes, s.CreatedOn))
            .ToListAsync(ct);
        var ceremonies = await _db.Set<Event>().AsNoTracking()
            .Where(e => EF.Property<Guid>(e, "TenantId") == tenantId)
            .Select(e => new BookCeremonySource(e.Title, e.Date, e.Location))
            .ToListAsync(ct);
        return ShagunBookBuilder.Build(name, sources, ceremonies, WeddingClock.Now);
    }
}
