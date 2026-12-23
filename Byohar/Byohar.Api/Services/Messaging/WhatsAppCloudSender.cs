using System.Net.Http.Headers;
using System.Text.Json;
using Byohar.Application.Interfaces.Messaging;
using Microsoft.Extensions.Options;

namespace Byohar.Api.Services.Messaging;

/// <summary>
/// "WhatsApp" settings for the WhatsApp Business Platform (Meta Cloud API). Leave
/// <see cref="PhoneNumberId"/> or <see cref="AccessToken"/> empty to turn automatic sending off;
/// owners then send each message themselves. Put the token in an environment variable
/// (<c>WhatsApp__AccessToken</c>) or user secrets, never in appsettings.json.
/// </summary>
public class WhatsAppOptions
{
    public string BaseUrl { get; set; } = "https://graph.facebook.com";
    public string ApiVersion { get; set; } = "v21.0";
    public string PhoneNumberId { get; set; } = "";
    public string AccessToken { get; set; } = "";

    /// <summary>Language of the approved templates, e.g. "en" or "hi".</summary>
    public string LanguageCode { get; set; } = "en";

    // Names of the message templates approved in WhatsApp Manager (parameters: see WhatsAppTemplateKind).
    public string InvitationTemplate { get; set; } = "wedding_invitation";

    /// <summary>The invitation approved in Hindi (language "hi"), for weddings with Hindi cards. Empty = the one above.</summary>
    public string HindiInvitationTemplate { get; set; } = "";

    public string ReminderTemplate { get; set; } = "ceremony_reminder";
    public string ThankYouTemplate { get; set; } = "shagun_thank_you";
}

/// <summary>
/// Sends approved template messages through the WhatsApp Cloud API. Business-started chats
/// must use a template Meta has approved; free text is only allowed within 24 hours of the
/// guest writing to the business, so everything here goes as a template.
/// </summary>
public class WhatsAppCloudSender : IWhatsAppSender
{
    private readonly HttpClient _http;
    private readonly WhatsAppOptions _options;
    private readonly ILogger<WhatsAppCloudSender> _log;

    public WhatsAppCloudSender(HttpClient http, IOptions<WhatsAppOptions> options, ILogger<WhatsAppCloudSender> log)
    {
        _http = http;
        _options = options.Value;
        _log = log;
        _http.Timeout = TimeSpan.FromSeconds(15);
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.PhoneNumberId) && !string.IsNullOrWhiteSpace(_options.AccessToken);

    public async Task<WhatsAppSendResult> SendAsync(WhatsAppTemplateMessage message, CancellationToken ct)
    {
        if (!IsConfigured) return WhatsAppSendResult.Failed("WhatsApp is not set up on the server");

        var hindi = message is { Hindi: true, Kind: WhatsAppTemplateKind.Invitation }
            && !string.IsNullOrWhiteSpace(_options.HindiInvitationTemplate);
        var body = new
        {
            messaging_product = "whatsapp",
            to = message.To,
            type = "template",
            template = new
            {
                name = hindi ? _options.HindiInvitationTemplate : TemplateName(message.Kind),
                language = new { code = hindi ? "hi" : _options.LanguageCode },
                components = new[]
                {
                    new
                    {
                        type = "body",
                        parameters = message.Parameters
                            .Select(p => new { type = "text", text = string.IsNullOrWhiteSpace(p) ? "-" : p })
                            .ToArray(),
                    },
                },
            },
        };

        var url = $"{_options.BaseUrl.TrimEnd('/')}/{_options.ApiVersion}/{_options.PhoneNumberId}/messages";
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.AccessToken);

        try
        {
            using var response = await _http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return WhatsAppSendResult.Ok;

            var error = await ReadError(response, ct);
            _log.LogWarning("WhatsApp {Kind} message to {To} failed: {Status} {Error}",
                message.Kind, Mask(message.To), (int)response.StatusCode, error);
            return new WhatsAppSendResult(false, error, (int)response.StatusCode is >= 500 or 408);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogWarning(ex, "WhatsApp {Kind} message to {To} could not be sent", message.Kind, Mask(message.To));
            return new WhatsAppSendResult(false, "Delivery unknown. Verify with WhatsApp before retrying.", true);
        }
    }

    private string TemplateName(WhatsAppTemplateKind kind) => kind switch
    {
        WhatsAppTemplateKind.Invitation => _options.InvitationTemplate,
        WhatsAppTemplateKind.Reminder => _options.ReminderTemplate,
        _ => _options.ThankYouTemplate,
    };

    /// <summary>Meta's error text, e.g. "Recipient phone number not in allowed list".</summary>
    private static async Task<string> ReadError(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var text))
                return text.GetString() ?? $"HTTP {(int)response.StatusCode}";
        }
        catch (JsonException)
        {
            // Not JSON: fall through to the status code.
        }
        return $"HTTP {(int)response.StatusCode}";
    }

    /// <summary>Phone numbers stay out of the logs: 91XXXXXX3210.</summary>
    private static string Mask(string to) => to.Length <= 6 ? "***" : to[..2] + new string('X', to.Length - 6) + to[^4..];
}
