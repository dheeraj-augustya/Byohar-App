using System.Text;
using Byohar.Api.Services.Invitations;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Invitations.Artwork;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.Printing;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using SkiaSharp;
using Xunit;

namespace Byohar.Tests;

/// <summary>Designs made from a designer's pictures: what a box may hold, the code made from them, PDFs as pictures, and real pages.</summary>
public class ArtworkTests(ChromeFixture chrome) : IClassFixture<ChromeFixture>
{
    private static readonly string Picture = new string('a', 32) + ".jpg";
    private const DesignKind Card = DesignKind.Invitation, Book = DesignKind.ShagunBook;

    private static DesignArtwork Ready(DesignKind kind, string? picture = null)
    {
        var art = ArtworkPaper.Start(kind);
        art.Pages[kind == Card ? "front" : "cover"].Picture = picture ?? Picture;
        return art;
    }

    private static DesignArtwork With(Action<ArtworkBox> change)
    {
        var art = Ready(Card);
        change(art.Pages["front"].Boxes[0]);
        return art;
    }

    // ───────────── What it may hold ─────────────

    public static TheoryData<string> Attacks => new()
    {
        "#fff}</style><script>alert(1)</script>", "url(https://bad.example/x)", "red;background:url(//bad.example)", "#112233\n", "'};*{}",
    };

    [Theory]
    [MemberData(nameof(Attacks))]
    public void NoValueCanAddCodeOrAnAddress(string bad)
    {
        var tries = new Action<ArtworkBox>[] { b => b.Color = bad, b => b.Font = bad, b => b.FontHi = bad, b => b.Align = bad, b => b.Vertical = bad, b => b.Shows = bad };
        foreach (var change in tries)
        {
            var art = With(change);
            Assert.NotEmpty(art.Problems(Card));
            // Even if it got into the database, it never reaches a page.
            var code = ArtworkCode.Of(Card, art);
            Assert.DoesNotContain(bad.Trim(), code.Html + code.Css + code.PrintHtml + code.PrintCss);
        }
        foreach (var file in new[] { bad, "https://bad.example/a.png", "../../appsettings.json", new string('a', 32) + ".svg", new string('a', 32) + "-s.jpg" })
        {
            var art = Ready(Card, file);
            Assert.NotEmpty(art.Problems(Card));
            Assert.DoesNotContain(file, ArtworkCode.Of(Card, art).PrintCss);
        }
        var page = Ready(Card);
        page.Pages["front"].Color = bad;
        Assert.NotEmpty(page.Problems(Card));
        Assert.DoesNotContain(bad.Trim(), ArtworkCode.Of(Card, page).Css);
        page.Pages[bad] = new ArtworkPage();
        Assert.Contains("Artwork: unknown page.", page.Problems(Card));
    }

    [Fact]
    public void BoxesStayInsideThePageAndHaveReadableText()
    {
        foreach (var change in new Action<ArtworkBox>[] { b => b.X = 60, b => b.X = -4, b => b.Y = 175, b => b.W = 1, b => b.W = decimal.MaxValue / 2, b => b.Size = 6, b => b.Size = 500, b => b.Font = "Comic Sans",
            b => { b.Shows = "text"; b.Text = " "; }, b => { b.Shows = "text"; b.Text = new string('x', 301); }, b => b.Shows = "ledger", b => b.Shows = "" })
            Assert.Single(With(change).Problems(Card));
        Assert.Empty(Ready(Card).Problems(Card));
        Assert.Empty(Ready(Book).Problems(Book));
        Assert.Empty(new DesignArtwork { Pages = null! }.Problems(Card));
        Assert.NotEmpty(new DesignArtwork { Pages = new() { ["front"] = new() { Boxes = [null!] } } }.Problems(Card));
    }

    [Fact]
    public void TypedWordsAreOnlyWords()
    {
        var art = With(b => (b.Shows, b.Text, b.TextHi) = ("text", "<img src=x onerror=alert(1)> {{links.card}}\n{{{symbol}}}", "शुभ"));
        Assert.Empty(art.Problems(Card));
        var code = ArtworkCode.Of(Card, art);
        Assert.Empty(Placeholders.Validate(code.PrintHtml!, InvitationModels.Sample().ToJson(), PrintCardDocument.Drawings));
        var page = PrintCardDocument.Page(code.PrintHtml!, code.PrintCss!, InvitationModels.Sample(), "http://x", false);
        Assert.DoesNotContain("<img src=x", page);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt; &#123;&#123;links.card&#125;&#125;<br>", page);
    }

    [Fact]
    public void BeforePublishingItNeedsItsMainPictureAndTheLedgerTable()
    {
        Assert.Empty(Ready(Card).Missing(Card));
        Assert.Empty(Ready(Book).Missing(Book));
        Assert.Single(ArtworkPaper.Start(Card).Missing(Card));
        var book = Ready(Book);
        book.Pages["ledger"].Boxes.RemoveAll(b => b.Shows == "ledger");
        book.Pages["gifts"].Hidden = true;
        book.Pages["gifts"].Boxes.Clear();
        Assert.Equal(["Ledger: add the “Table of blessings” box before you publish."], book.Missing(Book));
        book.Pages["ledger"].Hidden = true;
        Assert.Contains("Ledger: this page can't be left out.", book.Problems(Book));
    }

    [Theory]
    [InlineData(Card)]
    [InlineData(Book)]
    public void EveryFieldWorksWithRealData(DesignKind kind)
    {
        foreach (var page in ArtworkPaper.Of(kind).Pages)
            foreach (var field in page.Fields)
            {
                var art = Ready(kind);
                art.Pages[page.Key].Boxes = [new() { Shows = field.Key, X = 1, Y = 1, W = Math.Max(30, field.LeastWidth), H = Math.Max(20, field.LeastHeight), Size = 10, Text = "Hello" }];
                Assert.Empty(art.Problems(kind));
                var code = ArtworkCode.Of(kind, art);
                var sample = kind == Book ? ShagunBookBuilder.Sample().ToJson() : InvitationModels.Sample().ToJson();
                Assert.Empty(Placeholders.Validate(code.Html, sample, InvitationDocument.Drawings));
                Assert.Empty(Placeholders.Validate(code.PrintHtml ?? "", sample, PrintCardDocument.Drawings));
            }
    }

    [Fact]
    public void AVersionKeepsTheArtwork()
    {
        var design = new InvitationTemplate { Name = "Art", Artwork = Ready(Card).ToJson() };
        var version = SaveInvitationTemplateCommandHandler.NextVersion(design, "me", DateTime.UtcNow);
        design.Artwork = null;
        DesignContent.Read(version.ContentJson).ApplyTo(design);
        Assert.Equal(Picture, DesignArtwork.Read(design.Artwork)!.Pages["front"].Picture);
        Assert.Null(DesignArtwork.Read("{broken"));
    }

    // ───────────── Files ─────────────

    private sealed class Env(string root) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = root;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "";
    }

    /// <summary>What a designer would send: a frame and flowers, drawn at print size.</summary>
    private static void Draw(SKCanvas canvas, float width, float height, SKColor paper, SKColor ink)
    {
        canvas.Clear(paper);
        using var line = new SKPaint { Color = ink, IsStroke = true, StrokeWidth = width / 130, IsAntialias = true };
        using var fill = new SKPaint { Color = ink.WithAlpha(70), IsAntialias = true };
        canvas.DrawRect(width * .06f, height * .045f, width * .88f, height * .91f, line);
        foreach (var (x, y) in new[] { (0f, 0f), (1f, 0f), (0f, 1f), (1f, 1f) })
            for (var i = 0; i < 9; i++)
                canvas.DrawCircle(x * width + (x == 0 ? 1 : -1) * width * .03f * i, y * height + (y == 0 ? 1 : -1) * width * .03f * (8 - i), width * .05f, fill);
    }

    internal static byte[] Png(int width, int height, SKColor paper, SKColor ink)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        Draw(surface.Canvas, width, height, paper, ink);
        return surface.Snapshot().Encode(SKEncodedImageFormat.Png, 90).ToArray();
    }

    internal static async Task WithFiles(Func<DiskDesignFiles, Task> use)
    {
        var root = Directory.CreateTempSubdirectory("byohar-art").FullName;
        try { await use(new DiskDesignFiles(new ConfigurationBuilder().Build(), new Env(root))); }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public Task ADesignersPdfBecomesSharpPictures() => WithFiles(async files =>
    {
        using var pdf = new MemoryStream();
        using (var document = SKDocument.CreatePdf(pdf))
        {
            foreach (var color in new[] { SKColors.Maroon, SKColors.Navy, SKColors.Green })
            {
                Draw(document.BeginPage(377, 521), 377, 521, SKColors.Ivory, color); // 133 × 183.8 mm
                document.EndPage();
            }
            document.Close();
        }
        var bytes = pdf.ToArray();
        var pages = await files.SavePdfAsync(new MemoryStream(bytes), 2, default);
        Assert.Equal(2, pages!.Count);
        // 300 dots per inch and more.
        Assert.True(pages[0].Height >= 183.8 / 25.4 * 300, pages[0].Height.ToString());
        using var first = SKBitmap.Decode(files.Read(pages[0].File));
        var edge = first.GetPixel((int)(first.Width * .06f), first.Height / 2);
        Assert.InRange(edge.Red, 100, 160);
        Assert.InRange(edge.Green, 0, 40);

        Assert.Null(await files.SavePdfAsync(new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.7 broken")), 5, default));
        Assert.Null(await files.SavePdfAsync(new MemoryStream(Encoding.ASCII.GetBytes("<html>")), 5, default));
        // Half a file: refused or repaired, but never an error page.
        await files.SavePdfAsync(new MemoryStream(bytes[..(bytes.Length / 2)]), 5, default);
    });

    // ───────────── Real pages ─────────────

    private static string? Folder => Environment.GetEnvironmentVariable("BYOHAR_ARTWORK") is { Length: > 0 } f ? Directory.CreateDirectory(f).FullName : null;

    /// <summary>Two weddings, one picture and five boxes, in both languages: the same design for all of them.</summary>
    [Fact]
    public Task OnePictureAndFiveBoxesWorkForTwoWeddings() => WithFiles(async files =>
    {
        var saved = await files.SavePictureAsync(new MemoryStream(Png(1571, 2171, SKColors.Ivory, SKColors.Maroon)), default);
        var art = Ready(Card, saved!.File);
        Assert.Equal(5, art.Pages["front"].Boxes.Count);
        var code = ArtworkCode.Of(Card, art);
        var embedded = DesignFiles.Embedded(files);
        List<Event> Functions(int count, string place) => Enumerable.Range(0, count).Select(i => new Event
        {
            Title = new[] { "Haldi", "Sangeet", "Shubh Vivah", "Reception" }[i], Date = DateTime.UtcNow.Date.AddDays(30 + i), StartTime = new TimeOnly(10 + i, 0), Location = place, IsActive = true,
        }).ToList();
        var weddings = new (string Key, string En, string Hi, List<Event> Functions, string Place)[]
        {
            ("short", "Om & Uma", "ओम संग उमा", Functions(1, "Jaipur"), ""),
            ("long", "Raghavendra Pratap & Mahalakshmi Devi", "राघवेंद्र प्रताप संग महालक्ष्मी देवी", Functions(4, "Shri Radhakrishna Mangal Karyalaya, Station Road, Bulandshahr"), ""),
        };
        foreach (var w in weddings)
            foreach (var language in new[] { CardLanguage.English, CardLanguage.Hindi })
            {
                var hindi = language == CardLanguage.Hindi;
                var model = InvitationModels.Sample(hindi ? w.Hi : w.En, w.Functions, hostFamily: hindi ? "वर्मा परिवार" : "Verma Parivar", contact: "98765 43210", language: language);
                var print = PrintCardDocument.Page(code.PrintHtml!, code.PrintCss!, model, chrome.Renderer.FontBaseUrl, false, files: embedded);
                Assert.Contains(System.Net.WebUtility.HtmlEncode(hindi ? w.Hi : w.En), print);
                var pdf = await chrome.Renderer.RenderAsync(print);
                Assert.True(pdf.Succeeded, $"{w.Key} {language}: {string.Join(" ", pdf.Messages ?? [])}");
                var web = InvitationDocument.Page(new InvitationDesign(code.Html, code.Css, code.Script, "", null) { Files = embedded }, model);
                Assert.Contains("id=\"doors\"", web);
                Assert.DoesNotContain(ThemeStyle.FileMark, print + web);
                foreach (var (page, kind) in new[] { (print, FitPage.Print), (web, FitPage.Card) })
                {
                    var fit = await chrome.Renderer.FitProblemsAsync(page, kind);
                    Assert.True(fit.Succeeded, string.Join(" ", fit.Messages ?? []));
                    Assert.Empty(fit.Data!);
                }
                if (Folder is not { } folder) continue;
                var name = Path.Combine(folder, $"{w.Key}-{(hindi ? "hi" : "en")}");
                await File.WriteAllBytesAsync($"{name}-print.pdf", pdf.Data!);
                await File.WriteAllTextAsync($"{name}-web.html", web);
            }
    });

    [Fact]
    public async Task ACardWithTooMuchTextIsNotPrinted()
    {
        var art = Ready(Card);
        var box = art.Pages["right"].Boxes.First(b => b.Shows == "functions");
        (box.H, box.W) = (30, 40);
        var code = ArtworkCode.Of(Card, art);
        var pdf = await chrome.Renderer.RenderAsync(PrintCardDocument.Page(code.PrintHtml!, code.PrintCss!, InvitationModels.Sample(), chrome.Renderer.FontBaseUrl, false));
        Assert.Equal(PrintCardDocument.TooLongMessage, Assert.Single(pdf.Messages));
    }

    /// <summary>0, 1, 26 and 500 entries, long names, Hindi and English: every page A4 and no text cut.</summary>
    [Theory]
    [InlineData(CardLanguage.English)]
    [InlineData(CardLanguage.Hindi)]
    public Task ABookFromArtworkIsAProperPdf(CardLanguage language) => WithFiles(async files =>
    {
        var art = Ready(Book, (await files.SavePictureAsync(new MemoryStream(Png(2480, 3508, SKColors.Maroon, SKColors.Gold)), default))!.File);
        var paper = (await files.SavePictureAsync(new MemoryStream(Png(2480, 3508, SKColors.Ivory, SKColors.Goldenrod)), default))!.File;
        foreach (var page in new[] { "summary", "ledger", "gifts", "last" }) art.Pages[page].Picture = paper;
        foreach (var box in art.Pages["cover"].Boxes) box.Color = "#f3d98a";
        Assert.Empty(art.Problems(Book));
        var code = ArtworkCode.Of(Book, art);
        var design = new InvitationDesign(code.Html, code.Css, code.Script, "", null) { Files = DesignFiles.Embedded(files) };
        var hindi = language == CardLanguage.Hindi;
        var day = new DateTime(2027, 2, 10);
        ShagunBookModel Of(int entries, bool long_ = false) => ShagunBookBuilder.Build(
            hindi ? (long_ ? "राघवेंद्र प्रताप नारायण सिंह संग महालक्ष्मी चंद्रशेखरी देवी" : "आरव संग अनन्या") : long_ ? "Raghavendra Pratap Narayan Singh & Mahalakshmi Chandrashekhari Devi" : "Aarav & Ananya",
            Enumerable.Range(1, entries).Select(i => new BookSource(long_ ? "Shriman Raghavendra Pratap Narayan Singh Chaudhary evam Samast Parivar" : $"Ramesh Verma {i}", "Friend", "Jaipur", null, i % 2 == 0 ? "VIP Night" : "DJ Sangeet",
                i % 7 == 0 ? 0 : i * 101, long_ || i % 4 == 0 || i % 7 == 0 ? "Silver dinner set, Banarasi saree, gold chain" : null, null, day.AddMinutes(i))
            {
                Family = Guid.NewGuid(), NameHi = long_ ? "श्रीमान राघवेंद्र प्रताप नारायण सिंह चौधरी एवं समस्त परिवार" : $"रमेश वर्मा {i}", CityHi = "जयपुर", GiftsHi = "चाँदी का डिनर सेट, बनारसी साड़ी, सोने की चेन",
                CeremonyHi = i % 2 == 0 ? "वीआईपी नाइट" : "डीजे संगीत",
            }).ToList(),
            [new("VIP Night", day, "Jaipur", "वीआईपी नाइट"), new("DJ Sangeet", day.AddDays(1), "Jaipur", "डीजे संगीत")], day, language: language);
        var books = new Dictionary<string, ShagunBookModel> { ["0"] = Of(0), ["1"] = Of(1), ["26"] = Of(26), ["long"] = Of(40, true), ["500"] = Of(500) };
        await Task.WhenAll(books.Select(async b =>
        {
            var html = ShagunBookDocument.PdfPage(design, b.Value);
            var pdf = await chrome.Renderer.RenderBookAsync(html);
            Assert.True(pdf.Succeeded, $"{b.Key}: {string.Join(" ", pdf.Messages ?? [])}");
            Assert.InRange(pdf.Data!.Length, 1000, 25_000_000); // the picture is stored once, not on every page
            var fit = await chrome.Renderer.FitProblemsAsync(html, FitPage.Book);
            Assert.True(fit.Succeeded, string.Join(" ", fit.Messages ?? []));
            Assert.True(fit.Data!.Count == 0, $"{b.Key}: {string.Join("; ", fit.Data.Take(4))}");
            if (Folder is { } folder) await File.WriteAllBytesAsync(Path.Combine(folder, $"book-{(hindi ? "hi" : "en")}-{b.Key}.pdf"), pdf.Data);
        }));
    });
}
