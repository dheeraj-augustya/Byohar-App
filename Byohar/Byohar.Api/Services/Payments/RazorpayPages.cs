using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Byohar.Application.Interfaces.Payments;
using Microsoft.Extensions.Options;

namespace Byohar.Api.Services.Payments;

/// <summary>
/// "Razorpay" settings. All three keys come from the Razorpay dashboard. Put the two secrets in environment
/// variables (<c>Razorpay__KeySecret</c>, <c>Razorpay__WebhookSecret</c>) or user secrets, never in appsettings.json.
/// </summary>
public class RazorpayOptions
{
    public string BaseUrl { get; set; } = "https://api.razorpay.com/v1/";
    public string KeyId { get; set; } = "";
    public string KeySecret { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
}

/// <summary>Razorpay Payment Links. The webhook must send the event "payment_link.paid".</summary>
public class RazorpayPages : IPaymentPages
{
    private const string PaidEvent = "payment_link.paid";

    private readonly HttpClient _http;
    private readonly RazorpayOptions _options;
    private readonly ILogger<RazorpayPages> _log;

    public RazorpayPages(HttpClient http, IOptions<RazorpayOptions> options, ILogger<RazorpayPages> log)
    {
        _http = http;
        _options = options.Value;
        _log = log;
        _http.BaseAddress = new Uri(_options.BaseUrl);
        _http.Timeout = TimeSpan.FromSeconds(12);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.KeyId}:{_options.KeySecret}")));
    }

    // The webhook secret isn't needed to sell: PaymentCheckJob also asks Razorpay about every unpaid order.
    public bool IsConfigured => new[] { _options.KeyId, _options.KeySecret }.All(v => !string.IsNullOrWhiteSpace(v));

    public async Task<PaymentPage?> CreateAsync(Guid reference, long amountPaise, string description, string name, string mobile,
        DateTime expiresOn, CancellationToken ct)
    {
        var (link, _) = await SendAsync(HttpMethod.Post, "payment_links", new
        {
            amount = amountPaise,
            currency = "INR",
            accept_partial = false,
            reference_id = reference.ToString("N"),
            description,
            customer = new { name, contact = "+91" + mobile },
            notify = new { sms = false, email = false },
            reminder_enable = false,
            expire_by = new DateTimeOffset(expiresOn, TimeSpan.Zero).ToUnixTimeSeconds(),
        }, ct);
        return link is { } l && Text(l, "id") is { } id && Text(l, "short_url") is { } url ? new PaymentPage(id, url) : null;
    }

    public async Task<PaymentPageState?> StateAsync(string pageId, CancellationToken ct)
    {
        var (link, unknown) = await SendAsync(HttpMethod.Get, "payment_links/" + Uri.EscapeDataString(pageId), null, ct);
        if (unknown) return PaymentPageState.Closed;
        return link is { } l
            ? Text(l, "status") switch
            {
                "paid" or "partially_paid" => PaymentPageState.Paid,
                "expired" or "cancelled" => PaymentPageState.Closed,
                _ => PaymentPageState.Open,
            }
            : null;
    }

    public async Task<ReceivedPayment?> PaidAsync(string pageId, CancellationToken ct)
    {
        var (answer, _) = await SendAsync(HttpMethod.Get, "payment_links/" + Uri.EscapeDataString(pageId), null, ct);
        if (answer is not { } link || Text(link, "id") != pageId || Text(link, "status") != "paid"
            || !link.TryGetProperty("amount_paid", out var amount) || !amount.TryGetInt64(out var paise)) return null;
        JsonElement? payment = link.TryGetProperty("payments", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(p => Text(p, "payment_id") != null).Cast<JsonElement?>().FirstOrDefault() : null;
        return new ReceivedPayment(pageId, payment is { } p ? Text(p, "payment_id")! : pageId, paise, Text(link, "currency") ?? "",
            payment is { } made ? Time(made) : null);
    }

    public async Task<bool> CloseAsync(string pageId, CancellationToken ct)
    {
        await SendAsync(HttpMethod.Post, $"payment_links/{Uri.EscapeDataString(pageId)}/cancel", null, ct);
        // An expired page can't be cancelled, so go by what state it's in now.
        return await StateAsync(pageId, ct) == PaymentPageState.Closed;
    }

    public bool IsGenuine(byte[] body, string? signature)
    {
        // Without our secret anyone could sign a message, so none is believed.
        if (!IsConfigured || string.IsNullOrWhiteSpace(_options.WebhookSecret) || string.IsNullOrEmpty(signature)) return false;
        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_options.WebhookSecret), body));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature));
    }

    public ReceivedPayment? Read(byte[] body)
    {
        using var json = JsonDocument.Parse(body);
        if (Text(json.RootElement, "event") != PaidEvent) return null;
        var payload = json.RootElement.GetProperty("payload");
        var link = payload.GetProperty("payment_link").GetProperty("entity");
        var payment = payload.GetProperty("payment").GetProperty("entity");
        return new ReceivedPayment(link.GetProperty("id").GetString()!, payment.GetProperty("id").GetString()!,
            link.GetProperty("amount_paid").GetInt64(), Text(link, "currency") ?? Text(payment, "currency") ?? "", Time(payment));
    }

    /// <summary>The answer, or null when there is none; and whether Razorpay says it has no such page.</summary>
    private async Task<(JsonElement? Answer, bool Unknown)> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await _http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return (JsonSerializer.Deserialize<JsonElement>(text), false);
            _log.LogError("Razorpay answered {Status} to {Method} {Path}: {Body}", (int)response.StatusCode, method, path,
                text.Length > 500 ? text[..500] : text);
            return (null, response.StatusCode == HttpStatusCode.NotFound
                || response.StatusCode == HttpStatusCode.BadRequest && text.Contains("does not exist", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogError(ex, "Razorpay couldn't be reached for {Method} {Path}", method, path);
        }
        return (null, false);
    }

    private static DateTime? Time(JsonElement payment) =>
        payment.TryGetProperty("created_at", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var seconds) && seconds is > 0 and < 253402300800
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime : null;

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
