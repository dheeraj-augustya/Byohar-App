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

    /// <summary>Like <see cref="Line"/>, but null when nothing is left.</summary>
    public static string? LineOrNull(string? text) => Line(text) is { Length: > 0 } line ? line : null;
}
