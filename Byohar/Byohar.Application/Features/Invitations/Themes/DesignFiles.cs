using System.Text.RegularExpressions;

namespace Byohar.Application.Features.Invitations.Themes;

/// <summary>Fonts and pictures uploaded for themes. Names are made by the server and never change their content.</summary>
public interface IDesignFiles
{
    /// <summary>Saves a font that <see cref="FontFile"/> has read. Returns its name.</summary>
    Task<string> SaveFontAsync(byte[] font, string extension, CancellationToken ct);

    /// <summary>
    /// Reads the picture and writes it again as a new file, so nothing hidden in the upload is kept; also a small copy
    /// for screens. Null when it isn't a picture we can read.
    /// </summary>
    Task<DesignPicture?> SavePictureAsync(Stream picture, CancellationToken ct);

    /// <summary>
    /// The pages of a designer's PDF as pictures, at the sharpness print needs. Null when it isn't a PDF we can read or
    /// it has a password.
    /// </summary>
    Task<List<DesignPicture>?> SavePdfAsync(Stream pdf, int mostPages, CancellationToken ct);

    /// <summary>Null when there is no such file.</summary>
    byte[]? Read(string fileName);

    void Delete(string fileName);
}

public record DesignPicture(string File, int Width, int Height);

public static partial class DesignFiles
{
    [GeneratedRegex(@"\A[0-9a-f]{32}(-s)?\.(png|jpg)\z")]
    private static partial Regex Picture();

    [GeneratedRegex(@"\A[0-9a-f]{32}\.(ttf|otf|woff2)\z")]
    private static partial Regex Font();

    public static bool IsPicture(string name) => Picture().IsMatch(name);
    public static bool IsFont(string name) => Font().IsMatch(name);

    /// <summary>The copy for screens: "ab….jpg" to "ab…-s.jpg".</summary>
    public static string Small(string picture) => picture.Contains("-s.") ? picture : picture.Replace(".", "-s.");

    public static string ContentType(string name) => Path.GetExtension(name) switch
    {
        ".png" => "image/png", ".jpg" => "image/jpeg", ".otf" => "font/otf", ".woff2" => "font/woff2", _ => "font/ttf",
    };

    /// <summary>For pages that must work without loading anything: PDFs, the Drive backup and the admin's preview.</summary>
    /// <param name="small">Pictures at screen size, so the preview stays quick.</param>
    public static Func<string, string?> Embedded(IDesignFiles files, bool small = false) => name =>
    {
        var bytes = PrintCardDocument.Font(name) ?? files.Read(small && IsPicture(name) ? Small(name) : name);
        return bytes == null ? null : $"data:{ContentType(name)};base64,{Convert.ToBase64String(bytes)}";
    };

    /// <summary>For the guest's card: addresses on our own server, which phones keep.</summary>
    public static Func<string, string?> Linked(Func<string, string> full) => name =>
        IsPicture(name) ? full("/design-files/" + Small(name)) : full((IsFont(name) ? "/design-files/" : "/print-fonts/") + name);
}
