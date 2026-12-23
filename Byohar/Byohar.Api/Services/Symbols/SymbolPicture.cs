using SkiaSharp;

namespace Byohar.Api.Services.Symbols;

/// <summary>Reads an uploaded PNG symbol and makes the copies we keep. Both are drawn again, so nothing hidden in the file is stored.</summary>
public static class SymbolPicture
{
    public const int MaxBytes = 15 * 1024 * 1024;
    public const int MinSize = 1500;

    /// <summary>Sharp at 38 mm on paper, with room to spare.</summary>
    private const int PrintSize = 1500;

    /// <summary>Four times the 130 px it is shown at.</summary>
    private const int WebSize = 520;

    /// <summary>A small file can hold a huge picture; decoding it would use up the server's memory.</summary>
    private const long MaxPixels = 60_000_000;

    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool IsPng(byte[] file) => file.AsSpan().StartsWith(Signature);

    public static (byte[] Print, byte[] Web, string? Error) Read(byte[] file)
    {
        static (byte[], byte[], string?) Refuse(string why) => ([], [], why);
        if (file.Length > MaxBytes) return Refuse("The picture is too large (15 MB max).");
        using var codec = SKCodec.Create(new MemoryStream(file));
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png) return Refuse("This PNG can't be read.");
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels) return Refuse("The picture has too many pixels. 3000 px is plenty.");
        if (Math.Max(codec.Info.Width, codec.Info.Height) < MinSize)
            return Refuse($"The picture is only {codec.Info.Width} × {codec.Info.Height} px. It needs at least {MinSize} px on its longer side to print sharply.");
        using var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) return Refuse("This PNG can't be read.");

        bool clear = false, seen = false;
        var pixels = bitmap.GetPixelSpan();
        for (var i = 3; i < pixels.Length && !(clear && seen); i += 4)
        {
            clear |= pixels[i] < 10;
            seen |= pixels[i] > 200;
        }
        if (!clear) return Refuse("The background isn't transparent. Save the picture as a PNG with a transparent background.");
        if (!seen) return Refuse("There is nothing to see in this picture.");
        using var image = SKImage.FromBitmap(bitmap);
        return (Scaled(image, PrintSize), Scaled(image, WebSize), null);
    }

    private static byte[] Scaled(SKImage image, int longerSide)
    {
        var scale = Math.Min(1f, (float)longerSide / Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)Math.Round(image.Width * scale)), h = Math.Max(1, (int)Math.Round(image.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(image, SKRect.Create(w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var result = surface.Snapshot();
        using var data = result.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
