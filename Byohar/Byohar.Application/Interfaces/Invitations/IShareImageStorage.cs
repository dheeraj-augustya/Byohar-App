namespace Byohar.Application.Interfaces.Invitations;

/// <summary>
/// The pictures WhatsApp shows above an invitation link (og:image), uploaded by the platform admin.
/// </summary>
public interface IShareImageStorage
{
    /// <summary>Fits the picture to 1200 x 630 and saves it as JPEG. Null when it isn't a readable image.</summary>
    Task<string?> SaveAsync(Stream image, CancellationToken ct);

    /// <summary>Null when the file is missing.</summary>
    Stream? Open(string fileName);
}
