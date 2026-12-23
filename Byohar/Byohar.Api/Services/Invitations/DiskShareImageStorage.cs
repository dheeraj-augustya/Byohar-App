using System.Text.RegularExpressions;
using Byohar.Api.Services.Gallery;
using Byohar.Application.Interfaces.Invitations;
using SkiaSharp;

namespace Byohar.Api.Services.Invitations;

/// <summary>Stores share images under {ShareImages:Root} (App_Data/share-images when not set).</summary>
public partial class DiskShareImageStorage : IShareImageStorage
{
    private const int Width = 1200;
    private const int Height = 630;

    /// <summary>WhatsApp often skips bigger preview pictures.</summary>
    private const int MaxBytes = 300 * 1024;

    /// <summary>A small file can hold a huge picture; decoding it would use up the server's memory.</summary>
    private const long MaxPixels = 60_000_000;

    private readonly string _root;

    public DiskShareImageStorage(IConfiguration config, IWebHostEnvironment env)
    {
        _root = config["ShareImages:Root"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(env.ContentRootPath, "App_Data", "share-images");
    }

    [GeneratedRegex(@"^[0-9a-f]{32}\.jpg$")]
    private static partial Regex FileName();

    public async Task<string?> SaveAsync(Stream image, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await image.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        using var codec = SKCodec.Create(buffer);
        if (codec == null || (long)codec.Info.Width * codec.Info.Height > MaxPixels) return null;
        using var decoded = SKBitmap.Decode(codec);
        if (decoded == null) return null;
        using var upright = DiskPhotoStorage.ApplyOrientation(decoded, codec.EncodedOrigin);

        using var data = Encode(upright);
        Directory.CreateDirectory(_root);
        var name = Guid.NewGuid().ToString("N") + ".jpg";
        await using var file = File.Create(Path.Combine(_root, name));
        data.SaveTo(file);
        return name;
    }

    public Stream? Open(string fileName)
    {
        if (!FileName().IsMatch(fileName)) return null;
        var path = Path.Combine(_root, fileName);
        return File.Exists(path) ? File.OpenRead(path) : null;
    }

    /// <summary>Fills 1200 x 630 from the middle of the picture, then lowers the quality until it is small enough.</summary>
    private static SKData Encode(SKBitmap source)
    {
        var scale = Math.Max((float)Width / source.Width, (float)Height / source.Height);
        float w = source.Width * scale, h = source.Height * scale;
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        surface.Canvas.Clear(SKColors.White);
        using var picture = SKImage.FromBitmap(source);
        surface.Canvas.DrawImage(picture, SKRect.Create((Width - w) / 2, (Height - h) / 2, w, h),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var result = surface.Snapshot();

        var quality = 88;
        var data = result.Encode(SKEncodedImageFormat.Jpeg, quality);
        while (data.Size > MaxBytes && quality > 40)
        {
            data.Dispose();
            quality -= 8;
            data = result.Encode(SKEncodedImageFormat.Jpeg, quality);
        }
        return data;
    }
}
