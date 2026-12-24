using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Byohar.Api.Services.Invitations;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Invitations.Artwork;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Features.ShagunBook;
using Byohar.Domain.Entities.Invitations;
using SkiaSharp;
using Xunit;

namespace Byohar.Tests;

/// <summary>The printer's two files, made as real PDFs. BYOHAR_PRESS names a folder to keep them in, and adds the starter designs (they need the internet).</summary>
public class BookPressTests(ChromeFixture chrome) : IClassFixture<ChromeFixture>
{
    private static readonly DateTime Day = new(2027, 2, 10);
    private static string? Folder => Environment.GetEnvironmentVariable("BYOHAR_PRESS") is { Length: > 0 } f ? Directory.CreateDirectory(f).FullName : null;

    private static byte[] Photo(int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(color);
        return bitmap.Encode(SKEncodedImageFormat.Jpeg, 80).ToArray();
    }

    private static readonly Dictionary<string, byte[]> Stored = new()
    {
        ["wide.jpg"] = Photo(1600, 1066, SKColors.SteelBlue), ["tall.jpg"] = Photo(1366, 2048, SKColors.Teal), ["small.jpg"] = Photo(320, 240, SKColors.Coral),
    };

    private static List<BookPhoto> Photos(int count) => Enumerable.Range(0, count).Select(i => (i % 3) switch
    {
        0 => new BookPhoto(Guid.NewGuid(), "wide.jpg", 1600, 1066, "हल्दी </script><script>alert(1)</script>"),
        1 => new BookPhoto(Guid.NewGuid(), "tall.jpg", 1366, 2048, null),
        _ => new BookPhoto(Guid.NewGuid(), "small.jpg", 320, 240, "Mehndi"),
    }).ToList();

    private static ShagunBookModel Model(CardLanguage language, int entries) => ShagunBookBuilder.Build("Aarav & Ananya",
        Enumerable.Range(1, entries).Select(i => new BookSource($"Ramesh Verma {i}", "Friend", "Jaipur", null, "VIP Night", i * 101,
            i % 4 == 0 ? "Silver dinner set" : null, null, Day.AddMinutes(i)) { Family = Guid.NewGuid(), NameHi = $"रमेश वर्मा {i}", CityHi = "जयपुर" }).ToList(),
        [new("VIP Night", Day, "Jaipur", "वीआईपी नाइट")], Day, language: language);

    private static async Task<InvitationDesign> Design(string key, DiskDesignFiles files)
    {
        if (key == "artwork")
        {
            var art = ArtworkPaper.Start(DesignKind.ShagunBook);
            var picture = (await files.SavePictureAsync(new MemoryStream(ArtworkTests.Png(1240, 1754, SKColors.Ivory, SKColors.Maroon)), default))!.File;
            foreach (var page in art.Pages.Values) page.Picture = picture;
            var code = ArtworkCode.Of(DesignKind.ShagunBook, art);
            return new InvitationDesign(code.Html, code.Css, code.Script, "", null) { Files = DesignFiles.Embedded(files) };
        }
        string Read(string file, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "Byohar.Api", "Invitations", "Starters", key, file));
        return new InvitationDesign(Read("book.html"), Read("style.css"), Read("script.js"), "", null);
    }

    private static int Sized(byte[] pdf, double width, double height) => Regex.Matches(Encoding.Latin1.GetString(pdf), @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)")
        .Count(m => Math.Abs(double.Parse(m.Groups[1].Value) * 25.4 / 72 - width) < .5 && Math.Abs(double.Parse(m.Groups[2].Value) * 25.4 / 72 - height) < .5);

    public static TheoryData<string, CardLanguage, int, int> Books()
    {
        var all = new TheoryData<string, CardLanguage, int, int> { { "artwork", CardLanguage.Hindi, 1, 5 }, { "artwork", CardLanguage.English, 26, 60 } };
        if (Folder == null) return all;
        foreach (var key in new[] { "book-royal", "book-ivory" })
            foreach (var language in new[] { CardLanguage.English, CardLanguage.Hindi })
                foreach (var (entries, photos) in new[] { (1, 5), (26, 0), (500, 3) }) all.Add(key, language, entries, photos);
        return all;
    }

    [Theory]
    [MemberData(nameof(Books))]
    public Task ThePrinterGetsAFullBookAndItsCover(string key, CardLanguage language, int entries, int photos) => ArtworkTests.WithFiles(async files =>
    {
        var press = new BookPress(3, 10, 5, 4, 40, Photos(photos));
        var html = ShagunBookDocument.PressPage(await Design(key, files), Model(language, entries), press);
        Assert.DoesNotContain("<script>alert(1)", html);
        var watch = Stopwatch.StartNew();
        var made = await chrome.Renderer.DrawBookAsync(html, press, Stored.GetValueOrDefault);
        Assert.True(made.Succeeded, string.Join(" ", made.Messages ?? []));
        var book = made.Data;
        Assert.Equal(0, book.PrintedPages % 4);
        Assert.InRange(book.PrintedPages, Math.Max(40, book.OwnPages), Math.Max(40, book.OwnPages + 3));
        Assert.Equal(book.PrintedPages + 2, book.Pages.Count);
        Assert.Equal((book.PrintedPages, 2), (Sized(book.Inside, 216, 303), Sized(book.Cover, 220, 307)));
        Assert.Equal((book.PrintedPages - book.OwnPages) * 2, book.PhotoRoom);
        Assert.Equal(Math.Min(photos, book.PhotoRoom), book.Photos);
        if (Folder is not { } folder) return;
        var name = Path.Combine(folder, $"{key}-{language}-{entries}");
        await File.WriteAllBytesAsync(name + "-inside.pdf", book.Inside);
        await File.WriteAllBytesAsync(name + "-cover.pdf", book.Cover);
        foreach (var n in new[] { 0, 1, 2, book.OwnPages, book.OwnPages + 1, book.OwnPages + 3, book.Pages.Count - 2, book.Pages.Count - 1 }.Distinct().Where(n => n < book.Pages.Count))
            await File.WriteAllBytesAsync($"{name}-p{n}.jpg", book.Pages[n]);
        await File.AppendAllTextAsync(Path.Combine(folder, "log.txt"),
            $"{key} {language} {entries}: own {book.OwnPages}, printed {book.PrintedPages}, photos {book.Photos}/{book.PhotoRoom}, {watch.Elapsed.TotalSeconds:0.0} s, inside {book.Inside.Length / 1024} KB, pictures {book.Pages.Distinct().Sum(p => p.Length) / 1024} KB\n");
        // The PDFs themselves as pictures, to look at the bleed.
        foreach (var (part, pdf) in new[] { ("inside", book.Inside), ("cover", book.Cover) })
            foreach (var (page, i) in (await files.SavePdfAsync(new MemoryStream(pdf), 2, default))!.Select((p, i) => (p, i)))
                await File.WriteAllBytesAsync($"{name}-pdf-{part}{i + 1}{Path.GetExtension(page.File)}", files.Read(page.File)!);
    });

    /// <summary>A book that is already longer than promised is only rounded up; own pages alone decide the price.</summary>
    [Fact]
    public Task OnlyMissingPagesAreAdded() => ArtworkTests.WithFiles(async files =>
    {
        var press = new BookPress(0, 0, 0, 1, 1, Photos(4));
        var rounded = press with { PageMultiple = 8 };
        var more = await chrome.Renderer.DrawBookAsync(ShagunBookDocument.PressPage(await Design("artwork", files), Model(CardLanguage.English, 26), rounded), rounded, Stored.GetValueOrDefault);
        Assert.True(more.Succeeded, string.Join(" ", more.Messages ?? []));
        Assert.Equal((4, 8, 4), (more.Data.OwnPages, more.Data.PrintedPages, more.Data.Photos));
        var made = await chrome.Renderer.DrawBookAsync(ShagunBookDocument.PressPage(await Design("artwork", files), Model(CardLanguage.English, 1), press), press, Stored.GetValueOrDefault);
        Assert.True(made.Succeeded, string.Join(" ", made.Messages ?? []));
        Assert.Equal((made.Data.OwnPages, 0, 0), (made.Data.PrintedPages, made.Data.Photos, made.Data.PhotoRoom));
        Assert.Equal(2, Sized(made.Data.Cover, 210, 297));
    });

    [Fact]
    public Task AMissingPhotoStopsTheBook() => ArtworkTests.WithFiles(async files =>
    {
        var press = new BookPress(3, 10, 3, 4, 40, Photos(1));
        var made = await chrome.Renderer.DrawBookAsync(ShagunBookDocument.PressPage(await Design("artwork", files), Model(CardLanguage.English, 1), press), press, _ => null);
        Assert.Contains("photos", made.Messages[0]);
    });
}
