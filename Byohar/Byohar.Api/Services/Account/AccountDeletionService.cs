using Byohar.Application.Interfaces.Gallery;
using Byohar.Domain.Entities.Identity;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Account;

/// <param name="GoogleIdToken">Instead of the password, for an owner who only signs in with Google.</param>
public record DeleteAccountRequest(string? Email, string? Password, string? GoogleIdToken = null);

/// <summary>
/// Permanently deletes a wedding owner's account and everything in their wedding:
/// guests, addresses, ceremonies, shagun entries, photos (database rows and files),
/// guest messages, plan requests and the login itself. Google Play requires this to be
/// available in the app and on the web for every app that lets people create accounts.
///
/// Unpaid print orders go too; delivered ones keep only their number, cards and amounts.
/// Payment rows are kept for accounting, with their free-text note cleared; they hold
/// only the plan, amount, date and payment reference, and nothing about guests.
/// </summary>
public class AccountDeletionService
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IPhotoStorage _photos;
    private readonly ILogger<AccountDeletionService> _log;
    private readonly Byohar.Application.Interfaces.Common.ITenantCache _cache;
    private readonly Byohar.Api.Services.Backup.DriveBackupService _drive;
    private readonly GoogleSignInService _google;

    public AccountDeletionService(ApplicationDbContext db, UserManager<ApplicationUser> users,
        IPhotoStorage photos, ILogger<AccountDeletionService> log,
        Byohar.Application.Interfaces.Common.ITenantCache cache, Byohar.Api.Services.Backup.DriveBackupService drive,
        GoogleSignInService google)
    {
        _google = google;
        _drive = drive;
        _db = db;
        _users = users;
        _photos = photos;
        _log = log;
        _cache = cache;
    }

    /// <summary>The password is checked again, so a stolen or forgotten-open phone can't delete a wedding.</summary>
    public async Task<Byohar.Shared.Wrapper.IResult> DeleteAsync(DeleteAccountRequest request, CancellationToken ct)
    {
        ApplicationUser? user;
        if (!string.IsNullOrEmpty(request.GoogleIdToken))
        {
            try { user = await _google.AccountOfAsync(request.GoogleIdToken, ct); }
            catch (GoogleUnavailableException) { return await Result.FailAsync(GoogleSignInService.Unreachable); }
            if (user == null || await _users.IsLockedOutAsync(user))
                return await Result.FailAsync("No Shagun account signs in with this Google account.");
            // Whoever holds an open phone can pick its Google account, so a password is still asked where there is one.
            if (await _users.HasPasswordAsync(user))
                return await Result.FailAsync("This account has a password. Enter your email and password to delete it.");
        }
        else
        {
            const string wrong = "Email or password is incorrect.";
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
                return await Result.FailAsync(wrong);

            user = await _users.FindByEmailAsync(request.Email.Trim());
            if (user == null || await _users.IsLockedOutAsync(user))
                return await Result.FailAsync(wrong);
            if (!await _users.CheckPasswordAsync(user, request.Password))
            {
                await _users.AccessFailedAsync(user);
                return await Result.FailAsync(wrong);
            }
        }

        var tenantId = user.TenantId;
        // Cards they paid for couldn't be delivered without the name and address on the order.
        if (await _db.PrintOrders.AnyAsync(o => o.TenantId == tenantId && o.Status >= PrintOrderStatus.Paid && o.Status < PrintOrderStatus.Delivered, ct))
            return await Result.FailAsync("Your printed order is on its way. You can delete your account once it is delivered.");
        if (await _db.PrintOrders.AnyAsync(o => o.TenantId == tenantId && o.State == BookState.Cancelled, ct))
            return await Result.FailAsync("Your refund isn't finished yet. You can delete your account after it.");
        var photoFiles = await _db.GalleryPhotos.Where(p => p.TenantId == tenantId)
            .Select(p => new { p.FileName, p.ThumbFileName }).ToListAsync(ct);

        // Read before the row goes; cancelled at Google only once the deletion is certain.
        var googlePermission = await _drive.SavedPermissionAsync(tenantId, ct);

        await using (var tx = await _db.Database.BeginTransactionAsync(ct))
        {
            // Children before parents: these foreign keys are Restrict / NoAction.
            await _db.GuestNotifications.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.ShagunGifts.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.ShagunEntries.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.GuestMembers.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.GiftItems.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.PlaceNames.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.GalleryPhotos.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.Guests.Where(x => x.TenantId == tenantId && x.InvitedByGuestId != null)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.InvitedByGuestId, (Guid?)null), ct);
            await _db.Guests.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.Addresses.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.Events.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.UpgradeRequests.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.SubscriptionPayments.Where(x => x.TenantId == tenantId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Note, (string?)null), ct);

            // Delivered print orders stay for the accounts, without anything about the family or their address.
            await _db.PrintOrders.Where(x => x.TenantId == tenantId && x.PaidOn == null).ExecuteDeleteAsync(ct);
            await _db.PrintOrders.Where(x => x.TenantId == tenantId).SelectMany(x => x.Items).SelectMany(x => x.Files).ExecuteDeleteAsync(ct);
            await _db.PrintOrders.Where(x => x.TenantId == tenantId).SelectMany(x => x.Items)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.DetailsJson, "{}"), ct);
            // Their photos go with the wedding's photo folder.
            await _db.PrintOrders.Where(x => x.TenantId == tenantId).SelectMany(x => x.Problems).ExecuteDeleteAsync(ct);
            await _db.PrintOrders.Where(x => x.TenantId == tenantId).SelectMany(x => x.Events)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Note, (string)null).SetProperty(e => e.NoteHi, (string)null), ct);
            await _db.PrintOrders.Where(x => x.TenantId == tenantId).ExecuteUpdateAsync(s => s
                .SetProperty(o => o.WeddingName, "Deleted wedding").SetProperty(o => o.DeliveryName, "").SetProperty(o => o.DeliveryMobile, "")
                .SetProperty(o => o.DeliveryAddress, "").SetProperty(o => o.DeliveryPin, "")
                .SetProperty(o => o.DeliveryHouse, (string)null).SetProperty(o => o.DeliveryArea, (string)null).SetProperty(o => o.DeliveryLandmark, (string)null)
                .SetProperty(o => o.DeliveryCity, (string)null).SetProperty(o => o.DeliveryState, (string)null), ct);

            // These have no foreign key to the wedding, so they would stay behind.
            await _db.DrivePhotoCopies.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
            await _db.TenantFeatureSettings.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);

            var owners = await _db.Users.Where(u => u.TenantId == tenantId).ToListAsync(ct);
            foreach (var owner in owners)
            {
                await _db.UserLoginDeviceHistories.Where(x => x.UserId == owner.Id).ExecuteDeleteAsync(ct);
                var result = await _users.DeleteAsync(owner);
                if (!result.Succeeded)
                    return await Result.FailAsync(result.Errors.Select(e => e.Description).ToList());
            }

            await _db.Tenants.Where(t => t.Id == tenantId).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);

            // ExecuteDelete skips SaveChanges, which is what normally clears the cache:
            // drop the wedding's cached lists and reports, and each login's tenant entry,
            // so nothing of the deleted wedding is served from cache.
            await _cache.InvalidateAsync(tenantId, CancellationToken.None);
            foreach (var owner in owners)
                await _cache.RemoveGlobalAsync(Byohar.Application.Interfaces.Common.CacheKeys.UserTenant(owner.Id), CancellationToken.None);
        }

        // Files go last: if the database step failed, nothing on disk was lost.
        foreach (var f in photoFiles)
        {
            try { _photos.Delete(tenantId, f.FileName, f.ThumbFileName); }
            catch (Exception e) { _log.LogWarning(e, "Could not delete photo {File} of deleted wedding {Tenant}", f.FileName, tenantId); }
        }
        _photos.DeleteWedding(tenantId);
        if (googlePermission != null) await _drive.CancelPermissionAsync(googlePermission);

        _log.LogInformation("Wedding {Tenant} and its owner account were deleted at the owner's request", tenantId);
        return await Result.SuccessAsync("Your account and wedding data have been deleted.");
    }
}
