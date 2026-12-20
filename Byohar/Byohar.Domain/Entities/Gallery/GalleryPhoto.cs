using Byohar.Domain.Common;
using Byohar.Domain.Entities.Guests;

namespace Byohar.Domain.Entities.Gallery;

public enum GalleryAlbum
{
    PreWedding = 0,
    Wedding = 1,
    PostWedding = 2,
}

/// <summary>
/// A wedding photo. Uploaded by the owner, or by a verified guest (one holding a card).
/// Files live on disk; this row stores where and who.
/// </summary>
public class GalleryPhoto : FullAuditableEntity<Guid>
{
    public GalleryAlbum Album { get; set; }

    public string? Caption { get; set; }

    /// <summary>Stored file names (inside the wedding's folder), full size and thumbnail.</summary>
    public string FileName { get; set; } = string.Empty;
    public string ThumbFileName { get; set; } = string.Empty;

    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Null when the owner uploaded it.</summary>
    public Guid? UploadedByGuestId { get; set; }
    public Guest? UploadedByGuest { get; set; }

    public string UploaderName { get; set; } = string.Empty;
}
