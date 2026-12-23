namespace Byohar.Domain.Entities.Tenant;

/// <summary>How the platform admin has set a feature for a wedding (or for every wedding).</summary>
public enum FeatureAccess
{
    /// <summary>Follows the wedding's plan, like any other wedding.</summary>
    Default = 0,

    /// <summary>Switched on by the admin, even past the plan's end date or limits (a pause still stops it).</summary>
    Allowed = 1,

    /// <summary>Switched off by the admin.</summary>
    Blocked = 2,
}

/// <summary>
/// The admin's setting for one feature. <see cref="TenantId"/> = <see cref="Guid.Empty"/> is the
/// platform-wide setting; a wedding's own setting (anything but Default) wins over it.
/// </summary>
public class TenantFeatureSetting
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }

    /// <summary>One of <see cref="WeddingFeatures"/>.</summary>
    public string Feature { get; set; } = string.Empty;

    public FeatureAccess Access { get; set; }

    /// <summary>The admin's note on why (shown in the admin panel only).</summary>
    public string? Reason { get; set; }

    public string UpdatedBy { get; set; } = string.Empty;
    public DateTime UpdatedOn { get; set; }
}

/// <summary>The features the platform admin can switch on or off. Codes are stored: add, don't rename.</summary>
public static class WeddingFeatures
{
    public const string AddGuests = "guests.add";
    public const string ImportGuests = "guests.import";
    public const string QrJoin = "guests.qr";
    public const string AddCeremonies = "ceremonies.add";
    public const string Gallery = "gallery.upload";
    public const string SendInvitations = "invitations.send";
    public const string AutoMessages = "messages.auto";
    public const string DriveBackup = "backup.drive";
    public const string DownloadBackup = "backup.download";
    public const string ShagunBook = "shagun.book";

    public static readonly string[] All =
    [
        AddGuests, ImportGuests, QrJoin, AddCeremonies, Gallery,
        SendInvitations, AutoMessages, DriveBackup, DownloadBackup, ShagunBook,
    ];

    /// <summary>Platform-wide settings are stored with this wedding id.</summary>
    public static readonly Guid Everyone = Guid.Empty;
}
