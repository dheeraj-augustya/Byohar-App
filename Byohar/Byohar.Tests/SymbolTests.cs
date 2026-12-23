using System.Text;
using Byohar.Api.Services.Symbols;
using Byohar.Application.Features.Symbols;
using Byohar.Domain.Entities.Invitations;
using SkiaSharp;
using Xunit;

namespace Byohar.Tests;

public class SymbolTests
{
    private static (CleanSvg? Svg, string? Error) Clean(string body, string root = "viewBox=\"0 0 100 100\"") =>
        SvgCleaner.Clean(Encoding.UTF8.GetBytes($"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" {root}>{body}</svg>"));

    [Fact]
    public void Everything_that_is_not_drawing_is_removed()
    {
        var (svg, error) = Clean("""
            <script>alert(1)</script><style>@import url(https://evil.test/a.css); .a{fill:#123456;background:url(https://evil.test/b)}</style>
            <foreignObject><body xmlns="http://www.w3.org/1999/xhtml"><img src="x" onerror="alert(1)"/></body></foreignObject>
            <a xlink:href="javascript:alert(1)"><path class="a" onclick="alert(1)" d="M0 0L9 9"/></a>
            <rect width="9" height="9" fill="url(https://evil.test/c#d)" style="stroke:expression(alert(1));stroke-width:2"/>
            <animate attributeName="href" to="javascript:alert(1)"/><set attributeName="onload" to="alert(1)"/>
            """, "viewBox=\"0 0 100 100\" onload=\"alert(1)\"");
        Assert.Null(error);
        foreach (var bad in new[] { "script", "alert", "evil", "http", "onclick", "onload", "foreignObject", "img", "href", "style", "animate", "<set", "<a" })
            Assert.DoesNotContain(bad, svg!.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("d=\"M0 0L9 9\"", svg!.Markup);
        foreach (var told in new[] { "script", "foreignObject", "link", "onclick", "onload", "outside file" }) Assert.Contains(told, svg.Removed);
    }

    [Theory]
    [InlineData("<image href=\"https://evil.test/a.png\"/>", "a picture")]
    [InlineData("<use href=\"#a\"/>", "linked copies")]
    [InlineData("<text>Om</text>", "text")]
    [InlineData("<g/>", "no visible drawing")]
    public void A_drawing_that_would_change_silently_is_refused(string body, string why) => Assert.Contains(why, Clean(body).Error);

    [Theory]
    [InlineData("<!DOCTYPE svg [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]><svg viewBox=\"0 0 9 9\"><path d=\"&x;\"/></svg>")]
    [InlineData("<html><body/></html>")]
    [InlineData("<svg viewBox=\"0 0 9 9\"><path></svg>")]
    [InlineData("<svg><path d=\"M0 0\"/></svg>")]
    public void Other_or_broken_files_are_refused(string file)
    {
        var (svg, error) = SvgCleaner.Clean(Encoding.UTF8.GetBytes(file));
        Assert.Null(svg);
        Assert.NotNull(error);
    }

    [Fact]
    public void One_colour_takes_the_cards_colour_and_several_stay()
    {
        var one = Clean("<path d=\"M0 0h9v9z\"/><circle r=\"3\" style=\"fill:#000\"/>").Svg!;
        Assert.False(one.HasOwnColors);
        Assert.Contains("currentColor", one.Markup);
        Assert.DoesNotContain("#000", one.Markup);
        Assert.StartsWith("<svg class=\"symbol foil\" viewBox=\"0 0 100 100\"", one.Markup);

        var two = Clean("<path fill=\"red\" d=\"M0 0h9v9z\"/><circle r=\"3\" fill=\"#0f0\"/>").Svg!;
        Assert.True(two.HasOwnColors);
        Assert.Contains("fill=\"red\"", two.Markup);
        Assert.DoesNotContain("foil", two.Markup);
        Assert.Contains("viewBox=\"0 0 300 200\"", Clean("<path d=\"M0 0h9\"/>", "width=\"300px\" height=\"200\"").Svg!.Markup);
    }

    [Fact]
    public void Linked_gradients_keep_their_colours()
    {
        var svg = Clean("""
            <defs><linearGradient id="a"><stop offset="0" stop-color="#ff0000"/><stop offset="1" style="stop-color:#00ff00"/></linearGradient>
            <linearGradient id="b" x1="5" xlink:href="#a"/></defs><path fill="url(#b)" d="M0 0h9v9z"/>
            """).Svg!;
        Assert.True(svg.HasOwnColors);
        Assert.Equal(2, svg.Markup.Split("#ff0000").Length - 1);
        Assert.Contains("x1=\"5\"", svg.Markup);
        Assert.Matches("fill=\"url\\(#s[0-9a-f]{8}-b\\)\"", svg.Markup);
        Assert.Empty(svg.Removed);
    }

    [Fact]
    public void Cleaning_a_clean_file_again_changes_nothing_that_is_seen()
    {
        var first = Clean("<path d=\"M0 0h9v9z\"/>").Svg!;
        var second = SvgCleaner.Clean(Encoding.UTF8.GetBytes(first.Markup)).Svg!;
        Assert.False(second.HasOwnColors);
        Assert.Contains(first.Markup[first.Markup.IndexOf("<g", StringComparison.Ordinal)..^"</svg>".Length], second.Markup);
    }

    [Fact]
    public void The_six_starter_symbols_are_ready_for_gold()
    {
        var all = StarterSymbolSeeder.Create(DateTime.UtcNow);
        Assert.Equal(["गणेश जी", "राधा कृष्ण", "शिव जी", "राम सीता", "शिव पार्वती", "कलश"], all.Select(s => s.NameHi));
        Assert.All(all, s =>
        {
            Assert.False(s.HasOwnColors);
            Assert.Contains("stroke-width=\"2.6\"", s.Svg);
            Assert.StartsWith("॥ ", s.BlessingHi);
            Assert.Equal(s.BlessingHi, s.BlessingEn);
        });
        Assert.Equal(SymbolCategory.Neutral, all[^1].Category);
    }

    private static byte[] Picture(int width, int height, SKColor background, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(background);
        using var paint = new SKPaint { Color = SKColors.Crimson };
        surface.Canvas.DrawRect(width / 4f, height / 4f, width / 2f, height / 2f, paint);
        using var image = surface.Snapshot();
        return image.Encode(format, 90).ToArray();
    }

    [Fact]
    public void A_picture_must_be_a_large_transparent_png()
    {
        var (print, web, error) = SymbolPicture.Read(Picture(2000, 1000, SKColors.Transparent));
        Assert.Null(error);
        using var printed = SKBitmap.Decode(print);
        using var small = SKBitmap.Decode(web);
        Assert.Equal((1500, 750), (printed.Width, printed.Height));
        Assert.Equal((520, 260), (small.Width, small.Height));
        Assert.Equal(0, small.GetPixel(2, 2).Alpha);

        Assert.Contains("1499", SymbolPicture.Read(Picture(1499, 900, SKColors.Transparent)).Error);
        Assert.Contains("transparent", SymbolPicture.Read(Picture(1500, 900, SKColors.White)).Error);
        Assert.False(SymbolPicture.IsPng(Picture(1500, 900, SKColors.White, SKEncodedImageFormat.Jpeg)));
    }
}
