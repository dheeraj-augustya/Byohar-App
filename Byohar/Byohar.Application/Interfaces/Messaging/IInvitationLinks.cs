namespace Byohar.Application.Interfaces.Messaging;

/// <summary>Public addresses put in invitations. They must work from a guest's phone.</summary>
public interface IInvitationLinks
{
    /// <summary>The invitation card page for one guest.</summary>
    string Invitation(string cardCode);

    /// <summary>The guest's digital card (check-in, schedule, gallery) in the guest web app.</summary>
    string Card(string cardCode);

    /// <summary>A design preview with a sample guest; with an invite code it shows that wedding's name and ceremonies.</summary>
    string Sample(Guid templateId, string? inviteCode = null);

    /// <summary>Where the admin's print preview reads the printed cards' fonts.</summary>
    string PrintFonts { get; }

    /// <summary>
    /// The full address of a design's share image. Uploaded ones are saved as "/share-images/…", so they keep
    /// working when the site's address changes; other addresses come back unchanged.
    /// </summary>
    string? ShareImage(string? url);

    /// <summary>The full address of a path on this server ("/symbols/…").</summary>
    string Full(string path);
}
