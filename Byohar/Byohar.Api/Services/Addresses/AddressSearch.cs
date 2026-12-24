using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Api.Services.HelpDesk;
using Byohar.Application.Extensions;
using Byohar.Shared.Wrapper;

namespace Byohar.Api.Services.Addresses;

public record AddressSearchRequest(string? Text, Guid Session);

/// <param name="Title">What the customer tapped: a building or shop has a name that isn't in its address.</param>
public record AddressPickRequest(string? Id, string? Title, Guid Session);

public record PinRequest(string? Pin);

public record AddressSuggestion(string Id, string Title, string Detail);

/// <summary>An address in the parts of the delivery form. A part Google doesn't know is empty.</summary>
public record FoundAddress(string Area, string City, string State, string Pin);

/// <summary>Remembers that Google refused our key, so the app hides the search instead of failing on every letter.</summary>
public class AddressSearchHealth
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);
    private DateTime _refusedOn;

    public bool Refused => DateTime.UtcNow - _refusedOn < Pause;
    public void Refuse() => _refusedOn = DateTime.UtcNow;
    public void Clear() => _refusedOn = default;
}

/// <summary>
/// Indian addresses from Google's Places API (New). The key stays on the server. Google bills a search and its pick
/// together when both carry the same session. Nothing found here is stored: the customer checks it and sends it with the order.
/// </summary>
public partial class AddressSearch(HttpClient http, HelpDeskService desk, AddressSearchHealth health, ILogger<AddressSearch> log)
{
    public const string Down = "Address search isn't available right now. Please type the address.";
    private const string Host = "https://places.googleapis.com/v1/";
    private const int MinText = 3;

    [GeneratedRegex(@"^[1-9]\d{5}$")]
    private static partial Regex PinCode();

    [GeneratedRegex(@"^[\w-]{10,400}$")]
    private static partial Regex PlaceId();

    public async Task<bool> ReadyAsync(CancellationToken ct) => !health.Refused && await desk.MapsKeyAsync(ct) != null;

    public async Task<Result<List<AddressSuggestion>>> SearchAsync(AddressSearchRequest request, CancellationToken ct)
    {
        var text = TextTidy.Line(request.Text);
        if (text.Length < MinText) return Result<List<AddressSuggestion>>.Success([]);
        if (text.Length > 200) text = text[..200];
        var (found, _) = await SuggestAsync(text, request.Session, null, ct);
        return found == null ? Result<List<AddressSuggestion>>.Fail(Down) : Result<List<AddressSuggestion>>.Success(found);
    }

    public async Task<Result<FoundAddress>> PickAsync(AddressPickRequest request, CancellationToken ct)
    {
        if (!PlaceId().IsMatch(request.Id ?? "")) return Result<FoundAddress>.Fail(Down);
        return await DetailsAsync(request.Id!, TextTidy.Line(request.Title), request.Session, ct) is { } address
            ? Result<FoundAddress>.Success(address) : Result<FoundAddress>.Fail(Down);
    }

    /// <summary>The city and state of a PIN code. Empty when Google doesn't know it, which doesn't prove it wrong.</summary>
    public async Task<Result<FoundAddress>> PinAsync(PinRequest request, CancellationToken ct)
    {
        var pin = request.Pin?.Replace(" ", "") ?? "";
        if (!PinCode().IsMatch(pin)) return Result<FoundAddress>.Fail("Enter a 6-digit PIN code.");
        var session = Guid.NewGuid();
        var (found, _) = await SuggestAsync(pin, session, "postal_code", ct);
        if (found == null) return Result<FoundAddress>.Fail(Down);
        var address = found.FirstOrDefault(f => f.Title == pin) is { } match ? await DetailsAsync(match.Id, "", session, ct) : null;
        return Result<FoundAddress>.Success(address?.Pin == pin ? address with { Area = "" } : new FoundAddress("", "", "", pin));
    }

    /// <returns>What is wrong, or null when a search works. For the admin.</returns>
    public async Task<string?> ProblemAsync(CancellationToken ct)
    {
        if (await desk.MapsKeyAsync(ct) == null) return "Add a Google Maps key first.";
        health.Clear();
        var (found, problem) = await SuggestAsync("Connaught Place, New Delhi", Guid.NewGuid(), null, ct);
        if (found != null) return null;
        return problem == null ? "Google couldn't be reached."
            : $"Google refused: {problem} In Google Cloud, check that billing is on, \"Places API (New)\" is enabled, and this key may use it.";
    }

    // ───────────── Google ─────────────

    private async Task<(List<AddressSuggestion>? Found, string? Problem)> SuggestAsync(string text, Guid session, string? type, CancellationToken ct)
    {
        var (answer, problem) = await SendAsync(HttpMethod.Post, "places:autocomplete", new
        {
            input = text, includedRegionCodes = new[] { "in" }, regionCode = "in", languageCode = "en", sessionToken = session.ToString(),
            includedPrimaryTypes = type == null ? Array.Empty<string>() : [type],
        }, "suggestions.placePrediction.placeId,suggestions.placePrediction.structuredFormat", ct);
        if (answer is not { } json) return (null, problem);
        var found = new List<AddressSuggestion>();
        if (json.TryGetProperty("suggestions", out var list))
            foreach (var s in list.EnumerateArray())
                if (s.TryGetProperty("placePrediction", out var p) && p.TryGetProperty("structuredFormat", out var f))
                    found.Add(new AddressSuggestion(p.GetProperty("placeId").GetString()!, Words(f, "mainText"), Words(f, "secondaryText")));
        return (found, null);

        static string Words(JsonElement format, string part) =>
            format.TryGetProperty(part, out var t) && t.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "";
    }

    private async Task<FoundAddress?> DetailsAsync(string id, string title, Guid session, CancellationToken ct)
    {
        var (answer, _) = await SendAsync(HttpMethod.Get, $"places/{id}?languageCode=en&regionCode=in&sessionToken={session}", null, "addressComponents", ct);
        return answer is { } json ? Parts(json, title) : null;
    }

    /// <summary>
    /// Every part once: "MG Road" tapped in the list isn't written a second time as the street. The district follows
    /// a village's name, because couriers know the district.
    /// </summary>
    internal static FoundAddress Parts(JsonElement place, string title)
    {
        var parts = new List<(string Name, HashSet<string> Types)>();
        if (place.TryGetProperty("addressComponents", out var list))
            foreach (var c in list.EnumerateArray())
                if (c.TryGetProperty("longText", out var name) && name.GetString() is { Length: > 0 } text && c.TryGetProperty("types", out var types))
                    parts.Add((text, types.EnumerateArray().Select(t => t.GetString()!).ToHashSet()));
        string Of(string type) => parts.FirstOrDefault(p => p.Types.Contains(type)).Name ?? "";

        var (town, district) = (Of("locality"), Of("administrative_area_level_3"));
        if (town == "") town = Of("postal_town");
        var state = IndianStates.Find(Of("administrative_area_level_1")) ?? "";
        var city = Join([town, district]);
        var pin = Of("postal_code").Replace(" ", "");

        string[] order = ["subpremise", "premise", "street_number", "route", "neighborhood", "sublocality_level_3", "sublocality_level_2", "sublocality_level_1"];
        var known = new[] { town, district, state, Of("administrative_area_level_1"), pin, "India" };
        var area = Join(order.Select(Of).Prepend(title).Where(p => !known.Contains(p, StringComparer.OrdinalIgnoreCase)));
        return new FoundAddress(Cut(area, 180), Cut(city, 80), state, PinCode().IsMatch(pin) ? pin : "");

        static string Join(IEnumerable<string> all)
        {
            var kept = new List<string>();
            foreach (var part in all.Where(p => p.Length > 0))
                if (!kept.Any(k => k.Contains(part, StringComparison.OrdinalIgnoreCase))) kept.Add(part);
            return string.Join(", ", kept);
        }
        static string Cut(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd(' ', ',');
    }

    private async Task<(JsonElement? Answer, string? Problem)> SendAsync(HttpMethod method, string path, object? body, string fields, CancellationToken ct)
    {
        if (health.Refused || await desk.MapsKeyAsync(ct) is not { } key) return (null, null);
        try
        {
            using var request = new HttpRequestMessage(method, Host + path);
            request.Headers.Add("X-Goog-Api-Key", key);
            request.Headers.Add("X-Goog-FieldMask", fields);
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(request, ct);
            var answer = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(ct));
            if (response.IsSuccessStatusCode) return (answer, null);
            var error = answer.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m) ? m.GetString() : null;
            // The customer's address is in the request, so only Google's answer is logged.
            log.LogError("Google Places answered {Status}: {Error}", (int)response.StatusCode, error);
            // 400 is about one request, except for a key Google doesn't know.
            if ((int)response.StatusCode is 401 or 403 or 429 || error?.Contains("API key", StringComparison.OrdinalIgnoreCase) == true) health.Refuse();
            return (null, error);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            log.LogError(ex, "Google Places couldn't be reached");
            return (null, null);
        }
    }
}

public static class IndianStates
{
    /// <summary>States and union territories. The app has the same list, with Hindi names.</summary>
    public static readonly string[] All =
    [
        "Andaman and Nicobar Islands", "Andhra Pradesh", "Arunachal Pradesh", "Assam", "Bihar", "Chandigarh", "Chhattisgarh",
        "Dadra and Nagar Haveli and Daman and Diu", "Delhi", "Goa", "Gujarat", "Haryana", "Himachal Pradesh", "Jammu and Kashmir", "Jharkhand",
        "Karnataka", "Kerala", "Ladakh", "Lakshadweep", "Madhya Pradesh", "Maharashtra", "Manipur", "Meghalaya", "Mizoram", "Nagaland", "Odisha",
        "Puducherry", "Punjab", "Rajasthan", "Sikkim", "Tamil Nadu", "Telangana", "Tripura", "Uttar Pradesh", "Uttarakhand", "West Bengal",
    ];

    public static string? Find(string? name)
    {
        var tidy = TextTidy.Line(name).Replace("&", "and");
        return All.FirstOrDefault(s => s.Equals(tidy, StringComparison.OrdinalIgnoreCase));
    }
}
