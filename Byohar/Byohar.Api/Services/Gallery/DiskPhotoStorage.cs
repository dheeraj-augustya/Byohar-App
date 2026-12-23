using Byohar.Application.Interfaces.Gallery;
using SkiaSharp;

namespace Byohar.Api.Services.Gallery;

/// <summary>
/// Stores photos under {Gallery:Root}/{tenantId}/. Every upload is decoded and re-encoded,
/// which drops EXIF data (including phone GPS location) and anything that isn't an image.
/// </summary>
public class DiskPhotoStorage : IPhotoStorage
{
    private const int FullSize = 2048;
    private const int ThumbSize = 480;
    private readonly string _root;

    public DiskPhotoStorage(IConfiguration config, IWebHostEnvironment env)
    {
        _root = config["Gallery:Root"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(env.ContentRootPath, "App_Data", "gallery");
    }

    private string Folder(Guid tenantId) => Path.Combine(_root, tenantId.ToString("N"));

    public async Task<StoredPhoto?> SaveAsync(Guid tenantId, Stream image, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await image.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        using var codec = SKCodec.Create(buffer);
        if (codec == null) return null;
        using var decoded = SKBitmap.Decode(codec);
        if (decoded == null) return null;

        // Phones store rotation as metadata; apply it before EXIF is dropped.
        using var upright = ApplyOrientation(decoded, codec.EncodedOrigin);

        var folder = Folder(tenantId);
        Directory.CreateDirectory(folder);
        var id = Guid.NewGuid().ToString("N");
        var full = Write(upright, FullSize, Path.Combine(folder, id + ".jpg"), 85);
        Write(upright, ThumbSize, Path.Combine(folder, id + "_t.jpg"), 78);

        return new StoredPhoto(id + ".jpg", id + "_t.jpg", full.Width, full.Height);
    }

    public Stream? Open(Guid tenantId, string fileName)
    {
        var path = SafePath(tenantId, fileName);
        return path != null && File.Exists(path) ? File.OpenRead(path) : null;
    }

    public void Delete(Guid tenantId, params string[] fileNames)
    {
        foreach (var name in fileNames)
        {
            var path = SafePath(tenantId, name);
            if (path != null && File.Exists(path)) File.Delete(path);
        }
    }

    public void DeleteWedding(Guid tenantId)
    {
        var folder = Folder(tenantId);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    /// <summary>Only plain file names inside the wedding's own folder.</summary>
    private string? SafePath(Guid tenantId, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName)) return null;
        return Path.Combine(Folder(tenantId), fileName);
    }

    private static SKSizeI Write(SKBitmap source, int maxSide, string path, int quality)
    {
        var scale = Math.Min(1f, (float)maxSide / Math.Max(source.Width, source.Height));
        var size = new SKSizeI(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));

        using var resized = scale < 1f
            ? source.Resize(new SKImageInfo(size.Width, size.Height), new SKSamplingOptions(SKCubicResampler.Mitchell))
            : source.Copy();
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        using var file = File.Create(path);
        data.SaveTo(file);
        return size;
    }

    internal static SKBitmap ApplyOrientation(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var rotate90 = origin is SKEncodedOrigin.RightTop or SKEncodedOrigin.LeftBottom
            or SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightBottom;
        var result = new SKBitmap(rotate90 ? bitmap.Height : bitmap.Width, rotate90 ? bitmap.Width : bitmap.Height);
        using var canvas = new SKCanvas(result);
        float w = bitmap.Width, h = bitmap.Height;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Translate(w, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: canvas.Translate(w, h); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: canvas.Translate(0, h); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: canvas.Scale(-1, 1); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(h, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(h, w); canvas.Scale(-1, 1); canvas.RotateDegrees(270); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, w); canvas.RotateDegrees(270); break;
        }
        canvas.DrawBitmap(bitmap, 0, 0);
        return result;
    }
}
