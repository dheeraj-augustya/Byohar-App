using Byohar.Application.Interfaces.Billing;
using Byohar.Application.Interfaces.Gallery;
using Byohar.Domain.Entities.Backup;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Backup;

/// <summary>What the owner's backup screen shows.</summary>
/// <param name="DriveAvailable">The server has a Google sign-in client (Google:ClientId/ClientSecret).</param>
/// <param name="DriveAllowed">The platform admin hasn't switched Drive backup off for this wedding.</param>
public record BackupOverview(bool DriveAvailable, bool DriveAllowed, bool DownloadAllowed, bool Connected,
    string? GoogleEmail, bool AutoBackup, bool BackupRequested, DateTime? LastBackupOn, BackupStatus LastStatus,
    string? LastError, string? LastFileUrl, string? FolderUrl, int PhotosCopied, int Photos);

public record AutoBackupRequest(bool AutoBackup);

/// <summary>
/// Google Drive backups for a wedding. The owner connects their own Google account once; after
/// that the whole wedding (an Excel workbook, plus every photo) is copied to a "Shagun" folder in
/// their Drive each night and whenever they ask. Only files Shagun created are reachable (drive.file).
/// </summary>
public class DriveBackupService
{
    /// <summary>Workbooks kept in Drive; older ones are deleted (photos are never deleted).</summary>
    public const int KeepBackups = 14;

    /// <summary>Photos copied per run, so one run never takes too long; the rest follow next run.</summary>
    private const int PhotosPerRun = 150;
    private const long MaxPhotoBytes = 5 * 1024 * 1024;

    private readonly ApplicationDbContext _db;
    private readonly GoogleDriveClient _google;
    private readonly WeddingBackupWorkbook _workbook;
    private readonly Byohar.Api.Services.ShagunBook.ShagunBookService _book;
    private readonly IPhotoStorage _photos;
    private readonly IWeddingFeatures _features;
    private readonly IDataProtector _tokens;
    private readonly ITimeLimitedDataProtector _states;
    private readonly ITimeLimitedDataProtector _downloads;
    private readonly ILogger<DriveBackupService> _log;

    public DriveBackupService(ApplicationDbContext db, GoogleDriveClient google, WeddingBackupWorkbook workbook,
        Byohar.Api.Services.ShagunBook.ShagunBookService book, IPhotoStorage photos, IWeddingFeatures features, IDataProtectionProvider protection,
        ILogger<DriveBackupService> log)
    {
        _db = db;
        _google = google;
        _workbook = workbook;
        _book = book;
        _photos = photos;
        _features = features;
        _log = log;
        _tokens = protection.CreateProtector("Shagun.Drive.RefreshToken");
        _states = protection.CreateProtector("Shagun.Drive.ConnectState").ToTimeLimitedDataProtector();
        _downloads = protection.CreateProtector("Shagun.Backup.Download").ToTimeLimitedDataProtector();
    }

    // ───────────── Owner ─────────────

    public async Task<BackupOverview> OverviewAsync(Guid tenantId, CancellationToken ct)
    {
        var connection = await _db.DriveConnections.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == tenantId, ct);
        var photos = await _db.GalleryPhotos.CountAsync(p => p.TenantId == tenantId && !p.IsDeleted, ct);
        return new BackupOverview(
            _google.IsConfigured,
            await _features.BlockedAsync(tenantId, WeddingFeatures.DriveBackup, ct) == null,
            await _features.BlockedAsync(tenantId, WeddingFeatures.DownloadBackup, ct) == null,
            connection != null,
            connection?.GoogleEmail,
            connection?.AutoBackup ?? true,
            connection?.BackupRequested ?? false,
            connection?.LastBackupOn,
            connection?.LastBackupStatus ?? BackupStatus.None,
            connection?.LastBackupError,
            connection?.LastBackupFileUrl,
            connection?.FolderId == null ? null : $"https://drive.google.com/drive/folders/{connection.FolderId}",
            connection?.PhotosCopied ?? 0,
            photos);
    }

    /// <summary>The Google page where the owner allows Shagun to save to their Drive.</summary>
    public async Task<Result<string>> ConnectUrlAsync(Guid tenantId, Guid userId, string redirectUri, CancellationToken ct)
    {
        if (!_google.IsConfigured)
            return Result<string>.Fail("Google Drive backup isn't set up on the server yet. Please contact Shagun support.");
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.DriveBackup, ct) is { } off) return Result<string>.Fail(off);

        // The state ties Google's answer to this wedding and owner, and expires with the sign-in.
        var state = _states.Protect($"{tenantId:N}|{userId:N}", TimeSpan.FromMinutes(20));
        return Url(_google.AuthorizeUrl(redirectUri, state));
    }

    private static Result<string> Url(string url) => new() { Succeeded = true, Data = url };

    /// <summary>Google sent the owner back. Returns the wedding's name, or why it failed.</summary>
    public async Task<(bool ok, string message)> CompleteConnectAsync(string? state, string? code, string? error,
        string redirectUri, CancellationToken ct)
    {
        Guid tenantId, userId;
        try
        {
            var parts = _states.Unprotect(state ?? "").Split('|');
            tenantId = Guid.ParseExact(parts[0], "N");
            userId = Guid.ParseExact(parts[1], "N");
        }
        catch (Exception)
        {
            return (false, "This link has expired. Go back to the Shagun app and press Connect Google Drive again.");
        }
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
            return (false, "Google Drive wasn't connected, because access wasn't allowed. You can try again from the Shagun app.");
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.DriveBackup, ct) is { } off) return (false, off);

        GoogleTokens tokens;
        try
        {
            tokens = await _google.ExchangeCodeAsync(code, redirectUri, ct);
        }
        catch (DriveAccessRevokedException)
        {
            return (false, "Please tick \"See, edit, create and delete only the specific Google Drive files you use with this app\" on Google's page, then try again.");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Google Drive connect failed for wedding {TenantId}", tenantId);
            return (false, "Google didn't complete the connection. Please try again in a minute.");
        }

        var connection = await _db.DriveConnections.FirstOrDefaultAsync(c => c.TenantId == tenantId, ct);
        if (connection == null)
        {
            connection = new DriveConnection { TenantId = tenantId };
            _db.DriveConnections.Add(connection);
        }
        else if (!string.Equals(connection.GoogleEmail, tokens.Email, StringComparison.OrdinalIgnoreCase))
        {
            // Another Google account: its Drive has none of our folders or photos.
            connection.FolderId = null;
            connection.PhotosFolderId = null;
            connection.PhotosCopied = 0;
            _db.DrivePhotoCopies.RemoveRange(_db.DrivePhotoCopies.Where(c => c.TenantId == tenantId));
        }
        connection.GoogleEmail = tokens.Email;
        connection.ProtectedRefreshToken = _tokens.Protect(tokens.RefreshToken!);
        connection.ConnectedOn = DateTime.UtcNow;
        connection.ConnectedByUserId = userId;
        connection.BackupRequested = true; // first backup straight away
        connection.LastBackupError = null;
        if (connection.LastBackupStatus == BackupStatus.NeedsReconnect) connection.LastBackupStatus = BackupStatus.None;
        await _db.SaveChangesAsync(ct);

        var name = await _db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).FirstOrDefaultAsync(ct);
        return (true, name ?? "your wedding");
    }

    public async Task<Result<BackupOverview>> RequestBackupAsync(Guid tenantId, CancellationToken ct)
    {
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.DriveBackup, ct) is { } off)
            return Result<BackupOverview>.Fail(off);
        var connection = await _db.DriveConnections.FirstOrDefaultAsync(c => c.TenantId == tenantId, ct);
        if (connection == null) return Result<BackupOverview>.Fail("Connect Google Drive first.");
        connection.BackupRequested = true;
        await _db.SaveChangesAsync(ct);
        return Result<BackupOverview>.Success(await OverviewAsync(tenantId, ct),
            "Backup started. It will be in your Google Drive in a minute or two.");
    }

    public async Task<Result<BackupOverview>> SetAutoBackupAsync(Guid tenantId, bool autoBackup, CancellationToken ct)
    {
        var connection = await _db.DriveConnections.FirstOrDefaultAsync(c => c.TenantId == tenantId, ct);
        if (connection == null) return Result<BackupOverview>.Fail("Connect Google Drive first.");
        connection.AutoBackup = autoBackup;
        await _db.SaveChangesAsync(ct);
        return Result<BackupOverview>.Success(await OverviewAsync(tenantId, ct),
            autoBackup ? "Nightly backup is on." : "Nightly backup is off.");
    }

    /// <summary>Removes Shagun's access at Google. Files already in Drive stay there.</summary>
    public async Task<Result<BackupOverview>> DisconnectAsync(Guid tenantId, CancellationToken ct)
    {
        var connection = await _db.DriveConnections.FirstOrDefaultAsync(c => c.TenantId == tenantId, ct);
        if (connection != null)
        {
            if (TryUnprotect(connection.ProtectedRefreshToken) is { } token) await _google.RevokeAsync(token, ct);
            _db.DrivePhotoCopies.RemoveRange(_db.DrivePhotoCopies.Where(c => c.TenantId == tenantId));
            _db.DriveConnections.Remove(connection);
            await _db.SaveChangesAsync(ct);
        }
        return Result<BackupOverview>.Success(await OverviewAsync(tenantId, ct),
            "Google Drive disconnected. Backups already in your Drive stay there.");
    }

    /// <summary>The wedding's saved Google permission, or null when Drive isn't connected.</summary>
    public async Task<string?> SavedPermissionAsync(Guid tenantId, CancellationToken ct)
    {
        var saved = await _db.DriveConnections.AsNoTracking().Where(c => c.TenantId == tenantId)
            .Select(c => c.ProtectedRefreshToken).FirstOrDefaultAsync(ct);
        return saved == null ? null : TryUnprotect(saved);
    }

    /// <summary>Asks Google to cancel a permission. Never throws: the account behind it is already gone.</summary>
    public async Task CancelPermissionAsync(string permission)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _google.RevokeAsync(permission, limit.Token);
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "Could not cancel the Google permission of a deleted wedding");
        }
    }

    /// <summary>A short-lived link that downloads the workbook (the app opens it in the browser).</summary>
    public async Task<Result<string>> DownloadLinkAsync(Guid tenantId, string apiBase, CancellationToken ct)
    {
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.DownloadBackup, ct) is { } off)
            return Result<string>.Fail(off);
        var token = _downloads.Protect(tenantId.ToString("N"), TimeSpan.FromMinutes(5));
        return Url($"{apiBase}/api/Backup/file?token={Uri.EscapeDataString(token)}");
    }

    public async Task<BackupFile?> DownloadAsync(string? token, CancellationToken ct)
    {
        Guid tenantId;
        try
        {
            tenantId = Guid.ParseExact(_downloads.Unprotect(token ?? ""), "N");
        }
        catch (Exception)
        {
            return null;
        }
        if (await _features.BlockedAsync(tenantId, WeddingFeatures.DownloadBackup, ct) != null) return null;
        return await _workbook.BuildAsync(tenantId, ct);
    }

    // ───────────── The backup itself (background job) ─────────────

    /// <summary>
    /// Saves a fresh workbook to the wedding's Drive folder, removes old workbooks and copies new
    /// photos. Records how it went; never throws for Google problems.
    /// </summary>
    public async Task RunAsync(Guid tenantId, CancellationToken ct)
    {
        var connection = await _db.DriveConnections.FirstOrDefaultAsync(c => c.TenantId == tenantId, ct);
        if (connection == null) return;
        connection.BackupRequested = false;

        try
        {
            var refresh = TryUnprotect(connection.ProtectedRefreshToken)
                          ?? throw new DriveAccessRevokedException("The saved permission can't be read.");
            var access = await _google.AccessTokenAsync(refresh, ct);
            var weddingName = await _db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).FirstAsync(ct);

            connection.FolderId = await _google.EnsureFolderAsync(access, connection.FolderId,
                $"Shagun – {weddingName}", null, ct);
            connection.PhotosFolderId = await _google.EnsureFolderAsync(access, connection.PhotosFolderId,
                "Photos", connection.FolderId, ct);

            var file = await _workbook.BuildAsync(tenantId, ct)
                       ?? throw new InvalidOperationException("Wedding not found.");
            using (var stream = new MemoryStream(file.Bytes))
            {
                var uploaded = await _google.UploadAsync(access, connection.FolderId, file.FileName,
                    WeddingBackupWorkbook.ContentType, stream, ct);
                connection.LastBackupFileUrl = uploaded.WebViewLink;
            }

            var old = (await _google.ListFilesAsync(access, connection.FolderId, ct))
                .Where(f => f.Name.StartsWith("Shagun backup", StringComparison.Ordinal))
                .Skip(KeepBackups);
            foreach (var f in old) await _google.DeleteAsync(access, f.Id, ct);

            await SaveBookAsync(connection, access, ct);
            var (skipped, remaining) = await CopyPhotosAsync(connection, access, ct);
            connection.BackupRequested = remaining > 0;
            if (remaining + skipped > 0)
            {
                connection.LastBackupStatus = BackupStatus.Failed;
                connection.LastBackupError = $"Incomplete backup: {remaining} pending, {skipped} missing or oversized.";
            }
            else
            {
                connection.LastBackupOn = DateTime.UtcNow;
                connection.LastBackupStatus = BackupStatus.Succeeded;
                connection.LastBackupError = null;
            }
        }
        catch (DriveAccessRevokedException ex)
        {
            _log.LogInformation("Drive access gone for wedding {TenantId}: {Reason}", tenantId, ex.Message);
            connection.LastBackupStatus = BackupStatus.NeedsReconnect;
            connection.LastBackupError = "Shagun can no longer reach this Google Drive. Connect it again.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Drive backup failed for wedding {TenantId}", tenantId);
            connection.LastBackupStatus = BackupStatus.Failed;
            connection.LastBackupError = ex is HttpRequestException ? ex.Message : "The backup didn't finish. It will try again.";
        }
        await _db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>Replaces the Shagun book in Drive with today's (one file, opened and printed from Drive).</summary>
    private async Task SaveBookAsync(DriveConnection connection, string access, CancellationToken ct)
    {
        var book = await _book.ForBackupAsync(connection.TenantId, ct);
        if (book is not { } b) return;
        using (var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(b.Html)))
            await _google.UploadAsync(access, connection.FolderId!, b.FileName, "text/html", stream, ct);
        var older = (await _google.ListFilesAsync(access, connection.FolderId!, ct))
            .Where(f => f.Name.StartsWith("Shagun Book - ", StringComparison.Ordinal))
            .Skip(1);
        foreach (var f in older) await _google.DeleteAsync(access, f.Id, ct);
    }

    private async Task<(int Skipped, int Remaining)> CopyPhotosAsync(DriveConnection connection, string access, CancellationToken ct)
    {
        var tenantId = connection.TenantId;
        var copied = _db.DrivePhotoCopies.Where(c => c.TenantId == tenantId).Select(c => c.PhotoId);
        var pending = await _db.GalleryPhotos.AsNoTracking()
            .Where(p => p.TenantId == tenantId && !p.IsDeleted && !copied.Contains(p.Id))
            .OrderBy(p => p.CreatedOn).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.FileName, p.CreatedOn })
            .ToListAsync(ct);

        int skipped = 0, uploaded = 0;
        foreach (var photo in pending)
        {
            ct.ThrowIfCancellationRequested();
            if (uploaded == PhotosPerRun) break;
            await using var stream = _photos.Open(tenantId, photo.FileName);
            if (stream == null || (stream.CanSeek && stream.Length > MaxPhotoBytes))
            {
                skipped++;
                continue;
            }
            var name = $"{photo.CreatedOn.AddMinutes(330):yyyy-MM-dd HH.mm.ss} {photo.Id.ToString()[..8]}.jpg";
            var file = await _google.UploadAsync(access, connection.PhotosFolderId!, name, "image/jpeg", stream, ct);
            _db.DrivePhotoCopies.Add(new DrivePhotoCopy
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                PhotoId = photo.Id,
                DriveFileId = file.Id,
                CopiedOn = DateTime.UtcNow,
            });
            connection.PhotosCopied++;
            uploaded++;
        }
        return (skipped, pending.Count - uploaded - skipped);
    }

    private string? TryUnprotect(string protectedText)
    {
        try
        {
            return _tokens.Unprotect(protectedText);
        }
        catch (Exception)
        {
            return null; // keys changed (e.g. a new server without persisted keys): the owner reconnects
        }
    }
}
