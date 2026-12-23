using Byohar.Application.Features.Notifications;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Gallery;
using Byohar.Domain.Entities.Guests;
using Byohar.Persistance.Contexts;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Backup;

public record BackupFile(byte[] Bytes, string FileName, BackupCounts Counts);

public record BackupCounts(int Families, int People, int ShagunEntries, decimal Cash, int Ceremonies, int Photos);

/// <summary>
/// Everything an owner would want to keep from their wedding, in one Excel workbook: a summary,
/// the guest list, shagun and gifts, ceremonies, messages sent and the photo list. Photos
/// themselves are copied to Drive separately. Read straight from the database for one wedding.
/// </summary>
public class WeddingBackupWorkbook
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static readonly XLColor Maroon = XLColor.FromHtml("#6E1423");
    private static readonly XLColor Cream = XLColor.FromHtml("#FBF3E4");

    private readonly ApplicationDbContext _db;

    public WeddingBackupWorkbook(ApplicationDbContext db) => _db = db;

    /// <summary>India time, as the family reads it.</summary>
    private static DateTime? Local(DateTime? utc) => utc?.AddMinutes(330);

    public async Task<BackupFile?> BuildAsync(Guid tenantId, CancellationToken ct)
    {
        var wedding = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (wedding == null) return null;

        var ceremonies = await _db.Set<Event>().AsNoTracking()
            .Where(e => EF.Property<Guid>(e, "TenantId") == tenantId)
            .OrderBy(e => e.Date)
            .ToListAsync(ct);
        var guests = await _db.Guests.AsNoTracking()
            .Include(g => g.Address)
            .Include(g => g.InvitedBy)
            .Where(g => g.TenantId == tenantId && !g.IsDeleted)
            .OrderBy(g => g.FirstName).ThenBy(g => g.LastName)
            .ToListAsync(ct);
        var shagun = await _db.ShagunEntries.AsNoTracking()
            .Include(s => s.Guest).Include(s => s.GuestMember)
            .Where(s => s.TenantId == tenantId && !s.IsDeleted)
            .OrderBy(s => s.CreatedOn)
            .ToListAsync(ct);
        var messages = await _db.GuestNotifications.AsNoTracking()
            .Include(n => n.Guest)
            .Where(n => n.TenantId == tenantId && !n.IsDeleted)
            .OrderBy(n => n.CreatedOn)
            .ToListAsync(ct);
        var photos = await _db.GalleryPhotos.AsNoTracking()
            .Where(p => p.TenantId == tenantId && !p.IsDeleted)
            .OrderBy(p => p.CreatedOn)
            .ToListAsync(ct);
        var copies = await _db.DrivePhotoCopies.AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .ToDictionaryAsync(c => c.PhotoId, c => c.DriveFileId, ct);

        var titles = ceremonies.ToDictionary(e => e.Id, e => e.Title);
        string Name(Guest? g) => g == null ? "" : $"{g.FirstName} {g.LastName}".Trim();
        var counts = new BackupCounts(guests.Count, guests.Sum(g => g.TotalMembers), shagun.Count,
            shagun.Sum(s => s.CashAmount), ceremonies.Count(e => e.IsActive), photos.Count);

        using var book = new XLWorkbook();
        book.Properties.Title = $"{wedding.Name} · Shagun backup";

        // ── Summary ──
        var summary = book.AddWorksheet("Summary");
        summary.Cell(1, 1).Value = wedding.Name;
        summary.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(18).Font.SetFontColor(Maroon);
        summary.Cell(2, 1).Value = $"Backed up on {WeddingClock.Now:d MMM yyyy, h:mm tt} (India time) by Shagun";
        summary.Cell(2, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray);
        var facts = new (string label, object value)[]
        {
            ("Guest families", counts.Families),
            ("People invited", counts.People),
            ("Families arrived", guests.Count(g => g.ArrivedOn != null)),
            ("Invitations sent", guests.Count(g => g.InvitationSentOn != null)),
            ("Shagun entries", counts.ShagunEntries),
            ("Cash received (₹)", counts.Cash),
            ("Gifts received", shagun.Count(s => !string.IsNullOrWhiteSpace(s.Gifts))),
            ("Ceremonies", counts.Ceremonies),
            ("Photos", counts.Photos),
        };
        for (var i = 0; i < facts.Length; i++)
        {
            summary.Cell(4 + i, 1).Value = facts[i].label;
            summary.Cell(4 + i, 2).Value = XLCellValue.FromObject(facts[i].value);
            summary.Cell(4 + i, 1).Style.Font.SetBold();
        }
        summary.Cell(9, 2).Style.NumberFormat.Format = "₹#,##,##0";
        summary.Columns().AdjustToContents();

        // ── Sheets ──
        Sheet(book, "Guests",
            ["Name", "Mobile", "Relation", "People", "Ceremony", "Invited by", "Joined by QR", "Invitation sent",
                "Arrived", "Active", "Address", "City", "State", "PIN", "Added on",
                "Name in Hindi"],
            guests.Select(g => new object?[]
            {
                Name(g), g.MobileNumber, g.Relation, g.TotalMembers, titles.GetValueOrDefault(g.EventId, ""),
                Name(g.InvitedBy), g.SelfRegistered ? "Yes" : "", Local(g.InvitationSentOn), Local(g.ArrivedOn),
                g.IsActive ? "Yes" : "No", g.Address?.AddressLine1, g.Address?.City, g.Address?.State,
                g.Address?.PinCode, Local(g.CreatedOn), g.NameHi,
            }));

        Sheet(book, "Shagun & gifts",
            ["Guest", "Mobile", "Cash (₹)", "Gifts", "Notes", "Received on", "Given by", "Relation", "Ceremony", "Gifts in Hindi"],
            shagun.Select(s => new object?[]
            {
                Name(s.Guest), s.Guest?.MobileNumber, s.CashAmount, s.Gifts, s.Notes, Local(s.CreatedOn),
                s.GuestMember?.Name ?? Name(s.Guest), s.GuestMember == null ? "Main guest" : s.GuestMember.Relation.ToString(),
                titles.GetValueOrDefault(s.ReceiptEventId, ""), s.GiftsHi,
            }),
            sheet => sheet.Column(3).Style.NumberFormat.Format = "₹#,##,##0");

        Sheet(book, "Ceremonies",
            ["Ceremony", "Date", "Start time", "Venue", "Map link", "Details", "Shown to guests",
                "Name in Hindi", "Venue in Hindi", "Details in Hindi"],
            ceremonies.Select(e => new object?[]
            {
                e.Title, e.Date.Date, e.StartTime?.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture),
                e.Location, e.MapUrl, e.Description, e.IsActive ? "Yes" : "No",
                e.TitleHi, e.LocationHi, e.DescriptionHi,
            }),
            sheet => sheet.Column(2).Style.NumberFormat.Format = "d mmm yyyy");

        Sheet(book, "Messages",
            ["Guest", "Kind", "Title", "Message", "Sent on", "Delivered on WhatsApp"],
            messages.Select(n => new object?[]
            {
                Name(n.Guest), n.Kind == Byohar.Domain.Entities.Notifications.NotificationKind.ShagunThanks ? "Thank-you" : "Ceremony reminder", n.Title, n.Body, Local(n.CreatedOn), Local(n.DeliveredOn),
            }));

        Sheet(book, "Photos",
            ["Album", "Caption", "Added by", "Added on", "In Google Drive"],
            photos.Select(p => new object?[]
            {
                p.Album switch
                {
                    GalleryAlbum.PreWedding => "Pre-wedding",
                    GalleryAlbum.PostWedding => "Post-wedding",
                    _ => "Wedding",
                },
                p.Caption, p.UploaderName, Local(p.CreatedOn),
                copies.TryGetValue(p.Id, out var fileId) ? $"https://drive.google.com/file/d/{fileId}/view" : "",
            }));

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        var safeName = string.Concat(wedding.Name.Split(Path.GetInvalidFileNameChars())).Trim();
        var fileName = $"Shagun backup - {safeName} - {WeddingClock.Now:yyyy-MM-dd HH.mm}.xlsx";
        return new BackupFile(stream.ToArray(), fileName, counts);
    }

    private static void Sheet(XLWorkbook book, string name, string[] headers, IEnumerable<object?[]> rows,
        Action<IXLWorksheet>? format = null)
    {
        var sheet = book.AddWorksheet(name);
        for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];
        var header = sheet.Range(1, 1, 1, headers.Length);
        header.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Maroon);

        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var cell = sheet.Cell(r, c + 1);
                switch (row[c])
                {
                    case null: break;
                    case DateTime d:
                        cell.Value = d;
                        if (cell.Style.NumberFormat.Format is null or "") cell.Style.NumberFormat.Format = "d mmm yyyy, h:mm AM/PM";
                        break;
                    // Mobiles stay text, so Excel doesn't turn them into 9.88E+09.
                    case string s: cell.SetValue(s); break;
                    default: cell.Value = XLCellValue.FromObject(row[c]); break;
                }
            }
            if (r % 2 == 1) sheet.Range(r, 1, r, headers.Length).Style.Fill.SetBackgroundColor(Cream);
            r++;
        }
        format?.Invoke(sheet);
        sheet.SheetView.FreezeRows(1);
        if (r > 2) sheet.Range(1, 1, r - 1, headers.Length).SetAutoFilter();
        sheet.Columns().AdjustToContents(1, Math.Min(r, 200), 8, 60);
    }
}
