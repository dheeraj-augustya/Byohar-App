using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Api.Services.Addresses;
using Byohar.Application.Extensions;
using Byohar.Domain.Entities.HelpDesk;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.HelpDesk;

/// <summary>What the app shows behind "Need help?". No number: no button.</summary>
public record HelpContact(string? WhatsAppNumber, string? HoursEn, string? HoursHi);

/// <param name="MapsKeyEnd">The last four letters of the key in use, to tell two keys apart.</param>
/// <param name="MapsKeyFromServer">The key comes from the server's settings, not from this page.</param>
/// <param name="Unreadable">A saved key was encrypted with keys this server no longer has. It must be given again.</param>
public record HelpDeskDto(string? WhatsAppNumber, string? HoursEn, string? HoursHi, string? MapsKeyEnd, bool MapsKeyFromServer,
    string? FirebaseProjectId, string? FirebaseAppId, string? FirebaseAccountEmail, bool Unreadable, DateTime? UpdatedOn, string? UpdatedBy);

public record HelpContactInput(string? WhatsAppNumber, string? HoursEn, string? HoursHi);

public record MapsKeyInput(string? Key);

/// <param name="AppFile">The text of google-services.json.</param>
/// <param name="AccountFile">The text of the service account's key file.</param>
public record FirebaseInput(string? AppFile, string? AccountFile);

/// <summary>The admin's "Help Desk" page. Secrets go in and are used here; no method gives one back to a browser.</summary>
public partial class HelpDeskService(ApplicationDbContext db, IDataProtectionProvider protection, IConfiguration config, AddressSearchHealth health)
{
    public const string AppPackage = "com.byohar.shagun";
    private const int MaxHours = 80;

    private readonly IDataProtector _secrets = protection.CreateProtector("Shagun.HelpDesk.Secrets");

    [GeneratedRegex(@"^[6-9]\d{9}$")]
    private static partial Regex IndianMobile();

    [GeneratedRegex(@"^AIza[\w-]{35}$")]
    private static partial Regex GoogleKey();

    private Task<HelpDeskSettings> RowAsync(CancellationToken ct) => db.HelpDesk.AsNoTracking().FirstAsync(ct);

    public async Task<HelpContact> ContactAsync(CancellationToken ct)
    {
        var s = await RowAsync(ct);
        return new HelpContact(s.WhatsAppNumber, s.HoursEn, s.HoursHi);
    }

    public async Task<HelpDeskDto> GetAsync(CancellationToken ct)
    {
        var s = await RowAsync(ct);
        var maps = Open(s.MapsKeySecret) ?? ServerMapsKey;
        return new HelpDeskDto(s.WhatsAppNumber, s.HoursEn, s.HoursHi, maps is { Length: > 8 } ? maps[^4..] : null, s.MapsKeySecret == null && maps != null,
            s.FirebaseProjectId, s.FirebaseAppId, s.FirebaseAccountEmail,
            s.MapsKeySecret != null && Open(s.MapsKeySecret) == null || s.FirebaseAccountSecret != null && Open(s.FirebaseAccountSecret) == null,
            s.UpdatedOn, s.UpdatedBy);
    }

    public async Task<Result<HelpDeskDto>> SaveContactAsync(HelpContactInput input, string admin, CancellationToken ct)
    {
        var digits = new string((input.WhatsAppNumber ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.Length > 10 && (digits.StartsWith("91") || digits.StartsWith('0'))) digits = digits[^10..];
        if (!string.IsNullOrWhiteSpace(input.WhatsAppNumber) && !IndianMobile().IsMatch(digits))
            return Result<HelpDeskDto>.Fail("Enter a 10-digit Indian mobile number for WhatsApp.");
        var (en, hi) = (TextTidy.LineOrNull(input.HoursEn), TextTidy.LineOrNull(input.HoursHi));
        if (en?.Length > MaxHours || hi?.Length > MaxHours) return Result<HelpDeskDto>.Fail($"The help hours can be {MaxHours} letters at most.");
        return await SaveAsync(s => (s.WhatsAppNumber, s.HoursEn, s.HoursHi) = (digits.Length == 0 ? null : digits, en, hi), admin, "Help contact saved.", ct);
    }

    /// <summary>An empty key removes the saved one; the server's own setting is then used again.</summary>
    public async Task<Result<HelpDeskDto>> SaveMapsKeyAsync(MapsKeyInput input, string admin, CancellationToken ct)
    {
        var key = input.Key?.Trim();
        if (!string.IsNullOrEmpty(key) && !GoogleKey().IsMatch(key)) return Result<HelpDeskDto>.Fail("This isn't a Google Maps key. It starts with AIza and has 39 letters.");
        var saved = await SaveAsync(s => s.MapsKeySecret = string.IsNullOrEmpty(key) ? null : _secrets.Protect(key), admin,
            string.IsNullOrEmpty(key) ? "Maps key removed." : "Maps key saved.", ct);
        health.Clear();
        return saved;
    }

    /// <summary>Both files at once, so the app and the server can't end up in two different Firebase projects.</summary>
    public async Task<Result<HelpDeskDto>> SaveFirebaseAsync(FirebaseInput input, string admin, CancellationToken ct)
    {
        if (ReadApp(input.AppFile) is not { } app)
            return Result<HelpDeskDto>.Fail($"The first file isn't a google-services.json with the Android app {AppPackage}.");
        if (ReadAccount(input.AccountFile) is not { } account)
            return Result<HelpDeskDto>.Fail("The second file isn't a service account key. In Firebase: Project settings, Service accounts, Generate new private key.");
        if (app.Project != account.Project)
            return Result<HelpDeskDto>.Fail($"The files are from two different projects: {app.Project} and {account.Project}.");
        return await SaveAsync(s =>
        {
            (s.FirebaseProjectId, s.FirebaseAppId, s.FirebaseApiKey, s.FirebaseSenderId) = (app.Project, app.AppId, app.ApiKey, app.Sender);
            (s.FirebaseAccountEmail, s.FirebaseAccountSecret) = (account.Email, _secrets.Protect(input.AccountFile!));
        }, admin, "Firebase connected.", ct);
    }

    public Task<Result<HelpDeskDto>> RemoveFirebaseAsync(string admin, CancellationToken ct) => SaveAsync(s =>
    {
        s.FirebaseProjectId = s.FirebaseAppId = s.FirebaseApiKey = s.FirebaseSenderId = s.FirebaseAccountEmail = s.FirebaseAccountSecret = null;
    }, admin, "Firebase removed.", ct);

    private async Task<Result<HelpDeskDto>> SaveAsync(Action<HelpDeskSettings> change, string admin, string done, CancellationToken ct)
    {
        var row = await db.HelpDesk.FirstAsync(ct);
        change(row);
        row.UpdatedOn = DateTime.UtcNow;
        row.UpdatedBy = admin;
        await db.SaveChangesAsync(ct);
        return Result<HelpDeskDto>.Success(await GetAsync(ct), done);
    }

    // ───────────── For the server only ─────────────

    private string? ServerMapsKey => config["GoogleMaps:ApiKey"] is { Length: > 0 } key ? key : null;

    internal async Task<string?> MapsKeyAsync(CancellationToken ct) => Open((await RowAsync(ct)).MapsKeySecret) ?? ServerMapsKey;

    internal async Task<(string Project, string Account)?> FirebaseAsync(CancellationToken ct)
    {
        var s = await RowAsync(ct);
        return s.FirebaseProjectId is { } project && Open(s.FirebaseAccountSecret) is { } account ? (project, account) : null;
    }

    private string? Open(string? secret)
    {
        if (secret == null) return null;
        try { return _secrets.Unprotect(secret); }
        catch (CryptographicException) { return null; }
    }

    // ───────────── Google's files ─────────────

    private static (string Project, string AppId, string ApiKey, string Sender)? ReadApp(string? file) => Read(file, root =>
    {
        var project = root.GetProperty("project_info");
        var client = root.GetProperty("client").EnumerateArray().First(c =>
            c.GetProperty("client_info").GetProperty("android_client_info").GetProperty("package_name").GetString() == AppPackage);
        return (Text(project, "project_id"), Text(client.GetProperty("client_info"), "mobilesdk_app_id"),
            Text(client.GetProperty("api_key")[0], "current_key"), Text(project, "project_number"));
    });

    private static (string Project, string Email)? ReadAccount(string? file) => Read(file, root =>
        Text(root, "type") == "service_account" && Text(root, "private_key").Contains("PRIVATE KEY")
            ? (Text(root, "project_id"), Text(root, "client_email")) : throw new FormatException());

    private static T? Read<T>(string? file, Func<JsonElement, T> read) where T : struct
    {
        try
        {
            using var json = JsonDocument.Parse(file ?? "");
            return read(json.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static string Text(JsonElement e, string name) =>
        e.GetProperty(name).GetString() is { Length: > 0 and <= 4000 } text ? text : throw new FormatException();
}
