using System.Globalization;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations;
using Byohar.Domain.Entities.Invitations;

namespace Byohar.Application.Extensions;

/// <summary>Times the way people type them ("7pm", "7.30 p.m."), written properly.</summary>
public static partial class ClockTimes
{
    [GeneratedRegex(@"(?<![\w.:])(\d{1,2})(?:[:.](\d{2}))?\s*([ap])\.?m\b\.?", RegexOptions.IgnoreCase)]
    private static partial Regex Typed();

    [GeneratedRegex(@"^(?:(?:starts?|starting|begins?)\s*(?:at|from|@)?|time)?\s*[:\-]?\s*(\d{1,2}(?:[:.]\d{2})?\s*[ap]\.?m\.?)\s*(?:onwards?)?\s*\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex OnlyATime();

    /// <summary>"Dinner 7pm" → "Dinner शाम 7:00 बजे".</summary>
    public static string InHindi(string text) => Replace(text, CardLanguage.Hindi);

    /// <summary>
    /// A line the owner wrote about a function. "start at 7pm" becomes the card's own time line, in its language;
    /// in any other sentence only the time itself is tidied ("Dinner at 7pm" → "Dinner at 7:00 PM").
    /// </summary>
    public static string? Tidy(string? text, CardLanguage language, CardTexts texts)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = text.Trim();
        if (OnlyATime().Match(line) is { Success: true } only && Replace(only.Groups[1].Value, language) is var time && time != only.Groups[1].Value)
            return texts.TimeLine(language, time);
        return Replace(line, Hinglish.HasHindi(line) ? CardLanguage.Hindi : CardLanguage.English);
    }

    private static string Replace(string text, CardLanguage language) => Typed().Replace(text, m =>
    {
        var hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        if (hour is < 1 or > 12 || minute > 59) return m.Value;
        var pm = m.Groups[3].Value is "p" or "P";
        return CardDates.Time(new TimeOnly(hour % 12 + (pm ? 12 : 0), minute), language);
    });
}
