using System.Text.RegularExpressions;

namespace Byohar.Application.Extensions;

/// <summary>Cleans names and places typed on a phone before they are saved and printed on cards.</summary>
public static partial class TextTidy
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@" +([,;])")]
    private static partial Regex SpaceBeforeComma();

    /// <summary>"  wajidpur ,  Noida " becomes "wajidpur, Noida". Never null.</summary>
    public static string Line(string? text) =>
        text == null ? string.Empty : SpaceBeforeComma().Replace(Spaces().Replace(text, " ").Trim(), "$1");

    [GeneratedRegex(@",(?=\p{L})")]
    private static partial Regex NoSpaceAfterComma();

    [GeneratedRegex(@"(^|, )(\p{Ll})")]
    private static partial Regex PartStart();

    /// <summary>A place as printed: "wajidpur , noida sector 63" becomes "Wajidpur, Noida sector 63". Null when empty.</summary>
    public static string? Place(string? text) => LineOrNull(text) is { } line
        ? PartStart().Replace(NoSpaceAfterComma().Replace(line, ", "), m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant())
        : null;

    /// <summary>Like <see cref="Line"/>, but null when nothing is left.</summary>
    public static string? LineOrNull(string? text) => Line(text) is { Length: > 0 } line ? line : null;
}
