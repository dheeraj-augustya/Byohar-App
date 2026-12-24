namespace Byohar.Domain.Entities.HelpDesk;

/// <summary>
/// How customers reach us, and the keys of outside services. One row, changed on the admin's "Help Desk" page.
/// The columns ending in "Secret" are encrypted and never leave the server.
/// </summary>
public class HelpDeskSettings
{
    public const int OnlyId = 1;

    public int Id { get; set; } = OnlyId;

    /// <summary>Ten digits. Null: the app shows no "Need help?" button.</summary>
    public string? WhatsAppNumber { get; set; }

    /// <summary>When somebody answers, e.g. "10 am to 7 pm, Monday to Saturday".</summary>
    public string? HoursEn { get; set; }

    public string? HoursHi { get; set; }

    /// <summary>Google Maps, for the address search. Null: the server's own GoogleMaps:ApiKey setting is used.</summary>
    public string? MapsKeySecret { get; set; }

    // Firebase, for push notifications. The first four are not secret: every phone gets them.
    public string? FirebaseProjectId { get; set; }
    public string? FirebaseAppId { get; set; }
    public string? FirebaseApiKey { get; set; }
    public string? FirebaseSenderId { get; set; }

    /// <summary>The service account that may send messages. Whoever has it can message every phone.</summary>
    public string? FirebaseAccountSecret { get; set; }

    public string? FirebaseAccountEmail { get; set; }

    public DateTime? UpdatedOn { get; set; }
    public string? UpdatedBy { get; set; }
}
