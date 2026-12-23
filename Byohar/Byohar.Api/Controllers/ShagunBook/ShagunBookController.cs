using System.Net;
using Byohar.Api.Services.ShagunBook;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Byohar.Api.Controllers.ShagunBook;

/// <summary>The owner's Shagun book: choose a design and open the book to print or save as PDF.</summary>
[Route("api/[controller]")]
[ApiController]
[Authorize]
public class ShagunBookController : ControllerBase
{
    private readonly ShagunBookService _books;
    private readonly ITenantContext _tenant;
    private readonly IConfiguration _config;

    public ShagunBookController(ShagunBookService books, ITenantContext tenant, IConfiguration config)
    {
        _books = books;
        _tenant = tenant;
        _config = config;
    }

    private string ApiBase =>
        _config["Invitations:PublicBaseUrl"]?.Trim().TrimEnd('/') is { Length: > 0 } configured
            ? configured
            : $"{Request.Scheme}://{Request.Host}";

    [HttpGet]
    public async Task<IActionResult> Overview(CancellationToken ct) =>
        Ok(_tenant.TenantId is { } t
            ? Result<BookOverview>.Success(await _books.OverviewAsync(t, ct))
            : Result<BookOverview>.Fail("Wedding not found."));

    /// <summary>A private link (2 hours) that opens the book in the browser. Also remembers the design.</summary>
    [HttpPost("link")]
    public async Task<IActionResult> Link([FromBody] BookLinkRequest body, CancellationToken ct) =>
        Ok(_tenant.TenantId is { } t
            ? await _books.LinkAsync(t, body.TemplateId, body.Language, ApiBase, ct)
            : Result<string>.Fail("Wedding not found."));

    /// <summary>The book itself. No login: the signed, expiring link is the access.</summary>
    [HttpGet("/book/{token}")]
    [AllowAnonymous]
    [EnableRateLimiting("public")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public async Task<ContentResult> Book(string token, [FromQuery] string? lang, CancellationToken ct)
    {
        CardLanguage? language = lang switch { "hi" => CardLanguage.Hindi, "en" => CardLanguage.English, _ => null };
        var html = await _books.PageAsync(token, language, ct);
        Response.Headers.ContentSecurityPolicy = ShagunBookDocument.ContentSecurityPolicy;
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers.CacheControl = "no-store";
        return html != null
            ? Content(html, "text/html; charset=utf-8")
            : new ContentResult
            {
                StatusCode = StatusCodes.Status404NotFound,
                ContentType = "text/html; charset=utf-8",
                Content = Expired(),
            };
    }

    private static string Expired() => $$"""
        <!DOCTYPE html><html lang="en"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1"><title>Shagun book</title>
        <style>
          body{margin:0;min-height:100vh;display:grid;place-items:center;background:#2c050c;color:#f4dfa3;
               font-family:Georgia,'Times New Roman',serif;text-align:center;padding:24px;box-sizing:border-box}
          .box{max-width:420px;border:1px solid #c99a2e66;border-radius:20px;padding:40px 28px;background:#4a0b16}
          h1{font-weight:400;font-size:28px;margin:0 0 12px} p{font-family:system-ui,sans-serif;color:#edc6cb;line-height:1.5;margin:0}
        </style></head>
        <body><div class="box"><h1>This link has expired</h1><p>{{WebUtility.HtmlEncode("Open the Shagun book again from the Shagun app.")}}</p></div></body></html>
        """;
}
