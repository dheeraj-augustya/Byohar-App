using System.Text.RegularExpressions;

namespace Byohar.Application.Features.Events;

/// <summary>
/// The optional Google Maps link of a ceremony. Only Google Maps addresses are accepted, because
/// guests open this link from an invitation they trust.
/// </summary>
public static partial class MapLink
{
    public const string Invalid = "Enter a valid Google Maps link, or leave it empty.";
    public const int MaxLength = 1000;

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex WebAddress();

    [GeneratedRegex(@"^(www\.|maps\.)?google\.(com|[a-z]{2}|co\.[a-z]{2}|com\.[a-z]{2})$")]
    private static partial Regex GoogleHost();

    /// <summary>
    /// Reads the link out of what was pasted (Google Maps' Share button also copies the place's name).
    /// Empty text is fine and gives null; false means it isn't a Google Maps link.
    /// </summary>
    public static bool TryRead(string? text, out string? url)
    {
        url = null;
        if (string.IsNullOrWhiteSpace(text)) return true;

        var found = WebAddress().Match(text);
        var address = found.Success ? found.Value : "https://" + text.Trim();
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 || !uri.IsDefaultPort)
            return false;

        var host = uri.Host.ToLowerInvariant();
        var isMaps = host == "maps.app.goo.gl"
                     || (host == "goo.gl" && uri.AbsolutePath.StartsWith("/maps/", StringComparison.Ordinal))
                     || (GoogleHost().IsMatch(host)
                         && (host.StartsWith("maps.", StringComparison.Ordinal) || uri.AbsolutePath.StartsWith("/maps", StringComparison.Ordinal)));
        if (!isMaps) return false;

        var https = $"https://{host}{uri.PathAndQuery}{uri.Fragment}";
        if (https.Length > MaxLength) return false;
        url = https;
        return true;
    }
}
