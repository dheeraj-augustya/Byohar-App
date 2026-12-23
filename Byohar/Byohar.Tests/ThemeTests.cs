using System.Text;
using System.Text.RegularExpressions;
using Byohar.Api.Services.Invitations;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.Printing;
using Byohar.Domain.Entities.Invitations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using SkiaSharp;
using Xunit;

namespace Byohar.Tests;

/// <summary>The Theme tab: what a theme may hold, how designs take it, sections, fonts, pictures and versions.</summary>
public class ThemeTests
{
    private static readonly string File32 = new('a', 32);

    private static DesignTheme Main(Action<DesignLook> set)
    {
        var theme = new DesignTheme();
        set(theme.Main);
        return theme;
    }

    // ───────────── What a theme may hold ─────────────

    [Theory]
    [InlineData("#fff;}</style><script>alert(1)</script>")]
    [InlineData("red")]
    [InlineData("#12345")]
    [InlineData("#123456\n")]
    [InlineData("url(https://bad.example/x)")]
    [InlineData("expression(alert(1))")]
    public void AColourIsOnlyAColour(string value)
    {
        var theme = Main(l => l.Colors = new() { ["bg"] = value });
        Assert.NotEmpty(theme.Problems());
        // Even if it got into the database, it never reaches a page.
        Assert.DoesNotContain(value.Trim(), ThemeStyle.Css(theme.Main, "", "a{color:var(--t-bg, #112233)}", false, null));
    }

    [Fact]
    public void OnlyKnownRolesFontsSizesPicturesAndSectionsAreTaken()
    {
        Assert.NotEmpty(Main(l => l.Colors = new() { ["bg;}body{display:none"] = "#112233" }).Problems());
        Assert.NotEmpty(Main(l => l.Fonts = new() { ["namesEn"] = "Comic Sans" }).Problems());
        Assert.NotEmpty(Main(l => l.Fonts = new() { ["body"] = "Jost" }).Problems());
        Assert.NotEmpty(Main(l => l.Sizes = new() { ["names"] = 400 }).Problems());
        Assert.NotEmpty(Main(l => l.Sizes = new() { ["other"] = 110 }).Problems());
        foreach (var file in new[] { "https://bad.example/a.png", "../../appsettings.json", File32 + ".svg", "x')}</style>.png", File32 + ".png\n" })
            Assert.NotEmpty(Main(l => l.Pictures = new() { ["logo"] = file }).Problems());
        Assert.NotEmpty(Main(l => l.Pictures = new() { ["page-a\"]x"] = File32 + ".png" }).Problems());
        Assert.NotEmpty(Main(l => l.Hidden = ["<script>"]).Problems());
        Assert.Empty(Main(l =>
        {
            l.Colors = new() { ["bg"] = "#112233" };
            l.Fonts = new() { ["namesHi"] = "Amita", ["namesEn"] = "Great Vibes" };
            l.Sizes = new() { ["names"] = 120 };
            l.Pictures = new() { ["page-cover"] = File32 + ".jpg", ["logo"] = File32 + ".png" };
            l.Order = ["gifts", "ledger"];
        }).Problems());
    }

    [Fact]
    public void AnEmptyThemeIsNoTheme()
    {
        Assert.Null(new DesignTheme().ToJson());
        Assert.Null(Main(l => (l.Colors, l.Sizes) = (new() { ["bg"] = " " }, new() { ["text"] = 100 })).ToJson());
        Assert.Null(DesignTheme.Read("not json"));
        Assert.Equal("", ThemeStyle.Css(DesignTheme.Read(null)?.Main, "", "", false, null));
    }

    // ───────────── Colours, fonts and sizes ─────────────

    [Fact]
    public void ShadesFollowTheChosenColour()
    {
        const string css = ":root{--gold:var(--t-metal, #c99a2e);--light:var(--t-metal-f3d98a, #f3d98a);--dark:var(--t-metal-8a6420, #8a6420)}a{color:rgba(var(--t-metal-rgb, 201, 154, 46), .4)}";
        var same = ThemeStyle.Css(Main(l => l.Colors = new() { ["metal"] = "#c99a2e" }).Main, "", css, false, null);
        Assert.Contains("--t-metal:#c99a2e;", same);
        Assert.Contains("--t-metal-rgb:201, 154, 46;", same);

        var blue = ThemeStyle.Css(Main(l => l.Colors = new() { ["metal"] = "#2e6ac9" }).Main, "", css, false, null);
        int Light(string name) => Convert.FromHexString(Regex.Match(blue, name + ":#([0-9a-f]{6})").Groups[1].Value).Sum(b => b);
        Assert.True(Light("--t-metal-8a6420") < Light("--t-metal") && Light("--t-metal") < Light("--t-metal-f3d98a"));
        var bytes = Convert.FromHexString(Regex.Match(blue, "--t-metal-f3d98a:#([0-9a-f]{6})").Groups[1].Value);
        Assert.True(bytes[2] > bytes[0], "a light blue stays blue");
    }

    [Fact]
    public void EachLanguageHasItsOwnFontAndSizesAreParts()
    {
        var look = Main(l => (l.Fonts, l.Sizes) = (new() { ["namesHi"] = "Amita", ["namesEn"] = "Great Vibes" }, new() { ["names"] = 85 })).Main;
        var hindi = ThemeStyle.Css(look, "", "", true, f => "/f/" + f);
        var english = ThemeStyle.Css(look, "", "", false, f => "/f/" + f);
        Assert.StartsWith("'Amita','Great Vibes'", Regex.Match(hindi, "--t-font-names:([^;]+);").Groups[1].Value);
        Assert.StartsWith("'Great Vibes','Amita'", Regex.Match(english, "--t-font-names:([^;]+);").Groups[1].Value);
        Assert.Contains("--t-size-names:0.85;", english);
        Assert.Contains("@font-face{font-family:'Amita'", hindi);
    }

    public static TheoryData<string, string, string> Starters => new()
    {
        { "royal/card.html", "royal/style.css", "" }, { "blush/card.html", "blush/style.css", "" }, { "midnight/card.html", "midnight/style.css", "" },
        { "print/print.html", "print/print.css", "" }, { "print/print.html", "print/print.css", "blush/print-theme.css" }, { "print/print.html", "print/print.css", "midnight/print-theme.css" },
        { "book-royal/book.html", "book-royal/style.css", "" }, { "book-ivory/book.html", "book-ivory/style.css", "" },
    };

    /// <summary>Every starter design can be changed fully from the Theme tab.</summary>
    [Theory]
    [MemberData(nameof(Starters))]
    public void EveryStarterTakesTheWholeTheme(string html, string css, string own)
    {
        var (code, style) = (PrintCardTests.Starter(html), PrintCardTests.Starter(css) + (own == "" ? "" : "\n" + PrintCardTests.Starter(own)));
        var options = ThemeStyle.Options(code, style);
        Assert.Superset(new HashSet<string> { "bg", "bg2", "text", "heading", "accent", "metal", "line" }, options.Colors.Keys.ToHashSet());
        Assert.True(options.Names && options.Text && options.Edge && options.Logo);
        Assert.Equal(DesignLook.SizeRoles.Keys, options.Sizes);
        Assert.NotEmpty(options.Pages);
        Assert.True(options.Sections.Count >= 3);
        Assert.Equal(options.Sections.Count, options.Sections.Select(s => s.Key).Distinct().Count());
        if (own.StartsWith("blush")) Assert.Equal("#fdf6f1", options.Colors["bg"]);
        // Every use names a role the theme knows, and none is left without the design's own value.
        Assert.All(Regex.Matches(style + code, @"--t-([a-z0-9]+)").Select(m => m.Groups[1].Value).Distinct(),
            r => Assert.Contains(r, DesignLook.ColorRoles.Concat(["font", "size", "margin"])));
        Assert.DoesNotMatch(@"var\(--t-[a-z0-9-]+\)", style + code);
        // Without a theme nothing of it is left in the page.
        var plain = ThemeStyle.Html(code, null, false);
        Assert.DoesNotContain("<!--section", plain);
        Assert.DoesNotContain("<!--number", plain);
        Assert.DoesNotMatch("<i data-(art|edge|logo)", plain);
    }

    // ───────────── Sections ─────────────

    private const string Parts = "top<!--section:a|A--> <h2><!--number--> A</h2><!--/section-->\n<!--section:b|B|fixed--><h2><!--number--> B</h2><!--/section--> <!--section:c|C--><h2><!--number--> C</h2><!--/section-->end";

    private static string Words(string html) => Regex.Replace(Regex.Replace(html, "<[^>]+>", " "), @"\s+", " ").Trim();

    [Fact]
    public void SectionsMoveHideAndCountAgain()
    {
        Assert.Equal("top I A II B III C end", Words(DesignSections.Apply(Parts, null, false)));
        Assert.Equal("top 1 C 2 A 3 B end", Words(DesignSections.Apply(Parts, new DesignLook { Order = ["c", "a", "b"] }, true)));
        // A fixed section can move but not go away; a key the design doesn't have changes nothing.
        Assert.Equal("top I B II C end", Words(DesignSections.Apply(Parts, new DesignLook { Hidden = ["a", "b", "zz"], Order = ["zz"] }, false)));
        Assert.Equal([("a", false), ("b", true), ("c", false)], DesignSections.Of(Parts).Select(s => (s.Key, s.Fixed)));
        Assert.Single(DesignSections.Of(Parts).Select(s => s.Group).Distinct());
    }

    [Fact]
    public void ABookWithoutGiftsAndWithSummaryLastStillHasItsLedger()
    {
        var book = ShagunBookBuilder.Sample();
        string Page(DesignLook? look) => ShagunBookDocument.Page(new InvitationDesign(PrintCardTests.Starter("book-royal/book.html"), "", "", "", null) { Look = look }, book);
        var changed = Page(new DesignLook { Hidden = ["gifts", "ledger"], Order = ["ledger", "honours", "summary"] });
        Assert.Contains("Register of gifts", Page(null));
        Assert.DoesNotContain("Register of gifts", changed);
        Assert.InRange(changed.IndexOf("Ledger page 1", StringComparison.Ordinal), 1, changed.IndexOf("Summary of blessings", StringComparison.Ordinal));
    }

    // ───────────── Pictures ─────────────

    /// <summary>The columns add up to the page at every page margin: one takes what is left, and the lines are measured from the right.</summary>
    [Fact]
    public void TheLedgerFollowsThePageMargin()
    {
        var css = PrintCardTests.Starter("book-royal/style.css");
        Assert.Matches(@"\.cols, \.line \{ display: grid; grid-template-columns: 13mm minmax\(0, 1fr\)", css);
        Assert.DoesNotContain("151.6mm", css);
    }

    [Fact]
    public void PicturesGoOnTheirPageAndNowhereElse()
    {
        const string html = "<section><i data-art=\"cover\" data-edge></i></section><section><i data-art=\"back\"></i></section><i data-logo></i>";
        var look = new DesignLook { Pictures = new() { ["page-cover"] = File32 + ".jpg" } };
        var page = ThemeStyle.Html(html, look, false);
        Assert.Single(Regex.Matches(page, "<i "));
        var css = ThemeStyle.Css(look, html, "", false, f => "/x/" + f);
        Assert.Contains($"[data-art=\"cover\"]{{background:url('/x/{File32}.jpg')", css);
        // A picture that is gone leaves the design's own background.
        Assert.DoesNotContain("url(", ThemeStyle.Css(look, html, "", false, _ => null));
    }

    private sealed class Env(string root) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = root;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "";
    }

    [Fact]
    public async Task AnUploadedPictureIsDrawnAgainWithoutWhatWasHiddenInIt()
    {
        var root = Directory.CreateTempSubdirectory("byohar-files").FullName;
        try
        {
            var files = new DiskDesignFiles(new ConfigurationBuilder().Build(), new Env(root));
            using var bitmap = new SKBitmap(1800, 600);
            bitmap.Erase(SKColors.Maroon);
            using var png = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
            var upload = png.ToArray().Concat(Encoding.ASCII.GetBytes("<script>alert('hidden')</script>")).ToArray();
            var saved = await files.SavePictureAsync(new MemoryStream(upload), default);
            Assert.NotNull(saved);
            Assert.Equal((1800, 600), (saved.Width, saved.Height));
            Assert.EndsWith(".jpg", saved.File);
            Assert.DoesNotContain("hidden", Encoding.Latin1.GetString(files.Read(saved.File)!));
            using var small = SKBitmap.Decode(files.Read(DesignFiles.Small(saved.File)));
            Assert.Equal(1400, small.Width);

            Assert.Null(await files.SavePictureAsync(new MemoryStream(Encoding.UTF8.GetBytes("<svg onload=alert(1)>")), default));
            Assert.Null(files.Read("..\\..\\appsettings.json"));
            Assert.Null(files.Read("../secret.png"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ───────────── Fonts ─────────────

    [Fact]
    public void AFontSaysItsNameAndWhetherItCanWriteHindi()
    {
        FontFile Read(string family) => FontFile.Read(PrintCardDocument.Font(DesignFonts.Find(family)!.Faces[0].File)!)!;
        foreach (var family in DesignFonts.All.Where(f => f.IsBuiltIn))
        {
            var font = Read(family.Name);
            Assert.Equal((family.Name, family.HasHindi, ".ttf", false), (family.Name, font.HasHindi, font.Extension, font.Restricted));
            Assert.NotEmpty(font.Family);
        }
        Assert.Contains("क", Read("Jost").MissingHindi);
        Assert.Equal("", Read("Tiro Devanagari Hindi").MissingHindi);
    }

    [Fact]
    public void WhatIsNotAFontIsRefused()
    {
        var real = PrintCardDocument.Font(DesignFonts.Find("Jost")!.Faces[0].File)!;
        Assert.Null(FontFile.Read(Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>")));
        Assert.Null(FontFile.Read(real[..400]));
        Assert.Null(FontFile.Read([]));
        Assert.Null(FontFile.Read([0x77, 0x4F, 0x46, 0x32, .. new byte[60]]));
        // A font whose maker forbids embedding.
        var tables = (real[4] << 8) + real[5];
        var os2 = Enumerable.Range(0, tables).Select(i => 12 + i * 16).First(at => Encoding.ASCII.GetString(real, at, 4) == "OS/2");
        var start = (real[os2 + 8] << 24) + (real[os2 + 9] << 16) + (real[os2 + 10] << 8) + real[os2 + 11];
        var locked = real.ToArray();
        (locked[start + 8], locked[start + 9]) = (0, 2);
        Assert.True(FontFile.Read(locked)!.Restricted);
    }

    // ───────────── Versions ─────────────

    [Fact]
    public void AVersionBringsBackEverything()
    {
        var design = new InvitationTemplate
        {
            Name = "Royal", AccentColor = "#112233", Html = "<p>1</p>", Css = "a{}", MessageTemplate = "Hi", PrintHtml = "<b>1</b>",
            Theme = Main(l => l.Colors = new() { ["bg"] = "#112233" }).ToJson(), IsActive = true, SortOrder = 4,
        };
        var first = SaveInvitationTemplateCommandHandler.NextVersion(design, "me", DateTime.UtcNow);
        Assert.Equal((1, 1), (first.Number, design.Version));
        (design.Html, design.Theme, design.PrintHtml, design.SortOrder) = ("<p>2</p>", null, null, 9);
        Assert.Equal(2, SaveInvitationTemplateCommandHandler.NextVersion(design, "me", DateTime.UtcNow).Number);

        // As a draft it changes only what the admin sees.
        design.DraftJson = first.ContentJson;
        Assert.Equal(("<p>2</p>", "<p>1</p>"), (DesignContent.Live(design).Html, DesignContent.Working(design).Html));
        DesignContent.Read(first.ContentJson).ApplyTo(design);
        Assert.Equal(("<p>1</p>", "<b>1</b>", "#112233", 9),
            (design.Html, design.PrintHtml, DesignTheme.Read(design.Theme)!.Main.Colors!["bg"], design.SortOrder));
    }
}

/// <summary>The admin's Test button, in a real browser.</summary>
public class FitTests(ChromeFixture chrome) : IClassFixture<ChromeFixture>
{
    [Fact]
    public async Task FindsTextThatIsCutOrRunsOffThePageAndNothingElse()
    {
        static string Page(string extra) => ShagunBookDocument.PdfPage(new InvitationDesign(
            "<main class=\"book\"><section class=\"sheet\"><h1>{{wedding.name}}</h1>" + extra + "</section></main>",
            ".sheet{position:relative;width:210mm;height:296.5mm;overflow:hidden}.w{white-space:nowrap}.c{width:30mm;height:6mm;overflow:hidden}", "", "", null),
            ShagunBookBuilder.Sample());
        var good = await chrome.Renderer.FitProblemsAsync(Page("<p>Fine</p>"), FitPage.Book);
        Assert.True(good.Succeeded, string.Join(" ", good.Messages ?? []));
        Assert.Empty(good.Data!);
        var bad = await chrome.Renderer.FitProblemsAsync(Page("<p class=\"w\">" + new string('w', 200) + "</p><p class=\"c\">These words do not fit in here at all</p>"), FitPage.Book);
        Assert.Equal(["outside", "cut"], bad.Data!.Select(p => p.Reason));
        Assert.All(bad.Data!, p => Assert.Equal("Page 1", p.Where));
    }
}
