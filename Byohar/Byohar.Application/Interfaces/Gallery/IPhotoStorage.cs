namespace Byohar.Application.Interfaces.Gallery;

public record StoredPhoto(string FileName, string ThumbFileName, int Width, int Height);

/// <summary>Saves wedding photos (resized, re-encoded as JPEG) in a per-wedding folder.</summary>
public interface IPhotoStorage
{
    /// <summary>Returns null when the bytes are not a readable image.</summary>
    Task<StoredPhoto?> SaveAsync(Guid tenantId, Stream image, CancellationToken ct);

    /// <summary>Null when the file is missing.</summary>
    Stream? Open(Guid tenantId, string fileName);

    void Delete(Guid tenantId, params string[] fileNames);

    /// <summary>Removes the wedding's whole photo folder (account deletion).</summary>
    void DeleteWedding(Guid tenantId);
}
