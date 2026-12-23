using System.Globalization;

namespace Byohar.Application.Features.Invitations.Themes;

/// <summary>
/// A design uses many shades of one colour: a light gold, a dark gold… When the admin changes the colour, every shade
/// keeps its distance from it. Counted in OKLab, where equal steps look equal.
/// </summary>
public static class ThemeColor
{
    /// <param name="shade">A shade in the design's code, #rrggbb.</param>
    /// <param name="own">The colour in the design's code that the shade belongs to.</param>
    /// <param name="chosen">What the admin chose instead of <paramref name="own"/>.</param>
    public static string Shade(string shade, string own, string chosen)
    {
        if (shade.Equals(own, StringComparison.OrdinalIgnoreCase)) return chosen.ToLowerInvariant();
        var (ls, cs, hs) = Read(shade);
        var (lo, co, ho) = Read(own);
        var (l, c, h) = Read(chosen);

        // Lighter shades go the same part of the way to white, darker ones to black.
        var light = ls >= lo ? l + (1 - l) * (ls - lo) / Math.Max(1 - lo, .001) : l * ls / Math.Max(lo, .001);
        var strength = co > .01 ? c * Math.Min(cs / co, 1.6) : c;
        var turn = Math.IEEERemainder(hs - ho, 2 * Math.PI);
        // A shade in quite another colour (green leaves beside a pink) just takes the new colour.
        if (cs < .02 || co < .02 || Math.Abs(turn) > .8) turn = 0;
        return Write(light, strength, h + turn);
    }

    public static string Rgb(string hex) => $"{Part(hex, 1)}, {Part(hex, 3)}, {Part(hex, 5)}";

    private static int Part(string hex, int at) => int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber);

    private static (double L, double C, double H) Read(string hex)
    {
        double[] rgb = [.. new[] { 1, 3, 5 }.Select(i => Part(hex, i) / 255.0).Select(v => v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4))];
        var l = Math.Cbrt(.4122214708 * rgb[0] + .5363325363 * rgb[1] + .0514459929 * rgb[2]);
        var m = Math.Cbrt(.2119034982 * rgb[0] + .6806995451 * rgb[1] + .1073969566 * rgb[2]);
        var s = Math.Cbrt(.0883024619 * rgb[0] + .2817188376 * rgb[1] + .6299787005 * rgb[2]);
        var a = 1.9779984951 * l - 2.4285922050 * m + .4505937099 * s;
        var b = .0259040371 * l + .7827717662 * m - .8086757660 * s;
        return (.2104542553 * l + .7936177850 * m - .0040720468 * s, Math.Sqrt(a * a + b * b), Math.Atan2(b, a));
    }

    private static string Write(double light, double chroma, double hue)
    {
        // Too strong a colour for a screen: lower its strength, not its lightness.
        for (; ; chroma -= .005)
        {
            double a = Math.Max(chroma, 0) * Math.Cos(hue), b = Math.Max(chroma, 0) * Math.Sin(hue);
            var l = Math.Pow(light + .3963377774 * a + .2158037573 * b, 3);
            var m = Math.Pow(light - .1055613458 * a - .0638541728 * b, 3);
            var s = Math.Pow(light - .0894841775 * a - 1.2914855480 * b, 3);
            double[] rgb = [4.0767416621 * l - 3.3077115913 * m + .2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s, -.0041960863 * l - .7034186147 * m + 1.7076147010 * s];
            if (chroma > 0 && rgb.Any(v => v is < -.002 or > 1.002)) continue;
            return "#" + string.Concat(rgb.Select(v => Math.Clamp(v, 0, 1)).Select(v => v <= .0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - .055)
                .Select(v => ((int)Math.Round(v * 255)).ToString("x2")));
        }
    }
}
