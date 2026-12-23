namespace Byohar.Domain.Entities.Backup;

public enum BackupStatus
{
    None = 0,
    Succeeded = 1,
    Failed = 2,

    /// <summary>Google refused the saved permission (revoked or expired): the owner must connect again.</summary>
    NeedsReconnect = 3,
}

/// <summary>
/// A wedding's Google Drive, connected by the owner. Only files this app creates are reachable
/// (scope drive.file); the refresh token is encrypted with ASP.NET Core Data Protection.
/// </summary>
public class DriveConnection
{
    /// <summary>One connection per wedding.</summary>
    public Guid TenantId { get; set; }

    public string GoogleEmail { get; set; } = string.Empty;
    public string ProtectedRefreshToken { get; set; } = string.Empty;

    /// <summary>"Shagun – {wedding}" in the owner's Drive, and its "Photos" folder.</summary>
    public string? FolderId { get; set; }
    public string? PhotosFolderId { get; set; }

    /// <summary>Back up every night without being asked.</summary>
    public bool AutoBackup { get; set; } = true;

    /// <summary>The owner pressed "Back up now" (or just connected): the job runs it within a minute.</summary>
    public bool BackupRequested { get; set; }

    public DateTime ConnectedOn { get; set; }
    public Guid ConnectedByUserId { get; set; }

    public DateTime? LastBackupOn { get; set; }
    public BackupStatus LastBackupStatus { get; set; }
    public string? LastBackupError { get; set; }
    public string? LastBackupFileUrl { get; set; }
    public int PhotosCopied { get; set; }
}

/// <summary>A gallery photo already copied to the wedding's Drive (photos are copied once, not every night).</summary>
public class DrivePhotoCopy
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid PhotoId { get; set; }
    public string DriveFileId { get; set; } = string.Empty;
    public DateTime CopiedOn { get; set; }
}
