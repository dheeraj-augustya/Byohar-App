namespace Byohar.Application.Interfaces.Messaging;

/// <summary>Which approved WhatsApp message template to use (set up in Meta's WhatsApp Manager).</summary>
public enum WhatsAppTemplateKind
{
    /// <summary>Body: {{1}} guest name, {{2}} wedding, {{3}} ceremony, {{4}} date, {{5}} venue, {{6}} invitation link.</summary>
    Invitation,

    /// <summary>Body: {{1}} guest first name, {{2}} message, {{3}} card link.</summary>
    Reminder,

    /// <summary>Body: {{1}} guest first name, {{2}} message, {{3}} card link.</summary>
    ThankYou,
}

/// <param name="Hindi">Use the Hindi version of the template, when the server has one.</param>
public sealed record WhatsAppTemplateMessage(string To, WhatsAppTemplateKind Kind, IReadOnlyList<string> Parameters,
    bool Hindi = false);

public sealed record WhatsAppSendResult(bool Sent, string? Error = null, bool Uncertain = false)
{
    public static readonly WhatsAppSendResult Ok = new(true);
    public static WhatsAppSendResult Failed(string error) => new(false, error);
}

/// <summary>
/// Sends WhatsApp messages from the business number with no tap from the owner.
/// When the server has no WhatsApp account set up, <see cref="IsConfigured"/> is false and
/// owners send by hand (a wa.me link with the text filled in).
/// </summary>
public interface IWhatsAppSender
{
    bool IsConfigured { get; }

    Task<WhatsAppSendResult> SendAsync(WhatsAppTemplateMessage message, CancellationToken ct);
}
