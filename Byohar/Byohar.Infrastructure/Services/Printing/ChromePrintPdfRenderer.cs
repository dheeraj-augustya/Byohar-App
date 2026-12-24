using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Interfaces.Printing;
using Byohar.Shared.Wrapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PuppeteerSharp;
using PuppeteerSharp.Media;

namespace Byohar.Infrastructure.Services.Printing;

/// <summary>
/// Prints card pages with the Chrome or Chromium installed on the server ("Printing:ChromePath", or the
/// usual install folders). One browser is started on first use and shared; every card gets its own
/// private window. The page can load our print fonts and nothing else: no web address, no local file.
/// </summary>
public sealed partial class ChromePrintPdfRenderer(IConfiguration config, ILogger<ChromePrintPdfRenderer> log)
    : IPrintPdfRenderer, IAsyncDisposable
{
    private const int TimeoutMs = 30_000;
    private const double PointsPerMm = 72 / 25.4;
    /// <summary>Chrome rounds page sizes to whole pixels, so allow about half a millimetre.</summary>
    private const double SizeTolerancePoints = 1.5;

    /// <summary>Sharp enough to zoom in and read every line on a phone.</summary>
    private const double PictureScale = 1.8;

    /// <summary>A book has many pages; this still reads well when zoomed in.</summary>
    private const double BookPictureScale = 1.5;

    private readonly SemaphoreSlim _starting = new(1, 1);
    /// <summary>Two at a time keeps memory use small on a shared server.</summary>
    private readonly SemaphoreSlim _slots = new(2, 2);
    private IBrowser? _browser;

    private static readonly string[] FontHosts = ["fonts.googleapis.com", "fonts.gstatic.com"];

    // ".invalid" can never be a real site; requests to it are answered in Answer().
    public string FontBaseUrl => "https://print.invalid/fonts";

    // Chrome writes page dictionaries uncompressed.
    [GeneratedRegex(@"/Type\s*/Page\b")]
    private static partial Regex PageObject();

    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]")]
    private static partial Regex MediaBox();

    public Task<Result<byte[]>> RenderAsync(string html, CancellationToken ct = default) => WithPageAsync(html, async page =>
        Check(await page.PdfDataAsync(new PdfOptions
        {
            PreferCSSPageSize = true,
            // Only used when the Print CSS has no @page size.
            Width = Millimetres(PrintCardDocument.PageWidthMm),
            Height = Millimetres(PrintCardDocument.PageHeightMm),
            PrintBackground = true,
            Scale = 1,
            DisplayHeaderFooter = false,
        })), ct);

    public Task<Result<List<byte[]>>> PicturesAsync(string html, CancellationToken ct = default) => WithPageAsync(html, async page =>
    {
        const double px = 96 / 25.4, bleed = 3 * px, width = PrintCardDocument.PageWidthMm * px, height = PrintCardDocument.PageHeightMm * px;
        await page.SetViewportAsync(new ViewPortOptions
        {
            Width = (int)Math.Ceiling(width), Height = (int)Math.Ceiling(height * PrintCardDocument.PageCount), DeviceScaleFactor = PictureScale,
        });
        var pictures = new List<byte[]>();
        for (var n = 0; n < PrintCardDocument.PageCount; n++)
            pictures.Add(await page.ScreenshotDataAsync(new ScreenshotOptions
            {
                Type = ScreenshotType.Jpeg,
                Quality = 85,
                Clip = new Clip { X = (decimal)bleed, Y = (decimal)(n * height + bleed), Width = (decimal)(width - 2 * bleed), Height = (decimal)(height - 2 * bleed) },
            }));
        return Result<List<byte[]>>.Success(pictures);
    }, ct);

    public Task<Result<byte[]>> RenderBookAsync(string html, CancellationToken ct = default) => WithPageAsync(html, BookPdfAsync, ct, isBook: true);

    public Task<Result<BookDrawing>> DrawBookAsync(string html, CancellationToken ct = default) => WithPageAsync(html, async page =>
    {
        var pdf = await BookPdfAsync(page);
        if (!pdf.Succeeded) return Result<BookDrawing>.Fail(pdf.Messages);
        await page.SetViewportAsync(new ViewPortOptions { Width = 794, Height = 1123, DeviceScaleFactor = BookPictureScale });
        var pictures = new List<byte[]>();
        foreach (var sheet in await page.QuerySelectorAllAsync(".sheet"))
            pictures.Add(await sheet.ScreenshotDataAsync(new ElementScreenshotOptions { Type = ScreenshotType.Jpeg, Quality = 80 }));
        var covers = await page.EvaluateExpressionAsync<int>("document.querySelectorAll('.sheet.cover').length");
        return Result<BookDrawing>.Success(new BookDrawing(pdf.Data!, pictures, pictures.Count - covers));
    }, ct, isBook: true);

    private async Task<Result<byte[]>> BookPdfAsync(IPage page)
    {
        // The designs' own typefaces: without them the book would silently come out in Times.
        var fontsOk = await page.EvaluateExpressionAsync<bool>(
            "[...document.fonts].every(f => f.status !== 'error') && (document.fonts.size > 0 || !/@import[^;]*fonts\\.googleapis/.test(document.head.innerHTML))");
        if (!fontsOk) return Result<byte[]>.Fail("The book's fonts could not be loaded. Check the server's internet connection and try again.");
        var sheets = await page.EvaluateExpressionAsync<int>("document.querySelectorAll('.sheet').length");
        var cut = await page.EvaluateExpressionAsync<string?>("document.body.dataset.cut");
        if (cut is not (null or "0")) log.LogWarning("{Cut} book pages have more text than fits", cut);
        var pdf = await page.PdfDataAsync(new PdfOptions { PreferCSSPageSize = true, Format = PaperFormat.A4, PrintBackground = true, Scale = 1, DisplayHeaderFooter = false });
        var text = Encoding.Latin1.GetString(pdf);
        var pages = PageObject().Count(text);
        if (sheets == 0 || pages != sheets || !MediaBox().Matches(text).All(m => Near(m.Groups[1].Value, 210) && Near(m.Groups[2].Value, 297)))
        {
            log.LogError("The book has {Sheets} sheets but its PDF has {Pages} pages, or they are not A4", sheets, pages);
            return Result<byte[]>.Fail("This book design doesn't fit A4 pages. Please contact Shagun support.");
        }
        return Result<byte[]>.Success(pdf);
    }

    public Task<Result<List<FitProblem>>> FitProblemsAsync(string html, FitPage kind, CancellationToken ct = default) => WithPageAsync(html, async page =>
    {
        var found = JsonSerializer.Deserialize<List<FitProblem>>(
            await page.EvaluateExpressionAsync<string>(InvitationDocument.FitTest), JsonSerializerOptions.Web)!;
        if (kind == FitPage.Print && await PrintTooLongAsync(page)) found.Add(new FitProblem("", "Printed card", PrintCardDocument.TooLongMessage, "cut"));
        return Result<List<FitProblem>>.Success(found);
    }, ct, isBook: kind == FitPage.Book, fitTest: kind);

    // The Fit script stops shrinking names at 20px; a name still wider than its line would be cut off.
    private static async Task<bool> PrintTooLongAsync(IPage page) =>
        await page.EvaluateExpressionAsync<string>("document.body.dataset.ready") != PrintCardDocument.ReadyOk
        || await page.EvaluateExpressionAsync<bool>("[...document.querySelectorAll('[data-fit-names] span')].some(s => s.scrollWidth > s.clientWidth)");

    /// <summary>Opens the page in a private window, waits for the Fit script and hands it to <paramref name="use"/>.</summary>
    private async Task<Result<T>> WithPageAsync<T>(string html, Func<IPage, Task<Result<T>>> use, CancellationToken ct, bool isBook = false, FitPage? fitTest = null)
    {
        var isCard = fitTest == FitPage.Card;
        await _slots.WaitAsync(ct);
        try
        {
            var browser = await BrowserAsync(ct);
            if (browser == null)
                return Result<T>.Fail("Chrome isn't installed on the server, so print PDFs can't be made. Install it or set Printing:ChromePath.");

            await using var window = await browser.CreateBrowserContextAsync();
            await using var page = await window.NewPageAsync();
            page.DefaultTimeout = TimeoutMs;
            await page.SetRequestInterceptionAsync(true);
            page.Request += isBook || isCard ? AnswerBook : Answer;
            await page.EmulateMediaTypeAsync(isCard ? MediaType.Screen : MediaType.Print);
            if (isCard) await page.SetViewportAsync(new ViewPortOptions { Width = 360, Height = 740 });
            // Totals count up on screen; this shows their final value at once.
            if (isBook || isCard)
                await page.EmulateMediaFeaturesAsync([new MediaFeatureValue { MediaFeature = MediaFeature.PrefersReducedMotion, Value = "reduce" }]);
            await page.SetContentAsync(html);

            await page.WaitForFunctionAsync(isCard ? "() => document.fonts.status === 'loaded'" : "() => !!document.body.dataset.ready");
            if (isBook || fitTest != null) return await use(page);
            if (await PrintTooLongAsync(page)) return Result<T>.Fail(PrintCardDocument.TooLongMessage);
            return await use(page);
        }
        catch (WaitTaskTimeoutException)
        {
            return Result<T>.Fail("The print page never finished. Every data-fit-height block needs an <h2> beside it.");
        }
        catch (Exception ex) when (ex is PuppeteerException or ProcessException or TimeoutException)
        {
            log.LogError(ex, "Could not make a print PDF");
            return Result<T>.Fail("Couldn't make the PDF. Try again.");
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <summary>The printer needs exactly two pages of the card's size.</summary>
    private static Result<byte[]> Check(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var pages = PageObject().Count(text);
        if (pages != PrintCardDocument.PageCount)
            return Result<byte[]>.Fail($"This design makes {pages} page{(pages == 1 ? "" : "s")}. A printed card needs exactly {PrintCardDocument.PageCount}: outside and inside.");

        var sizeOk = MediaBox().Matches(text).All(m =>
            Near(m.Groups[1].Value, PrintCardDocument.PageWidthMm) && Near(m.Groups[2].Value, PrintCardDocument.PageHeightMm));
        return sizeOk
            ? Result<byte[]>.Success(pdf)
            : Result<byte[]>.Fail("The page size must be 260mm x 183.8mm. Check @page in the Print CSS.");
    }

    private static bool Near(string points, double mm) =>
        Math.Abs(double.Parse(points, CultureInfo.InvariantCulture) - mm * PointsPerMm) <= SizeTolerancePoints;

    /// <summary>A book may load its typefaces from Google Fonts, and nothing else from anywhere.</summary>
    private async void AnswerBook(object? sender, RequestEventArgs e)
    {
        try
        {
            var url = e.Request.Url;
            if (url.StartsWith("data:", StringComparison.Ordinal)
                || Array.Exists(FontHosts, h => url.StartsWith($"https://{h}/", StringComparison.Ordinal)))
                await e.Request.ContinueAsync();
            else
                await e.Request.AbortAsync();
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Book page request not answered");
        }
    }

    private async void Answer(object? sender, RequestEventArgs e)
    {
        try
        {
            var url = e.Request.Url;
            var font = url.StartsWith(FontBaseUrl + "/", StringComparison.Ordinal)
                ? PrintCardDocument.Font(url[(FontBaseUrl.Length + 1)..])
                : null;
            if (font != null)
                await e.Request.RespondAsync(new ResponseData
                {
                    Status = HttpStatusCode.OK,
                    ContentType = "font/ttf",
                    Headers = new Dictionary<string, object> { ["Access-Control-Allow-Origin"] = "*" },
                    BodyData = font,
                });
            else if (url.StartsWith("data:", StringComparison.Ordinal))
                await e.Request.ContinueAsync();
            else
                await e.Request.AbortAsync();
        }
        catch (Exception ex)
        {
            // The window may already be closed. An event handler must never throw.
            log.LogDebug(ex, "Print page request not answered");
        }
    }

    private async Task<IBrowser?> BrowserAsync(CancellationToken ct)
    {
        await _starting.WaitAsync(ct);
        try
        {
            if (_browser is { IsConnected: true }) return _browser;
            if (_browser != null) await _browser.DisposeAsync();
            _browser = null;

            var path = ChromePath();
            if (path == null) return null;
            return _browser = await Puppeteer.LaunchAsync(new LaunchOptions
            {
                Headless = true,
                ExecutablePath = path,
                // A second lock on the door: even a missed request can't find any address but the fonts'.
                Args = [$"--host-resolver-rules=\"MAP * ~NOTFOUND{string.Concat(FontHosts.Select(h => $" , EXCLUDE {h}"))}\"", "--disable-extensions"],
            });
        }
        finally
        {
            _starting.Release();
        }
    }

    private string? ChromePath()
    {
        if (config["Printing:ChromePath"] is { Length: > 0 } configured) return File.Exists(configured) ? configured : null;
        string[] usual = OperatingSystem.IsWindows()
            ? [.. new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData }
                .Select(f => Path.Combine(Environment.GetFolderPath(f), @"Google\Chrome\Application\chrome.exe"))]
            : ["/usr/bin/google-chrome-stable", "/usr/bin/google-chrome", "/usr/bin/chromium", "/usr/bin/chromium-browser",
                "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"];
        return usual.FirstOrDefault(File.Exists);
    }

    private static string Millimetres(double mm) => mm.ToString(CultureInfo.InvariantCulture) + "mm";

    public async ValueTask DisposeAsync()
    {
        if (_browser != null) await _browser.DisposeAsync();
    }
}
