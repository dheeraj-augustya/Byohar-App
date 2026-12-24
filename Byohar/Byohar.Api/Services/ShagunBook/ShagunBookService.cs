using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Notifications;
using Byohar.Application.Features.Shagun;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Interfaces.Billing;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.Printing;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.Shagun;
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
    string CashText, CardLanguage? Language);

/// <summary>Language 0 = English, 1 = Hindi; null (older apps) = the last choice.</summary>
public record BookLinkRequest(Guid? TemplateId, CardLanguage? Language = null);

/// <param name="Html">The page the PDF is made from. The same entries and design always give the same page.</param>
public record BookToPrint(Tenant Wedding, InvitationTemplate Design, string Html, bool HasEntries);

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
    private readonly IPrintPdfRenderer _pdf;
    private readonly IUnitOfWork _uow;
    private readonly IInvitationLinks _address;
    private readonly IDesignFiles _files;

    public ShagunBookService(ApplicationDbContext db, IWeddingFeatures features, IDataProtectionProvider protection, IPrintPdfRenderer pdf,
        IUnitOfWork uow, IInvitationLinks address, IDesignFiles files)
    {
        (_uow, _address, _files) = (uow, address, files);
        _pdf = pdf;
        _db = db;
        _features = features;
        _links = protection.CreateProtector("Shagun.Book.Link").ToTimeLimitedDataProtector();
    }

    private IQueryable<InvitationTemplate> BookDesigns =>
        _db.InvitationTemplates.AsNoTracking().Where(t => t.Kind == DesignKind.ShagunBook);

    public async Task<BookOverview> OverviewAsync(Guid tenantId, CancellationToken ct)
    {
        var wedding = await _db.Tenants.Where(t => t.Id == tenantId)
            .Select(t => new { t.ShagunBookTemplateId, Language = t.ShagunBookLanguage }).FirstOrDefaultAsync(ct);
        var chosen = wedding?.ShagunBookTemplateId;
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
            await entries.CountAsync(ct), ShagunBookBuilder.Rupees(cash), wedding?.Language);
    }

    /// <summary>The book to print for an order, with the owner's choice of design and language remembered.</summary>
    public async Task<Result<BookToPrint>> ToPrintAsync(Guid tenantId, Guid? templateId, CardLanguage language, BookPress press, CancellationToken ct)
    {
        var chosen = await ChooseAsync(tenantId, templateId, language, ct);
        if (!chosen.Succeeded) return Result<BookToPrint>.Fail(chosen.Messages);
        var (wedding, design) = chosen.Data;
        var model = (await ModelAsync(tenantId, language, ct))!;
        return Result<BookToPrint>.Success(new BookToPrint(wedding, design,
            ShagunBookDocument.PressPage(design.ToDesign(files: DesignFiles.Embedded(_files)), model, press), model.HasEntries));
    }

    private async Task<Result<(Tenant Wedding, InvitationTemplate Design)>> ChooseAsync(Guid tenantId, Guid? templateId, CardLanguage? language, CancellationToken ct)
    {
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.ShagunBook, ct) is { } off) return Result<(Tenant, InvitationTemplate)>.Fail(off);

        var wedding = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (wedding == null) return Result<(Tenant, InvitationTemplate)>.Fail("Wedding not found.");
        var design = templateId is { } id
            ? await BookDesigns.FirstOrDefaultAsync(t => t.Id == id && (t.IsActive || t.Id == wedding.ShagunBookTemplateId), ct)
            : await DesignForAsync(wedding.ShagunBookTemplateId, ct);
        if (design == null) return Result<(Tenant, InvitationTemplate)>.Fail("No Shagun book design is set up yet. Please contact Shagun support.");

        if (language is { } asked && !Enum.IsDefined(asked)) language = null;
        if (templateId != null) wedding.ShagunBookTemplateId = design.Id;
        if (language != null) wedding.ShagunBookLanguage = language;
        if (_db.ChangeTracker.HasChanges()) await _db.SaveChangesAsync(ct);
        return Result<(Tenant, InvitationTemplate)>.Success((wedding, design));
    }

    /// <summary>Remembers the design and language, and returns a private link that opens the book.</summary>
    public async Task<Result<string>> LinkAsync(Guid tenantId, Guid? templateId, CardLanguage? language, string apiBase, CancellationToken ct)
    {
        var chosen = await ChooseAsync(tenantId, templateId, language, ct);
        if (!chosen.Succeeded) return Result<string>.Fail(chosen.Messages);
        var (wedding, design) = chosen.Data;
        var opened = wedding.ShagunBookLanguage ?? wedding.CardLanguage;
        var token = _links.Protect($"{tenantId:N}|{design.Id:N}|{(int)opened}", LinkLife);
        return new Result<string> { Succeeded = true, Data = $"{apiBase}/book/{Uri.EscapeDataString(token)}" };
    }

    /// <summary>The book page behind a link; null when the link is wrong, expired or switched off.</summary>
    /// <param name="switchTo">The language button in the book: only for this view.</param>
    public async Task<string?> PageAsync(string token, CardLanguage? switchTo, CancellationToken ct) =>
        await OpenAsync(token, switchTo, ct) is { } book ? ShagunBookDocument.Page(book.Design.ToDesign(_address), book.Model) : null;

    /// <summary>The same book as a PDF. Null when the link is wrong, expired or switched off.</summary>
    public async Task<Result<(byte[] File, string Name)>?> PdfAsync(string token, CardLanguage? switchTo, CancellationToken ct)
    {
        if (await OpenAsync(token, switchTo, ct) is not { } book) return null;
        var made = await _pdf.RenderBookAsync(ShagunBookDocument.PdfPage(book.Design.ToDesign(files: DesignFiles.Embedded(_files)), book.Model), ct);
        if (!made.Succeeded) return Result<(byte[], string)>.Fail(made.Messages);
        return Result<(byte[], string)>.Success((made.Data!, $"{FileName(book.Model)}{(book.Model.IsHindi ? " (Hindi)" : "")}.pdf"));
    }

    private static string FileName(ShagunBookModel model) =>
        "Shagun Book - " + string.Concat(model.Wedding.Name.Split(Path.GetInvalidFileNameChars())).Trim();

    private async Task<(InvitationTemplate Design, ShagunBookModel Model)?> OpenAsync(string token, CardLanguage? switchTo, CancellationToken ct)
    {
        Guid tenantId, designId;
        var language = CardLanguage.English;
        try
        {
            var parts = _links.Unprotect(token).Split('|');
            tenantId = Guid.ParseExact(parts[0], "N");
            designId = Guid.ParseExact(parts[1], "N");
            if (parts.Length > 2) language = (CardLanguage)int.Parse(parts[2]);
        }
        catch (Exception)
        {
            return null;
        }
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.ShagunBook, ct) != null) return null;
        var design = await BookDesigns.FirstOrDefaultAsync(t => t.Id == designId, ct) ?? await DesignForAsync(null, ct);
        var model = await ModelAsync(tenantId, switchTo ?? language, ct);
        return design == null || model == null ? null : (design, model);
    }

    /// <summary>The book with the wedding's chosen design, for the Google Drive backup (no buttons).</summary>
    public async Task<(string Html, string FileName)?> ForBackupAsync(Guid tenantId, CancellationToken ct)
    {
        var wedding = await _db.Tenants.Where(t => t.Id == tenantId)
            .Select(t => new { t.ShagunBookTemplateId, Language = t.ShagunBookLanguage ?? t.CardLanguage }).FirstOrDefaultAsync(ct);
        if (wedding == null) return null;
        var design = await DesignForAsync(wedding.ShagunBookTemplateId, ct);
        var model = await ModelAsync(tenantId, wedding.Language, ct);
        if (design == null || model == null || !model.HasEntries) return null;
        return (ShagunBookDocument.Page(design.ToDesign(files: DesignFiles.Embedded(_files, small: true)), model, withTools: false), $"{FileName(model)}.html");
    }

    private async Task<InvitationTemplate?> DesignForAsync(Guid? chosenId, CancellationToken ct)
    {
        if (chosenId is { } id && await BookDesigns.FirstOrDefaultAsync(t => t.Id == id, ct) is { } chosen) return chosen;
        return await BookDesigns.OrderByDescending(t => t.IsDefault).ThenByDescending(t => t.IsActive)
            .ThenBy(t => t.SortOrder).FirstOrDefaultAsync(ct);
    }

    public async Task<ShagunBookModel?> ModelAsync(Guid tenantId, CardLanguage language, CancellationToken ct)
    {
        var wedding = await _db.Tenants.Where(t => t.Id == tenantId).Select(t => new { t.Name, t.NameHi }).FirstOrDefaultAsync(ct);
        if (wedding == null) return null;
        await WordListHandler.RefreshAsync(_db.HindiWords, ct);
        await DesignFonts.RefreshAsync(_uow, ct);
        var places = await new BookNames(_db).PlacesAsync(tenantId, ct);
        var texts = new CardTexts(await _db.CardTexts.AsNoTracking().ToListAsync(ct));
        var events = await _db.Set<Event>().AsNoTracking()
            .Where(e => EF.Property<Guid>(e, "TenantId") == tenantId)
            .Select(e => new { e.Id, e.Title, e.TitleHi, e.Date, e.Location, e.LocationHi })
            .ToListAsync(ct);
        var ceremonies = events.ToDictionary(e => e.Id, e =>
            new BookCeremonySource(e.Title, e.Date, e.Location, e.TitleHi ?? FunctionNames.Hindi(e.Title, texts), e.LocationHi));

        var rows = await _db.ShagunEntries.AsNoTracking()
            .Where(s => s.TenantId == tenantId && !s.IsDeleted)
            .Select(s => new
            {
                Entry = s,
                Name = s.Guest == null ? "" : (s.Guest.FirstName + " " + s.Guest.LastName).Trim(),
                NameHi = s.Guest == null ? null : s.Guest.NameHi,
                Relation = s.Guest == null ? null : s.Guest.Relation,
                City = s.Guest == null || s.Guest.Address == null ? null : s.Guest.Address.City,
                Mobile = s.Guest == null ? null : s.Guest.MobileNumber,
                Giver = s.GuestMember == null ? null : s.GuestMember.Name,
                GiverHi = s.GuestMember == null ? null : s.GuestMember.NameHi,
                GiverRelation = s.GuestMember == null ? (MemberRelation?)null : s.GuestMember.Relation,
            })
            .ToListAsync(ct);
        var sources = rows.Select(r =>
        {
            var ceremony = ceremonies.GetValueOrDefault(r.Entry.ReceiptEventId);
            return new BookSource(r.Name, r.Relation, r.City, r.Mobile, ceremony?.Title, r.Entry.CashAmount, r.Entry.Gifts,
                r.Entry.Notes, r.Entry.CreatedOn)
            {
                Family = r.Entry.GuestId, NameHi = r.NameHi, Giver = r.Giver, GiverHi = r.GiverHi, GiverRelation = r.GiverRelation,
                CityHi = TextTidy.Place(r.City) is { } city ? places.GetValueOrDefault(city) : null,
                CeremonyHi = ceremony?.TitleHi, GiftsHi = r.Entry.GiftsHi, NotesHi = r.Entry.NotesHi,
            };
        }).ToList();
        var name = ShagunRules.NameIn(wedding.Name, wedding.NameHi, language == CardLanguage.Hindi);
        return ShagunBookBuilder.Build(name, sources, ceremonies.Values.ToList(), WeddingClock.Now, language: language);
    }
}
