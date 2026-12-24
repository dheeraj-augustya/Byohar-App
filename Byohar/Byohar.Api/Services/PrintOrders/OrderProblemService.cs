using Byohar.Application.Interfaces.Gallery;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.PrintOrders;

/// <summary>"Report a problem" on a delivered book: the owner's words and up to three photos, for the admin.</summary>
public class OrderProblemService(ApplicationDbContext db, IPhotoStorage storage)
{
    public const int MaxPhotos = 3;
    public const long MaxPhotoBytes = 12 * 1024 * 1024;
    private const int MaxText = 1000;
    private const int MaxOpen = 3;
    private const string Thanks = "We got your message. We will look at it and contact you.";

    public async Task<Result<string>> ReportAsync(Guid tenantId, Guid orderId, Guid requestId, string? typed, IReadOnlyList<IFormFile> photos, CancellationToken ct)
    {
        var order = await db.PrintOrders.AsNoTracking().Include(o => o.Problems)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.TenantId == tenantId && o.Kind == PrintOrderKind.Book, ct);
        if (order == null) return Result<string>.Fail("Order not found.");
        if (order.Step != BookStep.Delivered) return Result<string>.Fail("You can report a problem after the book is delivered.");
        if (requestId == Guid.Empty) return Result<string>.Fail("Something is missing in this order. Please try again.");
        if (order.Problems.Any(p => p.RequestId == requestId)) return Result<string>.Success(order.Number, Thanks);
        var text = typed?.Trim() ?? "";
        if (text.Length is 0 or > MaxText) return Result<string>.Fail("Write what is wrong (1000 letters max).");
        if (photos.Count > MaxPhotos) return Result<string>.Fail("Add at most 3 photos.");
        if (photos.Any(p => p.Length > MaxPhotoBytes)) return Result<string>.Fail("A photo is too large (12 MB max).");
        if (order.Problems.Count(p => p.SolvedOn == null) >= MaxOpen) return Result<string>.Fail("We already have your messages about this order. We will contact you.");

        var saved = new List<StoredPhoto>();
        void Undo() => storage.Delete(tenantId, saved.SelectMany(p => new[] { p.FileName, p.ThumbFileName }).ToArray());
        try
        {
            foreach (var photo in photos)
            {
                await using var stream = photo.OpenReadStream();
                if (await storage.SaveAsync(tenantId, stream, ct) is not { } stored)
                {
                    Undo();
                    return Result<string>.Fail("One of the photos can't be read. Please choose another one.");
                }
                saved.Add(stored);
            }
            db.OrderProblems.Add(new OrderProblem
            {
                Id = Guid.NewGuid(), OrderId = orderId, RequestId = requestId, Text = text, Photos = string.Join(',', saved.Select(p => p.FileName)), CreatedOn = DateTime.UtcNow,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            Undo();
            db.ChangeTracker.Clear();
            // The same report sent twice at the same moment: the other one is saved.
            if (await db.OrderProblems.AnyAsync(p => p.OrderId == orderId && p.RequestId == requestId, ct)) return Result<string>.Success(order.Number, Thanks);
            throw;
        }
        catch
        {
            Undo();
            throw;
        }
        return Result<string>.Success(order.Number, Thanks);
    }

    // ───────────── Admin ─────────────

    public async Task<Result<string>> SolveAsync(Guid orderId, Guid problemId, string admin, CancellationToken ct)
    {
        var done = await db.OrderProblems.Where(p => p.Id == problemId && p.OrderId == orderId && p.SolvedOn == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.SolvedOn, DateTime.UtcNow).SetProperty(p => p.SolvedBy, admin), ct);
        var number = await db.PrintOrders.Where(o => o.Id == orderId).Select(o => o.Sequence).FirstOrDefaultAsync(ct);
        return done == 0 ? Result<string>.Fail("This problem is already marked as solved.") : Result<string>.Success($"SH{10000 + number}", "Marked as solved.");
    }

    public async Task<Stream?> PhotoAsync(Guid orderId, Guid problemId, int number, CancellationToken ct)
    {
        var found = await db.PrintOrders.AsNoTracking().Where(o => o.Id == orderId)
            .SelectMany(o => o.Problems.Where(p => p.Id == problemId).Select(p => new { o.TenantId, p.Photos })).FirstOrDefaultAsync(ct);
        return found != null && PhotoNames(found.Photos).ElementAtOrDefault(number) is { } name ? storage.Open(found.TenantId, name) : null;
    }

    public static string[] PhotoNames(string photos) => photos.Split(',', StringSplitOptions.RemoveEmptyEntries);
}
