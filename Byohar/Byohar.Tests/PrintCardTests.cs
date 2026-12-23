using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations;
using Byohar.Domain.Entities.Invitations;
using Byohar.Infrastructure.Services.Printing;
using Byohar.Shared.Wrapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Byohar.Tests;

public sealed class ChromeFixture : IAsyncLifetime
{
    public ChromePrintPdfRenderer Renderer { get; } =
        new(new ConfigurationBuilder().Build(), NullLogger<ChromePrintPdfRenderer>.Instance);

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await Renderer.DisposeAsync();
}

/// <summary>Makes real PDFs of the starter designs, so it needs Chrome. PRINT_TEST_OUT keeps the files.</summary>
public class PrintCardTests(ChromeFixture chrome) : IClassFixture<ChromeFixture>
{
    private static readonly string Html = Starter("print/print.html");

    [Theory]
    [InlineData("one-name", "royal", "Ananya", 4, null, null)]
    [InlineData("two-names", "royal", "Aarav & Ananya", 4, null, null)]
    [InlineData("blush", "blush", "Aarav & Ananya", 3, null, null)]
    [InlineData("midnight", "midnight", "Aarav & Ananya", 3, null, null)]
    [InlineData("long-name", "royal", "Venkatanarasimharajuvaripeta Subramaniam & Maharajakumari Ananyalakshmi", 3, null, null)]
    [InlineData("hindi", "royal", "आरव & अनन्या", 1, "शर्मा परिवार", "+91 98765 43210")]
    [InlineData("hindi-midnight", "midnight", "आरव & अनन्या", 3, null, null)]
    public async Task MakesTwoPagesOfTheCardSizeWithEmbeddedFonts(string file, string design, string names, int functions,
        string? host, string? contact)
    {
        var result = await Render(design, names, functions, host, contact);
        Assert.True(result.Succeeded, string.Join(" ", result.Messages ?? []));
        if (Environment.GetEnvironmentVariable("PRINT_TEST_OUT") is { Length: > 0 } folder)
            await File.WriteAllBytesAsync(Path.Combine(folder, file + ".pdf"), result.Data);

        // The renderer itself refuses any other page count or size.
        var pdf = Encoding.Latin1.GetString(result.Data);
        Assert.Contains("/FontFile2", pdf);
        // The Hindi font has no bold, so Chrome draws bold Hindi as embedded outlines (Type3). Nothing else may be.
        if (host == null && !names.Any(c => c is >= '\u0900' and <= '\u097F')) Assert.DoesNotContain("/Type3", pdf);
        var fonts = Regex.Matches(pdf, @"/FontName /[A-Z]{6}\+(\w+)").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Contains(fonts, f => f.StartsWith("CormorantGaramond"));
        Assert.Contains(fonts, f => f.StartsWith("TiroDevaHindi"));
        Assert.All(fonts, f => Assert.Matches("^(CormorantGaramond|GreatVibes|Jost|TiroDevaHindi|Amita)", f));
    }

    /// <summary>A card in Hindi: only our Hindi fonts, no drawn-on bold, nothing in English.</summary>
    [Theory]
    [InlineData("royal")]
    [InlineData("blush")]
    [InlineData("midnight")]
    public async Task AHindiCardIsMadeWithTheHindiFont(string design)
    {
        var model = Model("आरव संग अनन्या", 4, "शर्मा परिवार", "+91 98765 43210", CardLanguage.Hindi);
        var page = PrintCardDocument.Page(Html, Css(design), model, chrome.Renderer.FontBaseUrl, preview: false);
        Assert.Contains("<html lang=\"hi\">", page);
        Assert.DoesNotMatch("[A-Za-z]{2}", CardWords.Of(page));
        var result = await chrome.Renderer.RenderAsync(page);
        Assert.True(result.Succeeded, string.Join(" ", result.Messages ?? []));
        if (Environment.GetEnvironmentVariable("PRINT_TEST_OUT") is { Length: > 0 } folder)
            await File.WriteAllBytesAsync(Path.Combine(folder, $"hi-{design}.pdf"), result.Data);
        var pdf = Encoding.Latin1.GetString(result.Data);
        Assert.DoesNotContain("/Type3", pdf);
        var fonts = Regex.Matches(pdf, @"/FontName /[A-Z]{6}\+(\w+)").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.All(fonts, f => Assert.Matches("^(TiroDevaHindi|Amita)", f));
        Assert.Contains(fonts, f => f.StartsWith("Amita"));
    }

    /// <summary>The customer's preview: two pictures of the finished card, and the same "too long" answer as the PDF.</summary>
    [Fact]
    public async Task ThePreviewIsTwoPicturesOfTheFinishedSize()
    {
        string Page(int functions) => PrintCardDocument.Page(Html, Css("royal"), Model("Aarav & Ananya", functions, null, null), chrome.Renderer.FontBaseUrl, preview: false);
        var pictures = await chrome.Renderer.PicturesAsync(Page(4));
        Assert.True(pictures.Succeeded, string.Join(" ", pictures.Messages ?? []));
        Assert.Equal(2, pictures.Data.Count);
        Assert.All(pictures.Data, p => Assert.Equal([0xFF, 0xD8, 0xFF], p[..3]));
        if (Environment.GetEnvironmentVariable("PRINT_TEST_OUT") is { Length: > 0 } folder)
            for (var n = 0; n < 2; n++) await File.WriteAllBytesAsync(Path.Combine(folder, $"preview-{n}.jpg"), pictures.Data[n]);
        Assert.Contains(PrintCardDocument.TooLongMessage, (await chrome.Renderer.PicturesAsync(Page(12))).Messages);
    }

    /// <summary>The two files of a gold foil card: no foil in one, only black foil in the other.</summary>
    [Theory]
    [InlineData("nofoil")]
    [InlineData("foilonly")]
    [InlineData("noguest")]
    public async Task EachPrinterFileIsMade(string look)
    {
        var page = PrintCardDocument.Page(Html, Css("royal"), Model("आरव & अनन्या", 3, null, null), chrome.Renderer.FontBaseUrl, preview: false, bodyClass: look);
        Assert.Contains($"<body class=\"{look}\">", page);
        var pdf = await chrome.Renderer.RenderAsync(page);
        Assert.True(pdf.Succeeded, string.Join(" ", pdf.Messages ?? []));
        if (Environment.GetEnvironmentVariable("PRINT_TEST_OUT") is not { Length: > 0 } folder) return;
        await File.WriteAllBytesAsync(Path.Combine(folder, look + ".pdf"), pdf.Data);
        var pictures = await chrome.Renderer.PicturesAsync(page);
        for (var n = 0; n < 2; n++) await File.WriteAllBytesAsync(Path.Combine(folder, $"{look}-{n}.jpg"), pictures.Data[n]);
    }

    [Fact]
    public async Task TooManyFunctionsIsAnError() => await AssertTooLong("Aarav & Ananya", 12);

    [Fact]
    public async Task ANameTooLongToShrinkIsAnError() => await AssertTooLong(new string('W', 80) + " & Ananya", 1);

    private async Task AssertTooLong(string names, int functions)
    {
        var result = await Render("royal", names, functions, null, null);
        Assert.False(result.Succeeded);
        Assert.Contains(PrintCardDocument.TooLongMessage, result.Messages);
    }

    [Fact]
    public async Task OnlyTwoPagesOfTheRightSizeAreAccepted()
    {
        const string sheet = "<section style='height:100mm;break-after:page'>x</section>";
        var three = await chrome.Renderer.RenderAsync($"<body data-ready=ok>{sheet}{sheet}<p>x</p></body>");
        Assert.Contains("3 pages", Assert.Single(three.Messages));
        var small = await chrome.Renderer.RenderAsync($"<style>@page{{size:210mm 148mm}}</style><body data-ready=ok>{sheet}<p>x</p></body>");
        Assert.Contains("260mm", Assert.Single(small.Messages));
    }

    [Fact]
    public async Task ThePageCannotLoadWebAddressesOrLocalFiles()
    {
        // A real local web server: a successful request would be counted.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var secret = Path.Combine(Path.GetTempPath(), $"print-{Guid.NewGuid():N}.html");
        await File.WriteAllTextAsync(secret, "<h1>secret</h1>");
        try
        {
            // No Content-Security-Policy here, so this proves the renderer's own block.
            var attack = $$"""
                <style>@import url({{url}}a.css); body{background:url({{url}}b.png)}</style>
                <body><section style="height:100mm;break-after:page">
                <img src="{{url}}c.png"><iframe src="{{url}}d"></iframe><iframe src="{{new Uri(secret)}}"></iframe></section><p>x</p>
                <script>
                const tries = ['{{url}}e', '{{new Uri(secret)}}'].map(u => fetch(u).then(() => 1, () => 0));
                Promise.all(tries).then(r => document.body.dataset.ready = r.includes(1) ? 'leaked' : 'ok');
                </script></body>
                """;
            var result = await chrome.Renderer.RenderAsync(attack);
            Assert.True(result.Succeeded, string.Join(" ", result.Messages ?? []));
            Assert.False(listener.Pending());
        }
        finally
        {
            listener.Stop();
            File.Delete(secret);
        }
    }

    [Fact]
    public void PreviewLinesAndTypedScriptsStayOutOfThePdf()
    {
        var model = Model("Aarav & Ananya", 1, null, null);
        var pdf = PrintCardDocument.Page(Html + "<script>evil()</script>", "", model, "https://x.test/f", preview: false);
        var preview = PrintCardDocument.Page(Html, "", model, "https://x.test/f", preview: true);
        Assert.DoesNotContain("data-preview", pdf);
        Assert.Contains("data-preview", preview);
        Assert.Contains("The Family", pdf);
        Assert.DoesNotContain("For any help", pdf);
        // Scripts need the page's secret nonce to run; typed ones don't have it.
        Assert.Contains("script-src &#39;nonce-", pdf);
        Assert.Contains("<script>evil()</script>", pdf);
    }

    [Fact]
    public void StarterPrintCodeIsValidAndEmptyCodeIsAllowed()
    {
        var sample = InvitationModels.Sample().ToJson();
        Assert.Empty(PrintCode.Validate(Html, Css("royal"), sample));
        Assert.Empty(PrintCode.Validate(null, null, sample));
        // Three brackets: only our drawings, and only in a card's HTML (the web card has just the symbol).
        Assert.Contains("Use two", Assert.Single(PrintCode.Validate("{{{wedding.name}}}", "", sample)));
        Assert.Contains("only in the HTML of a card", Assert.Single(Placeholders.Validate("{{{symbol}}}", sample)));
        Assert.Empty(Placeholders.Validate("{{{symbol}}}", sample, InvitationDocument.Drawings));
        Assert.NotEmpty(Placeholders.Validate("{{{artCover}}}", sample, InvitationDocument.Drawings));
        Assert.NotEmpty(PrintCode.Validate("{{wedding.typo}}", "", sample));
    }

    [Fact]
    public void TheTopIsTheChosenSymbolOrOnlyTheLineOrNothing()
    {
        string Body(CardHead? head, CardLanguage language = CardLanguage.English) =>
            Regex.Match(PrintCardDocument.Page(Html, "", InvitationModels.Sample(language: language, head: head), "https://x.test/f", false), "(?s)<body.*</body>").Value;
        var symbol = new CardSymbol { Svg = "<svg class=\"symbol foil\"></svg>", BlessingHi = "॥ हिंदी ॥", BlessingEn = "<b>One</b>" };

        var chosen = Body(CardHead.Of(symbol, CardLanguage.English));
        Assert.Contains(symbol.Svg, chosen);
        Assert.Contains("&lt;b&gt;One&lt;/b&gt;", chosen); // typed text stays escaped
        Assert.Contains("॥ हिंदी ॥", Body(CardHead.Of(symbol, CardLanguage.Hindi), CardLanguage.Hindi));
        Assert.Equal(4, Regex.Matches(chosen, "<svg class=\"art foil\"").Count);

        var before = Body(null);
        Assert.Contains("॥ श्री गणेशाय नमः ॥", before);
        Assert.DoesNotContain("class=\"symbol", before);
        Assert.DoesNotContain("class=\"blessing", Body(CardHead.Nothing));

        var picture = CardHead.Of(new CardSymbol { PrintImage = [1, 2, 3], HasOwnColors = true }, CardLanguage.English);
        Assert.Equal("<img class=\"symbol\" alt=\"\" src=\"data:image/png;base64,AQID\">", picture.Symbol); // no "foil" class
    }

    /// <summary>Every symbol on every design in both languages fits on two pages. PRINT_TEST_OUT keeps pictures.</summary>
    [Theory]
    [InlineData("royal", CardLanguage.English)]
    [InlineData("royal", CardLanguage.Hindi)]
    [InlineData("blush", CardLanguage.English)]
    [InlineData("blush", CardLanguage.Hindi)]
    [InlineData("midnight", CardLanguage.English)]
    [InlineData("midnight", CardLanguage.Hindi)]
    public async Task EverySymbolIsPrintedOnEveryDesign(string design, CardLanguage language)
    {
        foreach (var symbol in Byohar.Api.Services.Symbols.StarterSymbolSeeder.Create(DateTime.UtcNow))
        {
            var page = PrintCardDocument.Page(Html, Css(design), InvitationModels.Sample(language: language, head: CardHead.Of(symbol, language)),
                chrome.Renderer.FontBaseUrl, preview: false);
            var pictures = await chrome.Renderer.PicturesAsync(page);
            Assert.True(pictures.Succeeded, string.Join(" ", pictures.Messages ?? []));
            if (Environment.GetEnvironmentVariable("PRINT_TEST_OUT") is { Length: > 0 } folder)
                for (var n = 0; n < 2; n++)
                    await File.WriteAllBytesAsync(Path.Combine(folder, $"sym-{design}-{language}-{symbol.SortOrder}-{n}.jpg"), pictures.Data[n]);
        }
    }

    /// <summary>
    /// Hard covers. The page itself measures them after the Fit script: no point of the arch or its beads
    /// may lie inside the symbol's drawing or the box of a text.
    /// </summary>
    [Theory]
    [InlineData("long-line", CardLanguage.Hindi, "svg:200:172", "॥ वक्रतुण्ड महाकाय सूर्यकोटि समप्रभ निर्विघ्नं कुरु मे देव सर्व ॥", "आरव संग अनन्या")]
    [InlineData("long-line-names", CardLanguage.English, "svg:200:172", "॥ वक्रतुण्ड महाकाय सूर्यकोटि समप्रभ निर्विघ्नं कुरु मे देव सर्व ॥", "Venkatanarasimharajuvaripeta Subramaniam & Maharajakumari Ananyalakshmi")]
    [InlineData("long-line-only", CardLanguage.Hindi, null, "॥ वक्रतुण्ड महाकाय सूर्यकोटि समप्रभ निर्विघ्नं कुरु मे देव सर्व ॥", "आरव संग अनन्या")]
    [InlineData("wide", CardLanguage.English, "svg:400:100", "॥ शुभ मंगलम् ॥", "Aarav & Ananya")]
    [InlineData("tall", CardLanguage.English, "svg:100:300", "॥ शुभ मंगलम् ॥", "Aarav & Ananya")]
    [InlineData("picture", CardLanguage.Hindi, "png:1500:1500", "॥ शुभ मंगलम् ॥", "आरव संग अनन्या")]
    [InlineData("wide-picture", CardLanguage.English, "png:1500:1300", "॥ शुभ मंगलम् ॥", "Aarav & Ananya")]
    [InlineData("line-only", CardLanguage.English, null, "॥ शुभ मंगलम् ॥", "Aarav & Ananya")]
    [InlineData("nothing-hindi", CardLanguage.Hindi, null, null, "आरव संग अनन्या")]
    [InlineData("one-name", CardLanguage.English, "svg:200:172", "॥ शुभ मंगलम् ॥", "Ananya")]
    [InlineData("nothing", CardLanguage.English, null, null, "Aarav & Ananya")]
    public async Task NothingOnTheCoverReachesTheArch(string file, CardLanguage language, string? drawing, string? line, string names)
    {
        string? markup = null;
        if (drawing?.Split(':') is [var kind, var w, var h])
        {
            if (kind == "svg")
                markup = $"<svg class=\"symbol foil\" viewBox=\"0 0 {w} {h}\"><ellipse cx=\"{int.Parse(w) / 2}\" cy=\"{int.Parse(h) / 2}\" rx=\"{int.Parse(w) / 2 - 2}\" ry=\"{int.Parse(h) / 2 - 2}\"/></svg>";
            else
            {
                using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(int.Parse(w), int.Parse(h)));
                surface.Canvas.Clear(SkiaSharp.SKColors.Orange); // a picture filled to its corners
                markup = CardHead.Of(new CardSymbol { PrintImage = surface.Snapshot().Encode().ToArray() }, language).Symbol;
            }
        }
        var page = PrintCardDocument.Page(Html, Css("royal"), InvitationModels.Sample(names, language: language, head: new CardHead(markup, line)),
            chrome.Renderer.FontBaseUrl, preview: false);
        var nonce = Regex.Match(page, "<script nonce=\"(\\w+)\"").Groups[1].Value;
        page = page.Replace("</body>", "<script nonce=\"" + nonce + "\">" + """
            const fitted = new MutationObserver(() => { fitted.disconnect();
              const cover = document.querySelector('.cover'), arch = cover.querySelectorAll('.art > path')[0];
              const boxes = [...cover.querySelectorAll('img.symbol, .blessing, .caps, .names span, .orn, .date')].map(el => {
                if (el.matches('.symbol')) {
                  const b = el.getBoundingClientRect(), w = Math.min(b.width, b.height * el.naturalWidth / el.naturalHeight);
                  return new DOMRect(b.left + (b.width - w) / 2, b.top, w, b.height);
                }
                if (el.matches('.orn')) return el.getBoundingClientRect();
                const text = document.createRange(); text.selectNodeContents(el); return text.getBoundingClientRect();
              });
              const touched = [];
              cover.querySelectorAll('.art path:not(g path)').forEach(path => {
                const m = path.getScreenCTM(), length = path.getTotalLength();
                for (let i = 0; i <= 400; i++) {
                  const p = path.getPointAtLength(length * i / 400).matrixTransform(m);
                  const shape = cover.querySelector('svg.symbol ellipse');
                  if (shape?.isPointInFill(p.matrixTransform(shape.getScreenCTM().inverse()))) touched.push(p);
                  if (boxes.some(b => p.x > b.left && p.x < b.right && p.y > b.top && p.y < b.bottom)) touched.push(p);
                }
              });
              if (touched.length || !arch) document.body.dataset.ready = 'too-long';
            });
            fitted.observe(document.body, { attributes: true });
            """ + "</script></body>");
        var pictures = await chrome.Renderer.PicturesAsync(page);
        if (Environment.GetEnvironmentVariable("PRINT_TEST_OUT") is { Length: > 0 } folder && pictures.Succeeded)
            await File.WriteAllBytesAsync(Path.Combine(folder, $"arch-{file}.jpg"), pictures.Data[0]);
        Assert.True(pictures.Succeeded, string.Join(" ", pictures.Messages ?? []));
    }

    private Task<Result<byte[]>> Render(string design, string names, int functions, string? host, string? contact) =>
        chrome.Renderer.RenderAsync(PrintCardDocument.Page(Html, Css(design), Model(names, functions, host, contact),
            chrome.Renderer.FontBaseUrl, preview: false));

    private static InvitationModel Model(string names, int functions, string? host, string? contact,
        CardLanguage language = CardLanguage.English)
    {
        if (language == CardLanguage.Hindi) return InvitationModels.Sample(names, hostFamily: host, contact: contact, language: language);
        var events = Enumerable.Range(0, functions).Select(i => InvitationModels.Ceremony(
            new[] { "Haldi", "Mehndi & Sangeet", "Shubh Vivah", "Reception" }[i % 4], new DateTime(2027, 2, 10).AddDays(i),
            "The Leela Palace, Jaipur", "Pheras at the auspicious muhurat, followed by dinner.")).ToList();
        return new InvitationModel
        {
            Wedding = new InvitationWedding { Name = names, HostFamily = host, Contact = contact },
            Ceremony = events[0],
            Events = events,
        };
    }

    private static string Css(string design) =>
        Starter("print/print.css") + (design == "royal" ? "" : Starter(design + "/print-theme.css"));

    internal static string Starter(string file)
    {
        var assembly = Assembly.Load("Byohar.Api");
        var name = assembly.GetManifestResourceNames().Single(n => n.Replace('\\', '/') == "starters/" + file);
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
}
