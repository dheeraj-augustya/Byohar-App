using Byohar.Application.Features.Gallery;
using Byohar.Application.Interfaces.Email;
using Byohar.Application.Models.Email;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Byohar.Api.Services.Gallery;

public enum PhotoReportReason
{
    Sexual = 0,
    Abusive = 1,
    NoPermission = 2,
    Other = 3,
}

public record PhotoReportRequest(PhotoReportReason Reason);

/// <summary>
/// "Report this photo" for owners and guests (Google Play asks for it in apps where people share photos).
/// Shagun support gets an email with ids only, never the photo or a name. When a guest reports, the wedding
/// owner is emailed too, because the owner can remove any photo straight away.
/// </summary>
public class PhotoReportService(IMediator mediator, ApplicationDbContext db, IEmailSender email,
    IOptions<EmailSettings> emailSettings, IConfiguration config, ILogger<PhotoReportService> log)
{
    /// <summary>Reports already emailed in the last day, so one person can't flood an inbox.</summary>
    private static readonly MemoryCache Sent = new(new MemoryCacheOptions());

    public async Task<Byohar.Shared.Wrapper.IResult> ReportAsync(Guid photoId, string? cardCode, PhotoReportRequest request, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Reason)) return await Result.FailAsync("Choose a reason.");
        var photo = await mediator.Send(new FindReportedPhotoQuery { Id = photoId, CardCode = cardCode }, ct);
        if (photo == null) return await Result.FailAsync("Photo not found.");

        // Kept in the server log too, in case the email doesn't arrive.
        log.LogWarning("Photo {Photo} of wedding {Tenant} was reported as {Reason} by {Reporter}",
            photo.PhotoId, photo.TenantId, request.Reason, photo.ReportedByGuestId?.ToString() ?? "the owner");

        var support = config["Platform:SupportEmail"] is { Length: > 0 } address
            ? [address]
            : config.GetSection("Platform:AdminEmails").Get<string[]>() ?? [];
        if (string.IsNullOrWhiteSpace(emailSettings.Value.SmtpServer) || support.Length == 0)
        {
            log.LogError("Photo reports can't be emailed: fill in EmailSettings and Platform:SupportEmail");
            return await Result.FailAsync("Reports can't be sent right now. Please try again later.");
        }

        const string thanks = "Thank you. Your report has been sent.";
        var key = (photo.PhotoId, photo.ReportedByGuestId);
        if (Sent.TryGetValue(key, out _)) return await Result.SuccessAsync(thanks);
        Sent.Set(key, true, TimeSpan.FromDays(1));

        var reason = request.Reason switch
        {
            PhotoReportReason.Sexual => "nudity or sexual content",
            PhotoReportReason.Abusive => "abusive, hateful or violent",
            PhotoReportReason.NoPermission => "shared without permission",
            _ => "something else",
        };
        foreach (var to in support)
            email.SendEmail(new EmailMessage
            {
                To = to.Trim(),
                Subject = "Shagun: a photo was reported",
                Body = $"<p>Reason: {reason}</p><p>Wedding: {photo.TenantId}<br>Photo: {photo.PhotoId}<br>"
                    + $"Reported by: {(photo.ReportedByGuestId is { } guest ? $"guest {guest}" : "the wedding owner")}</p>",
            });

        if (photo.ReportedByGuestId != null)
        {
            var owner = await db.Users.AsNoTracking().Where(u => u.TenantId == photo.TenantId && u.IsActive && !u.IsDeleted)
                .OrderBy(u => u.Id).Select(u => u.Email).FirstOrDefaultAsync(ct);
            var uploadedOn = await db.GalleryPhotos.AsNoTracking().Where(p => p.Id == photo.PhotoId)
                .Select(p => (DateTime?)p.CreatedOn).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(owner))
                email.SendEmail(new EmailMessage
                {
                    To = owner,
                    Subject = "A guest reported a photo in your Shagun gallery",
                    Body = $"<p>A guest reported a photo in your wedding gallery ({reason}), added on "
                        + $"{uploadedOn?.AddMinutes(330):d MMM yyyy, h:mm tt} (India time).</p>"
                        + "<p>Please look at it in the Shagun app. To take it down, open the photo and tap the bin icon.</p>",
                });
        }
        return await Result.SuccessAsync(thanks);
    }
}
