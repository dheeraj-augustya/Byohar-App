using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Byohar.Api.Services.Billing;
using Byohar.Application.Extensions;
using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Billing;
using Byohar.Domain.Entities.Addresses;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Guests;

/// <summary>One family from an uploaded list, as the owner will see it (and send back to import).</summary>
public record ImportRow(int Line, string FirstName, string LastName, string? Mobile, string? Relation, int People,
    string? Ceremony, string? AddressLine1, string? City, string? State, string? PinCode, string? NameHi = null);

/// <summary>
/// A checked row. Status: ready | warning (will be added, with a note) | duplicate (already a guest) | error.
/// Problems are codes the app turns into words: name_missing, name_too_long, mobile_invalid,
/// mobile_exists, mobile_repeated, name_exists, people_invalid, ceremony_unknown, pin_invalid.
/// </summary>
public record CheckedRow(ImportRow Row, Guid EventId, string EventTitle, string Status, List<string> Problems);

public record ImportPreview(List<CheckedRow> Rows, List<string> Columns, int Ready, int Warnings, int Duplicates,
    int Errors, string? LimitMessage);

/// <param name="SendInvitations">False (the default): the families are added quietly and the owner
/// sends invitations when they choose. True: they're invited like any new guest.</param>
public record ImportRequest(Guid DefaultEventId, List<ImportRow> Rows, bool IncludeDuplicates = false,
    bool SendInvitations = false);

public record ImportResult(int Added, int People, int Skipped);

/// <summary>
/// Adds many guest families at once from a CSV or Excel (.xlsx) file. The upload is only read and
/// checked (nothing is saved); the owner reviews it, then sends the rows back to be added.
/// Every row is checked again on import, so nothing from the app is trusted.
/// </summary>
public class GuestImportService
{
    public const int MaxRows = 2000;
    public const long MaxFileBytes = 5 * 1024 * 1024;

    private readonly ApplicationDbContext _db;
    private readonly BillingService _billing;
    private readonly IWeddingFeatures _features;

    public GuestImportService(ApplicationDbContext db, BillingService billing, IWeddingFeatures features)
    {
        _db = db;
        _billing = billing;
        _features = features;
    }

    // ───────────── Reading the file ─────────────

    /// <summary>Column names people actually use (English, Hinglish, Hindi), lower-case letters only.</summary>
    private static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["name"] = ["name", "guestname", "fullname", "guest", "familyname", "naam", "नाम", "मेहमान"],
        ["namehi"] = ["nameinhindi", "hindiname", "namehindi", "हिंदीनाम", "हिन्दीनाम", "नामहिंदी", "नामहिन्दी"],
        ["first"] = ["firstname", "first", "givenname"],
        ["last"] = ["lastname", "last", "surname"],
        ["mobile"] = ["mobile", "mobileno", "mobilenumber", "phone", "phoneno", "phonenumber", "whatsapp",
            "whatsappnumber", "contact", "contactnumber", "number", "cell", "मोबाइल", "फोन", "फ़ोन"],
        ["relation"] = ["relation", "relationship", "rishta", "relative", "side", "रिश्ता"],
        ["people"] = ["people", "members", "totalmembers", "familymembers", "persons", "count", "pax", "guests",
            "noofpeople", "numberofpeople", "log", "sadasya", "kitnelog", "लोग", "सदस्य"],
        ["ceremony"] = ["ceremony", "event", "function", "occasion", "samaroh", "rasm", "समारोह", "रस्म"],
        ["address"] = ["address", "addressline1", "address1", "street", "house", "pata", "पता"],
        ["city"] = ["city", "town", "village", "district", "shahar", "sheher", "gaon", "gaanv", "शहर", "गांव", "गाँव"],
        ["state"] = ["state", "rajya", "राज्य"],
        ["pin"] = ["pin", "pincode", "pinno", "zip", "zipcode", "postalcode", "postcode", "पिन"],
    };

    private static string Key(string header) =>
        new string(header.Trim().ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) is
            UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark).ToArray());

    /// <summary>Reads the file into rows of header → text. Fails with a message the owner can act on.</summary>
    public static Result<(List<string> headers, List<string[]> rows)> Read(Stream file, string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        try
        {
            var table = extension switch
            {
                ".csv" or ".txt" => ReadCsv(file),
                ".xlsx" => ReadExcel(file),
                ".xls" => null,
                _ => null,
            };
            if (table == null)
                return Result<(List<string>, List<string[]>)>.Fail(
                    "Upload a CSV or Excel (.xlsx) file. In Excel, use File → Save As → Excel Workbook (.xlsx).");
            if (table.Count == 0)
                return Result<(List<string>, List<string[]>)>.Fail("The file is empty.");

            var headers = table[0].Select(h => h.Trim()).ToList();
            var rows = table.Skip(1).ToList();
            if (!rows.Any(r => r.Any(c => !string.IsNullOrWhiteSpace(c))))
                return Result<(List<string>, List<string[]>)>.Fail("The file has column names but no guests under them.");
            if (rows.Count(r => r.Any(c => !string.IsNullOrWhiteSpace(c))) > MaxRows)
                return Result<(List<string>, List<string[]>)>.Fail(
                    $"The file has {rows.Count} rows. Upload at most {MaxRows} at a time.");
            return Result<(List<string>, List<string[]>)>.Success((headers, rows));
        }
        catch (Exception)
        {
            return Result<(List<string>, List<string[]>)>.Fail(
                "We couldn't read this file. Check it opens in Excel, then save it as CSV or .xlsx and try again.");
        }
    }

    private static List<string[]> ReadExcel(Stream file)
    {
        using var workbook = new XLWorkbook(file);
        var sheet = workbook.Worksheets.First();
        var used = sheet.RangeUsed();
        if (used == null) return [];
        var columns = used.ColumnCount();
        return used.Rows().Select(row => Enumerable.Range(1, columns).Select(i =>
        {
            var cell = row.Cell(i);
            // Long numbers (mobiles) are stored as numbers: write them out in full, not as 9.87E+09.
            return cell.DataType == XLDataType.Number
                ? cell.GetDouble().ToString("0.##########", CultureInfo.InvariantCulture)
                : cell.GetFormattedString();
        }).ToArray()).ToList();
    }

    private static List<string[]> ReadCsv(Stream file)
    {
        using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        var firstLine = text.Split('\n', 2)[0];
        // Excel in many regions saves with ; and some tools with tabs.
        var delimiter = new[] { ',', ';', '\t' }.OrderByDescending(d => firstLine.Count(c => c == d)).First();

        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == delimiter) { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Clear();
                rows.Add(row.ToArray());
                row = [];
            }
            else field.Append(c);
        }
        if (quoted) throw new FormatException("Unclosed CSV field.");
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }
        return rows;
    }

    /// <summary>Turns raw rows into families, using whichever known columns the file has.</summary>
    public static Result<(List<ImportRow> rows, List<string> columns)> ToRows(List<string> headers, List<string[]> rows)
    {
        var index = new Dictionary<string, int>();
        for (var i = 0; i < headers.Count; i++)
        {
            var key = Key(headers[i]);
            var field = Aliases.FirstOrDefault(a => a.Value.Contains(key)).Key;
            if (field != null && !index.ContainsKey(field)) index[field] = i;
        }
        if (!index.ContainsKey("name") && !index.ContainsKey("first"))
            return Result<(List<ImportRow>, List<string>)>.Fail(
                "We couldn't find a Name column. Put the column names in the first row, for example: Name, Mobile, Relation, People, Ceremony, City.");

        string? Cell(string[] row, string field) =>
            index.TryGetValue(field, out var i) && i < row.Length && !string.IsNullOrWhiteSpace(row[i])
                ? Regex.Replace(row[i].Trim(), @"\s+", " ")
                : null;

        var list = rows.Select((row, n) => (row, n))
            .Where(item => item.row.Any(c => !string.IsNullOrWhiteSpace(c)))
            .Select(item =>
        {
            var (row, n) = item;
            string first, last;
            if (index.ContainsKey("first"))
            {
                first = Cell(row, "first") ?? "";
                last = Cell(row, "last") ?? "";
            }
            else
            {
                var name = Cell(row, "name") ?? "";
                var space = name.IndexOf(' ');
                first = space < 0 ? name : name[..space];
                last = space < 0 ? "" : name[(space + 1)..];
            }
            var peopleText = Cell(row, "people");
            var people = int.TryParse(peopleText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p
                : decimal.TryParse(peopleText, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                  && d is >= 1 and <= 50 && d == decimal.Truncate(d) ? (int)d
                : peopleText == null ? 1 : 0;
            return new ImportRow(n + 2, first, last, Cell(row, "mobile"), Cell(row, "relation"), people,
                Cell(row, "ceremony"), Cell(row, "address"), Cell(row, "city"), Cell(row, "state"), Cell(row, "pin"),
                Cell(row, "namehi"));
        }).ToList();

        var found = index.OrderBy(x => x.Value).Select(x => x.Key).ToList();
        return Result<(List<ImportRow>, List<string>)>.Success((list, found));
    }

    // ───────────── Checking ─────────────

    /// <summary>10 digits for an Indian mobile, else +country digits. Null when it isn't a phone number.</summary>
    public static string? NormalizeMobile(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var plus = raw.TrimStart().StartsWith('+');
        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        // +91 98765 43210, 91 98765 43210 and 098765 43210 are all the same Indian mobile.
        if (plus && !digits.StartsWith("91", StringComparison.Ordinal))
            return digits.Length is >= 8 and <= 15 && digits[0] != '0' ? "+" + digits : null;
        if (plus && digits.Length != 12) return null;
        if (digits.Length == 12 && digits.StartsWith("91")) digits = digits[2..];
        else if (digits.Length == 11 && digits.StartsWith('0')) digits = digits[1..];
        if (digits.Length == 10) return digits[0] >= '6' ? digits : null;
        return null;
    }

    private static string NameKey(string first, string last) =>
        Regex.Replace($"{first} {last}".Trim().ToLowerInvariant(), @"\s+", " ");

    private record Context(Dictionary<string, (Guid id, string title)> EventsByTitle, (Guid id, string title) Default,
        HashSet<string> Mobiles, HashSet<string> Names);

    private async Task<Result<Context>> LoadContext(Guid tenantId, Guid defaultEventId, CancellationToken ct)
    {
        var events = await _db.Set<Event>().AsNoTracking()
            // Hidden ceremonies count too: the owner can add guests to them by hand as well.
            .Where(e => EF.Property<Guid>(e, "TenantId") == tenantId)
            .Select(e => new { e.Id, e.Title })
            .ToListAsync(ct);
        var chosen = events.FirstOrDefault(e => e.Id == defaultEventId);
        if (chosen == null) return Result<Context>.Fail("Choose the ceremony these guests are invited to.");

        var existing = await _db.Guests.AsNoTracking()
            .Where(g => g.TenantId == tenantId && !g.IsDeleted)
            .Select(g => new { g.FirstName, g.LastName, g.MobileNumber })
            .ToListAsync(ct);
        return Result<Context>.Success(new Context(
            events.GroupBy(e => e.Title.Trim().ToLowerInvariant())
                .ToDictionary(g => g.Key, g => (g.First().Id, g.First().Title)),
            (chosen.Id, chosen.Title),
            existing.Select(g => NormalizeMobile(g.MobileNumber)).OfType<string>().ToHashSet(),
            existing.Select(g => NameKey(g.FirstName, g.LastName)).ToHashSet()));
    }

    private static List<CheckedRow> Check(List<ImportRow> rows, Context context)
    {
        var seenMobiles = new HashSet<string>();
        var result = new List<CheckedRow>(rows.Count);
        foreach (var raw in rows)
        {
            var problems = new List<string>();
            var errors = false;
            var duplicate = false;

            var first = TextTidy.Line(raw.FirstName);
            var last = TextTidy.Line(raw.LastName);
            if (first.Length == 0) { problems.Add("name_missing"); errors = true; }
            if (first.Length > 100 || last.Length > 100) { problems.Add("name_too_long"); errors = true; }

            string? mobile = null;
            if (!string.IsNullOrWhiteSpace(raw.Mobile))
            {
                mobile = NormalizeMobile(raw.Mobile);
                if (mobile == null) { problems.Add("mobile_invalid"); errors = true; }
                else if (context.Mobiles.Contains(mobile)) { problems.Add("mobile_exists"); duplicate = true; }
                else if (!seenMobiles.Add(mobile)) { problems.Add("mobile_repeated"); duplicate = true; }
            }
            else if (first.Length > 0 && context.Names.Contains(NameKey(first, last)))
            {
                problems.Add("name_exists");
                duplicate = true;
            }

            var people = raw.People;
            if (people is < 1 or > 50) { problems.Add("people_invalid"); errors = true; }

            var ceremony = context.Default;
            if (!string.IsNullOrWhiteSpace(raw.Ceremony))
            {
                if (context.EventsByTitle.TryGetValue(raw.Ceremony.Trim().ToLowerInvariant(), out var match)) ceremony = match;
                else problems.Add("ceremony_unknown");
            }

            var pin = raw.PinCode?.Trim();
            if (pin != null && !Regex.IsMatch(pin, @"^\d{6}$")) { problems.Add("pin_invalid"); pin = null; }

            var row = raw with
            {
                FirstName = first,
                LastName = last,
                Mobile = mobile ?? raw.Mobile?.Trim(),
                Relation = Clip(raw.Relation, 50),
                People = people,
                AddressLine1 = Clip(raw.AddressLine1, 250),
                City = Clip(raw.City, 100),
                State = Clip(raw.State, 100),
                PinCode = pin,
                NameHi = Clip(raw.NameHi, 200),
            };
            var status = errors ? "error" : duplicate ? "duplicate" : problems.Count > 0 ? "warning" : "ready";
            result.Add(new CheckedRow(row, ceremony.id, ceremony.title, status, problems));
        }
        return result;
    }

    private static string? Clip(string? text, int max)
    {
        var t = TextTidy.LineOrNull(text);
        return t == null ? null : t.Length <= max ? t : t[..max];
    }

    // ───────────── Owner actions ─────────────

    private async Task<string?> Switches(Guid tenantId, CancellationToken ct) =>
        await _features.BlockedAsync(tenantId, WeddingFeatures.ImportGuests, ct)
        ?? await _features.BlockedAsync(tenantId, WeddingFeatures.AddGuests, ct);

    /// <summary>Reads and checks the file. Nothing is saved.</summary>
    public async Task<Result<ImportPreview>> PreviewAsync(Guid tenantId, Stream file, string fileName, Guid defaultEventId,
        CancellationToken ct)
    {
        if (await Switches(tenantId, ct) is { } off) return Result<ImportPreview>.Fail(off);

        var read = Read(file, fileName);
        if (!read.Succeeded) return Result<ImportPreview>.Fail(read.Messages);
        var parsed = ToRows(read.Data.headers, read.Data.rows);
        if (!parsed.Succeeded) return Result<ImportPreview>.Fail(parsed.Messages);
        var context = await LoadContext(tenantId, defaultEventId, ct);
        if (!context.Succeeded) return Result<ImportPreview>.Fail(context.Messages);

        var rows = Check(parsed.Data.rows, context.Data);
        var adding = rows.Count(r => r.Status is "ready" or "warning");
        return Result<ImportPreview>.Success(new ImportPreview(rows, parsed.Data.columns,
            rows.Count(r => r.Status == "ready"), rows.Count(r => r.Status == "warning"),
            rows.Count(r => r.Status == "duplicate"), rows.Count(r => r.Status == "error"),
            adding == 0 ? null : await _billing.CanAddFamiliesAsync(tenantId, adding, ct)));
    }

    /// <summary>Adds the checked families in one go: all of them, or none if the plan has no room.</summary>
    public async Task<Result<ImportResult>> ImportAsync(Guid tenantId, ImportRequest request, CancellationToken ct)
    {
        if (await Switches(tenantId, ct) is { } off) return Result<ImportResult>.Fail(off);
        await using var capacity = await _db.LockWeddingAsync(tenantId, ct);
        if (request.Rows is not { Count: > 0 }) return Result<ImportResult>.Fail("There are no guests to add.");
        if (request.Rows.Count > MaxRows) return Result<ImportResult>.Fail($"Add at most {MaxRows} guests at a time.");
        var context = await LoadContext(tenantId, request.DefaultEventId, ct);
        if (!context.Succeeded) return Result<ImportResult>.Fail(context.Messages);

        var rows = Check(request.Rows, context.Data);
        var toAdd = rows.Where(r => r.Status is "ready" or "warning"
                                    || (request.IncludeDuplicates && r.Status == "duplicate")).ToList();
        if (toAdd.Count == 0) return Result<ImportResult>.Fail("None of these guests can be added. Fix the rows marked in red.");
        if (await _billing.CanAddFamiliesAsync(tenantId, toAdd.Count, ct) is { } limit)
            return Result<ImportResult>.Fail(limit);

        var now = DateTime.UtcNow;
        foreach (var r in toAdd)
        {
            var row = r.Row;
            Guid? addressId = null;
            if (row.AddressLine1 != null || row.City != null || row.State != null || row.PinCode != null)
            {
                var address = new Address
                {
                    Id = Guid.NewGuid(),
                    AddressLine1 = row.AddressLine1,
                    City = row.City,
                    State = row.State,
                    PinCode = row.PinCode,
                };
                _db.Addresses.Add(address);
                addressId = address.Id;
            }
            _db.Guests.Add(new Guest
            {
                Id = Guid.NewGuid(),
                EventId = r.EventId,
                FirstName = row.FirstName,
                LastName = row.LastName,
                NameHi = row.NameHi,
                MobileNumber = NormalizeMobile(row.Mobile),
                Relation = row.Relation,
                TotalMembers = row.People,
                AddressId = addressId,
                IsActive = true,
                CardCode = ShortCode.New(12),
                CreatedOn = now,
                InvitationOnHold = !request.SendInvitations,
            });
        }
        await _db.SaveChangesAsync(ct);

        var added = toAdd.Count;
        return Result<ImportResult>.Success(new ImportResult(added, toAdd.Sum(r => r.Row.People), rows.Count - added),
            added == 1 ? "1 family added." : $"{added} families added.");
    }

    /// <summary>An example file for owners to fill in.</summary>
    public static byte[] TemplateCsv() => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(
        "Name,Mobile,Relation,People,Ceremony,City,State,PIN\r\n" +
        "Sunita Devi,9876543210,Aunt,4,Haldi,Patna,Bihar,800001\r\n" +
        "Ramesh Kumar,+91 98765 43211,Friend,2,,Gaya,Bihar,\r\n")).ToArray();
}
