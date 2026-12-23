#nullable enable
using Byohar.Api.Services.Gallery;
using Byohar.Application.Features.Invitations.Themes;
using SkiaSharp;

namespace Byohar.Api.Services.Invitations;

/// <summary>Stores theme fonts and pictures under {DesignFiles:Root} (App_Data/design-files when not set).</summary>
public class DiskDesignFiles : IDesignFiles
{
    private const long MaxPixels = 100_000_000;

    /// <summary>A little over A4 at 300 dots per inch.</summary>
    private const int PrintSide = 3600, ScreenSide = 1400;

    private readonly string _root;

    public DiskDesignFiles(IConfiguration config, IWebHostEnvironment env) =>
        _root = config["DesignFiles:Root"] is { Length: > 0 } root ? root : Path.Combine(env.ContentRootPath, "App_Data", "design-files");

    public async Task<string> SaveFontAsync(byte[] font, string extension, CancellationToken ct)
    {
        var name = Guid.NewGuid().ToString("N") + extension;
        if (!DesignFiles.IsFont(name)) throw new ArgumentException("Not a font file type.", nameof(extension));
        await WriteAsync(name, font, ct);
        return name;
    }

    public async Task<DesignPicture?> SavePictureAsync(Stream picture, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await picture.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        using var codec = SKCodec.Create(buffer);
        if (codec == null || (long)codec.Info.Width * codec.Info.Height > MaxPixels) return null;
        using var decoded = SKBitmap.Decode(codec);
        if (decoded == null) return null;
        using var upright = DiskPhotoStorage.ApplyOrientation(decoded, codec.EncodedOrigin);
        using var image = SKImage.FromBitmap(upright);

        var clear = upright.AlphaType != SKAlphaType.Opaque && HasClear(upright);
        var name = Guid.NewGuid().ToString("N") + (clear ? ".png" : ".jpg");
        await WriteAsync(name, Encode(image, PrintSide, clear, 92), ct);
        await WriteAsync(DesignFiles.Small(name), Encode(image, ScreenSide, clear, 84), ct);
        return new DesignPicture(name, upright.Width, upright.Height);
    }

    public byte[]? Read(string fileName)
    {
        if (!DesignFiles.IsPicture(fileName) && !DesignFiles.IsFont(fileName)) return null;
        var path = Path.Combine(_root, fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public void Delete(string fileName)
    {
        if (DesignFiles.IsPicture(fileName) || DesignFiles.IsFont(fileName)) File.Delete(Path.Combine(_root, fileName));
    }

    private Task WriteAsync(string name, byte[] bytes, CancellationToken ct)
    {
        Directory.CreateDirectory(_root);
        return File.WriteAllBytesAsync(Path.Combine(_root, name), bytes, ct);
    }

    private static bool HasClear(SKBitmap picture)
    {
        // Every 7th point is enough to find see-through parts.
        for (var y = 0; y < picture.Height; y += 7)
            for (var x = 0; x < picture.Width; x += 7)
                if (picture.GetPixel(x, y).Alpha < 250) return true;
        return false;
    }

    private static byte[] Encode(SKImage picture, int side, bool clear, int quality)
    {
        var scale = Math.Min(1f, (float)side / Math.Max(picture.Width, picture.Height));
        int width = Math.Max(1, (int)(picture.Width * scale)), height = Math.Max(1, (int)(picture.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, clear ? SKAlphaType.Premul : SKAlphaType.Opaque));
        surface.Canvas.Clear(clear ? SKColors.Transparent : SKColors.White);
        surface.Canvas.DrawImage(picture, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var result = surface.Snapshot();
        using var data = result.Encode(clear ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }
}
