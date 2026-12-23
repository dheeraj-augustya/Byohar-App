using Byohar.Domain.Entities.Invitations;

namespace Byohar.Domain.Entities.Tenant;

public class Tenant
{
    public Guid Id { get; set; }
    public string Name { get; set; }

    /// <summary>Secret code printed in the wedding's QR; lets guests join without logging in.</summary>
    public string? InviteCode { get; set; }

    // ── Subscription ──

    public DateTime CreatedOn { get; set; }

    /// <summary>Current plan; new weddings start on the free trial.</summary>
    public Guid? PlanId { get; set; }

    /// <summary>When the current plan stops (UTC). After this, adding guests, ceremonies and photos stops.</summary>
    public DateTime? PlanEndsOn { get; set; }

    /// <summary>Set by the platform admin (e.g. abuse); works like an ended plan.</summary>
    public bool IsSuspended { get; set; }
    public string? SuspendedReason { get; set; }

    // ── Notification settings ──

    /// <summary>Send guests a reminder on the morning of each ceremony.</summary>
    public bool MorningRemindersEnabled { get; set; } = true;

    /// <summary>Local (India) hour the morning reminder goes out, 5–11.</summary>
    public int ReminderHour { get; set; } = 7;

    /// <summary>Send a thank-you after a shagun is recorded.</summary>
    public bool ThankYouEnabled { get; set; } = true;

    /// <summary>Custom thank-you text; {name} and {wedding} are filled in. Null = default text.</summary>
    public string? ThankYouTemplate { get; set; }

    // ── Invitations ──

    /// <summary>The language of every card and guest link of this wedding.</summary>
    public CardLanguage CardLanguage { get; set; }

    /// <summary>The couple's names on Hindi cards; null = <see cref="Name"/> as typed.</summary>
    public string? NameHi { get; set; }

    /// <summary>The inviting family on Hindi cards; null = <see cref="HostFamily"/> as typed.</summary>
    public string? HostFamilyHi { get; set; }

    /// <summary>The inviting family as printed on cards; null = cards say "The Family".</summary>
    public string? HostFamily { get; set; }

    /// <summary>Who guests can call for help, as printed on cards (a name, a number or both).</summary>
    public string? Contact { get; set; }

    /// <summary>Chosen invitation card design; null = the platform's default design.</summary>
    public Guid? InvitationTemplateId { get; set; }

    /// <summary>
    /// When automatic WhatsApp is set up on the server, newly added guests get their
    /// invitation without the owner pressing anything.
    /// </summary>
    public bool AutoSendInvitations { get; set; } = true;

    /// <summary>The Shagun book design the owner last chose; null = the default book design.</summary>
    public Guid? ShagunBookTemplateId { get; set; }
}