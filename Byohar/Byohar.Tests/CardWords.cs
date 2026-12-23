using System.Net;
using System.Text.RegularExpressions;

namespace Byohar.Tests;

/// <summary>What a person reads on a page, without its code: text plus labels and the words kept for scripts.</summary>
internal static class CardWords
{
    public static string Of(string html)
    {
        html = Regex.Replace(html, "(?s)<(style|script|svg)\\b.*?</\\1>", " ");
        var labels = Regex.Matches(html, "(?:aria-label|content|data-(?:working|ready|error|hint|hint-apple|failed))=\"([^\"]*)\"")
            .Select(m => m.Groups[1].Value).Where(v => v.Any(c => c is >= '\u0900' and <= '\u097F') || v.Contains("invit", StringComparison.OrdinalIgnoreCase));
        return WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ") + " " + string.Join(" ", labels));
    }
}
