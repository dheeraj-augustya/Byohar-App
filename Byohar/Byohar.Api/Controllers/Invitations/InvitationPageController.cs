using Microsoft.EntityFrameworkCore;
using System.Net;
using Byohar.Application.Features.Invitations;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Byohar.Api.Controllers.Invitations;

/// <summary>
/// The invitation card page a guest opens from WhatsApp: <c>/i/{cardCode}</c>. No login; the
/// unguessable card code is the access. Served with a sandboxing Content-Security-Policy, so a
/// design's script runs isolated from the API.
/// </summary>
[ApiController]
[AllowAnonymous]
[EnableRateLimiting("public")]
[ApiExplorerSettings(IgnoreApi = true)]
public class InvitationPageController : BaseApiController<InvitationPageController>
{
    [HttpGet("/i/{cardCode}")]
    public async Task<IActionResult> Invitation(string cardCode) =>
        Page(await _mediator.Send(new GetInvitationPageQuery { CardCode = cardCode }), cacheSeconds: 60);

    /// <summary>A design with a sample guest; <c>?w=</c> (wedding invite code) shows that wedding's details, <c>?lang=hi</c> or <c>en</c> picks the language (otherwise the wedding's).</summary>
    [HttpGet("/i/sample/{templateId:guid}")]
    public async Task<IActionResult> Sample(Guid templateId, [FromQuery] string w, [FromQuery] string lang, CancellationToken ct)
    {
        var page = await _mediator.Send(new GetInvitationSampleQuery { TemplateId = templateId, InviteCode = w,
            Language = lang switch
            {
                "hi" => Byohar.Domain.Entities.Invitations.CardLanguage.Hindi,
                "en" => Byohar.Domain.Entities.Invitations.CardLanguage.English,
                _ => null,
            } }, ct);
        // Only Shagun books get the print window (for their "Save as PDF" button); cards keep the stricter policy.
        var isBook = await HttpContext.RequestServices.GetRequiredService<Byohar.Persistance.Contexts.ApplicationDbContext>()
            .InvitationTemplates.AnyAsync(t => t.Id == templateId && t.Kind == Byohar.Domain.Entities.Invitations.DesignKind.ShagunBook, ct);
        return Page(page, cacheSeconds: 0,
            csp: isBook ? Byohar.Application.Features.ShagunBook.ShagunBookDocument.ContentSecurityPolicy : null);
    }

    /// <summary>The printed cards' fonts, which the admin panel puts into its print preview. Free fonts, so any site may read them.</summary>
    [HttpGet("/print-fonts/{file}")]
    [EnableRateLimiting("public-files")]
    public IActionResult PrintFont(string file)
    {
        if (PrintCardDocument.Font(file) is not { } font) return NotFound();
        Response.Headers.AccessControlAllowOrigin = "*";
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return File(font, "font/ttf");
    }

    /// <summary>A design's share image: the picture WhatsApp shows above the invitation link.</summary>
    [HttpGet("/share-images/{file}")]
    [EnableRateLimiting("public-files")]
    public IActionResult ShareImage(string file, [FromServices] Byohar.Application.Interfaces.Invitations.IShareImageStorage images)
    {
        if (images.Open(file) is not { } image) return NotFound();
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(image, "image/jpeg");
    }

    private ContentResult Page(Result<string> result, int cacheSeconds, string? csp = null)
    {
        var headers = Response.Headers;
        csp ??= InvitationDocument.ContentSecurityPolicy;
        headers.ContentSecurityPolicy = InvitationDocument.PolicyFor(csp, $"{Request.Scheme}://{Request.Host}");
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers.CacheControl = cacheSeconds > 0 ? $"private, max-age={cacheSeconds}" : "no-store";

        return result.Succeeded
            ? Content(result.Data, "text/html; charset=utf-8")
            : new ContentResult
            {
                StatusCode = StatusCodes.Status404NotFound,
                ContentType = "text/html; charset=utf-8",
                Content = NotFoundPage(result.Messages.FirstOrDefault() ?? "This invitation was not found."),
            };
    }

    private static string NotFoundPage(string message) => $$"""
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Invitation not found</title>
        <style>
          body{margin:0;min-height:100vh;display:grid;place-items:center;background:#2c050c;color:#f4dfa3;
               font-family:Georgia,'Times New Roman',serif;text-align:center;padding:24px;box-sizing:border-box}
          .box{max-width:420px;border:1px solid #c99a2e66;border-radius:20px;padding:40px 28px;background:#4a0b16}
          h1{font-weight:400;font-size:28px;margin:0 0 12px} p{font-family:system-ui,sans-serif;color:#edc6cb;line-height:1.5;margin:0}
        </style></head>
        <body><div class="box"><h1>Invitation not found</h1><p>{{WebUtility.HtmlEncode(message)}}</p></div></body></html>
        """;
}
