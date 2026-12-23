using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Byohar.Application.Features.Invitations.Themes;

/// <summary>
/// Reads what we need from a TTF, OTF or WOFF2 file: its name, weight, licence and whether it can write Hindi.
/// Only tables that say so are read; the browser draws the letters.
/// </summary>
public sealed partial class FontFile
{
    public string Family { get; private init; } = "";
    public string Extension { get; private init; } = "";
    public int WeightFrom { get; private init; } = 400;
    public int WeightTo { get; private init; } = 400;
    public bool Italic { get; private init; }
    public string? License { get; private init; }

    /// <summary>The maker of the font doesn't allow it to be put in documents.</summary>
    public bool Restricted { get; private init; }

    /// <summary>Hindi letters the font doesn't have.</summary>
    public string MissingHindi { get; private init; } = "";

    /// <summary>Has the rules that join letters: क् + ष = क्ष.</summary>
    public bool JoinsHindi { get; private init; }

    public bool HasHindi => MissingHindi.Length == 0 && JoinsHindi;

    /// <summary>The letters, vowel signs and numbers Hindi is written with.</summary>
    private static readonly int[] Hindi =
    [
        .. Range(0x0901, 0x0903), .. Range(0x0905, 0x090B), 0x090D, .. Range(0x090F, 0x0911), .. Range(0x0913, 0x0928), .. Range(0x092A, 0x0930),
        0x0932, 0x0933, .. Range(0x0935, 0x0939), 0x093C, .. Range(0x093E, 0x0943), 0x0945, .. Range(0x0947, 0x0949), .. Range(0x094B, 0x094D),
        0x0950, 0x0964, 0x0965, .. Range(0x0966, 0x096F),
    ];

    private static IEnumerable<int> Range(int from, int to) => Enumerable.Range(from, to - from + 1);

    /// <summary>WOFF2 writes common table names as a number.</summary>
    private static readonly string[] Known =
        ("cmap head hhea hmtx maxp name OS/2 post cvt  fpgm glyf loca prep CFF  VORG EBDT EBLC gasp hdmx kern LTSH PCLT VDMX vhea vmtx BASE GDEF GPOS GSUB EBSC JSTF MATH CBDT CBLC "
            + "COLR CPAL SVG  sbix acnt avar bdat bloc bsln cvar fdsc feat fmtx fvar gvar hsty just lcar mort morx opbd prop trak Zapf Silf Glat Gloc Feat Sill")
        .Chunk(5).Select(c => new string(c)[..4]).ToArray();

    [GeneratedRegex(@"[^A-Za-z0-9 \-]")]
    private static partial Regex Unsafe();

    /// <summary>Null when it isn't a font we can read.</summary>
    public static FontFile? Read(byte[] file)
    {
        try
        {
            if (file.Length < 12) return null;
            var kind = BinaryPrimitives.ReadUInt32BigEndian(file);
            var (extension, tables) = kind switch
            {
                0x00010000 or 0x74727565 => (".ttf", Plain(file)),
                0x4F54544F => (".otf", Plain(file)),
                0x774F4632 => (".woff2", Packed(file)),
                _ => ("", null),
            };
            if (tables == null || !tables.ContainsKey("cmap") || !tables.ContainsKey("name") || !(tables.ContainsKey("glyf") || tables.ContainsKey("CFF ") || tables.ContainsKey("CFF2"))) return null;

            var os2 = tables.GetValueOrDefault("OS/2") ?? [];
            var weight = os2.Length > 6 ? Math.Clamp(U16(os2, 4), 1, 1000) : 400;
            var (from, to) = tables.TryGetValue("fvar", out var fvar) ? Weights(fvar, weight) : (weight, weight);
            var names = Names(tables["name"]);
            var family = Regex.Replace(Unsafe().Replace(names.GetValueOrDefault(16) ?? names.GetValueOrDefault(1) ?? "", " "), " {2,}", " ").Trim();
            return new FontFile
            {
                Family = family.Length > 60 ? family[..60].Trim() : family,
                Extension = extension, WeightFrom = from, WeightTo = to,
                Italic = os2.Length > 64 && (U16(os2, 62) & 1) != 0,
                // Bit 1 alone means "restricted licence"; bits 2 and 3 allow printing and editing.
                Restricted = os2.Length > 10 && (U16(os2, 8) & 0xF) == 2,
                License = names.GetValueOrDefault(13) ?? names.GetValueOrDefault(14),
                MissingHindi = string.Concat(Missing(tables["cmap"]).Select(char.ConvertFromUtf32)),
                JoinsHindi = tables.TryGetValue("GSUB", out var gsub) && Scripts(gsub).Any(s => s is "deva" or "dev2" or "dev3"),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidOperationException or InvalidDataException or OverflowException)
        {
            return null; // broken or cut off
        }
    }

    private static int U16(byte[] b, int at) => BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at, 2));
    private static int I32(byte[] b, int at) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at, 4)));
    private static string Tag(byte[] b, int at) => Encoding.ASCII.GetString(b, at, 4);

    private static Dictionary<string, byte[]> Plain(byte[] file)
    {
        var tables = new Dictionary<string, byte[]>();
        for (int i = 0, count = U16(file, 4); i < count; i++)
            tables[Tag(file, 12 + i * 16)] = file.AsSpan(I32(file, 20 + i * 16), I32(file, 24 + i * 16)).ToArray();
        return tables;
    }

    private static Dictionary<string, byte[]>? Packed(byte[] file)
    {
        const int most = 40_000_000; // unpacked; a small file must not fill the memory
        if (Tag(file, 4) == "ttcf") return null;
        var at = 48;
        var sizes = new List<(string Tag, int Length)>();
        long total = 0;
        for (int i = 0, count = U16(file, 12); i < count; i++)
        {
            var flags = file[at++];
            var tag = (flags & 63) == 63 ? Tag(file, at) : Known[flags & 63];
            if ((flags & 63) == 63) at += 4;
            var length = Number(file, ref at);
            // Letter shapes are stored in another form (0); for other tables 0 means as they are.
            var changed = tag is "glyf" or "loca" ? flags >> 6 != 3 : flags >> 6 != 0;
            if (changed) length = Number(file, ref at);
            sizes.Add((tag, length));
            total += length;
        }
        if (total > most) return null;
        var data = new byte[total];
        using (var unpacked = new BrotliStream(new MemoryStream(file, at, Math.Min(I32(file, 20), file.Length - at)), CompressionMode.Decompress))
            unpacked.ReadExactly(data);
        var tables = new Dictionary<string, byte[]>();
        var start = 0;
        foreach (var (tag, length) in sizes)
        {
            tables[tag] = data.AsSpan(start, length).ToArray();
            start += length;
        }
        return tables;
    }

    private static int Number(byte[] b, ref int at)
    {
        var value = 0;
        for (var i = 0; i < 5; i++)
        {
            var part = b[at++];
            value = checked(value << 7 | part & 127);
            if (part < 128) return value;
        }
        throw new InvalidDataException();
    }

    private static Dictionary<int, string> Names(byte[] name)
    {
        var found = new Dictionary<int, string>();
        var text = U16(name, 4);
        for (int i = 0, count = U16(name, 2); i < count; i++)
        {
            var at = 6 + i * 12;
            var (platform, language, id) = (U16(name, at), U16(name, at + 4), U16(name, at + 6));
            if (platform is not (0 or 1 or 3) || (platform == 3 && language != 0x409 && found.ContainsKey(id))) continue;
            if (platform == 1 && found.ContainsKey(id)) continue;
            var value = (platform == 1 ? Encoding.Latin1 : Encoding.BigEndianUnicode).GetString(name, text + U16(name, at + 10), U16(name, at + 8)).Trim();
            if (value.Length > 0) found[id] = value;
        }
        return found;
    }

    private static (int, int) Weights(byte[] fvar, int own)
    {
        for (int i = 0, at = U16(fvar, 4), count = U16(fvar, 8), size = U16(fvar, 10); i < count; i++, at += size)
            if (Tag(fvar, at) == "wght")
                return (Math.Clamp(I32(fvar, at + 4) >> 16, 1, 1000), Math.Clamp(I32(fvar, at + 12) >> 16, 1, 1000));
        return (own, own);
    }

    private static IEnumerable<string> Scripts(byte[] gsub)
    {
        var list = U16(gsub, 4);
        return Enumerable.Range(0, U16(gsub, list)).Select(i => Tag(gsub, list + 2 + i * 6));
    }

    private static List<int> Missing(byte[] cmap)
    {
        var tables = Enumerable.Range(0, U16(cmap, 2)).Select(i => (Platform: U16(cmap, 4 + i * 8), Encoding: U16(cmap, 6 + i * 8), At: I32(cmap, 8 + i * 8)))
            .Where(t => t.Platform == 0 || t is (3, 1 or 10, _)).Select(t => t.At).Distinct().ToList();
        return Hindi.Where(letter => !tables.Any(at => Has(cmap, at, letter))).ToList();
    }

    private static bool Has(byte[] cmap, int at, int letter)
    {
        switch (U16(cmap, at))
        {
            case 4:
                var twice = U16(cmap, at + 6);
                for (var i = 0; i < twice; i += 2)
                {
                    if (letter > U16(cmap, at + 14 + i)) continue;
                    int starts = at + 16 + twice + i, start = U16(cmap, starts), shift = U16(cmap, starts + twice), offsetAt = starts + 2 * twice, offset = U16(cmap, offsetAt);
                    if (letter < start) return false;
                    if (offset == 0) return (letter + shift & 0xFFFF) != 0;
                    return U16(cmap, offsetAt + offset + 2 * (letter - start)) != 0;
                }
                return false;
            case 6:
                var first = U16(cmap, at + 6);
                return letter >= first && letter < first + U16(cmap, at + 8) && U16(cmap, at + 10 + 2 * (letter - first)) != 0;
            case 12:
                for (int i = 0, count = I32(cmap, at + 12), row = at + 16; i < count; i++, row += 12)
                    if (letter >= I32(cmap, row) && letter <= I32(cmap, row + 4)) return I32(cmap, row + 8) + letter - I32(cmap, row) != 0;
                return false;
            default:
                return false;
        }
    }
}
