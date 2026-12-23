using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Gallery;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Gallery;
using Byohar.Domain.Entities.Guests;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Gallery;

public class PhotoResponse
{
    public Guid Id { get; set; }
    public GalleryAlbum Album { get; set; }
    public string? Caption { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string UploaderName { get; set; } = string.Empty;
    public bool ByGuest { get; set; }

    /// <summary>For a guest: true on photos they uploaded (they may delete those).</summary>
    public bool Mine { get; set; }

    public DateTime UploadedOn { get; set; }
}

internal static class GalleryRules
{
    public const long MaxBytes = 12 * 1024 * 1024;
    public const int MaxPhotosPerGuest = 100;
    public const string OwnerName = "Wedding family";

    /// <summary>
    /// Who is asking: the signed-in owner (card code empty) or a verified guest.
    /// Returns false when a card code was given but isn't valid.
    /// </summary>
    public static async Task<(bool ok, Guest? guest)> Caller(
        IUnitOfWork uow, ITenantContext tenant, string? cardCode, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(cardCode)) return (tenant.TenantId != null, null);
        var guest = await InviteLookups.ResolveCard(uow, tenant, cardCode, ct);
        return (guest != null, guest);
    }
}

// ─────────────────────────────── List ───────────────────────────────

public class GetPhotosQuery : IRequest<Result<List<PhotoResponse>>>
{
    // Pass the previous page's last photo ID to continue.
    public Guid? AfterId { get; set; }
    public int PageSize { get; set; } = 500;
    public GalleryAlbum? Album { get; set; }
    public string? CardCode { get; set; }
}

public class GetPhotosQueryHandler : IRequestHandler<GetPhotosQuery, Result<List<PhotoResponse>>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public GetPhotosQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<List<PhotoResponse>>> Handle(GetPhotosQuery request, CancellationToken ct)
    {
        var (ok, guest) = await GalleryRules.Caller(_uow, _tenant, request.CardCode, ct);
        if (!ok) return Result<List<PhotoResponse>>.Fail(InviteLookups.CardNotFound);

        var guestId = guest?.Id;
        var query = _uow.Repository<GalleryPhoto>().Entities().AsNoTracking();
        if (request.Album != null) query = query.Where(p => p.Album == request.Album);

        if (request.AfterId is Guid after)
        {
            var cursor = await query.Where(p => p.Id == after).Select(p => new { p.CreatedOn }).SingleOrDefaultAsync(ct);
            if (cursor == null) return Result<List<PhotoResponse>>.Fail("Photo cursor expired. Refresh the album.");
            query = query.Where(p => p.CreatedOn < cursor.CreatedOn ||
                (p.CreatedOn == cursor.CreatedOn && p.Id.CompareTo(after) < 0));
        }
        var photos = await query
            .OrderByDescending(p => p.CreatedOn).ThenByDescending(p => p.Id)
            .Take(Math.Clamp(request.PageSize, 1, 500))
            .Select(p => new PhotoResponse
            {
                Id = p.Id,
                Album = p.Album,
                Caption = p.Caption,
                Width = p.Width,
                Height = p.Height,
                UploaderName = p.UploaderName,
                ByGuest = p.UploadedByGuestId != null,
                Mine = guestId != null && p.UploadedByGuestId == guestId,
                UploadedOn = p.CreatedOn,
            })
            .ToListAsync(ct);

        return Result<List<PhotoResponse>>.Success(photos);
    }
}

// ─────────────────────────────── Upload ───────────────────────────────

public class UploadPhotoCommand : IRequest<Result<PhotoResponse>>
{
    public string? CardCode { get; set; }
    public GalleryAlbum Album { get; set; } = GalleryAlbum.Wedding;
    public string? Caption { get; set; }
    public Stream? Content { get; set; }
    public long Length { get; set; }
}

public class UploadPhotoCommandHandler : IRequestHandler<UploadPhotoCommand, Result<PhotoResponse>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;
    private readonly IPhotoStorage _storage;

    private readonly Byohar.Application.Interfaces.Billing.ISubscriptionGuard _guard;

    public UploadPhotoCommandHandler(IUnitOfWork uow, ITenantContext tenant, IPhotoStorage storage,
        Byohar.Application.Interfaces.Billing.ISubscriptionGuard guard)
    {
        _guard = guard;
        _uow = uow;
        _tenant = tenant;
        _storage = storage;
    }

    public async Task<Result<PhotoResponse>> Handle(UploadPhotoCommand request, CancellationToken ct)
    {
        var (ok, guest) = await GalleryRules.Caller(_uow, _tenant, request.CardCode, ct);
        if (!ok || _tenant.TenantId is not { } tenantId)
            return Result<PhotoResponse>.Fail(InviteLookups.CardNotFound);

        if (request.Content == null || request.Length <= 0)
            return Result<PhotoResponse>.Fail("Choose a photo to upload.");
        if (request.Length > GalleryRules.MaxBytes)
            return Result<PhotoResponse>.Fail("That photo is too large (12 MB max).");
        if (!Enum.IsDefined(request.Album))
            return Result<PhotoResponse>.Fail("Choose an album.");

        var caption = request.Caption?.Trim();
        if (caption?.Length > 300) return Result<PhotoResponse>.Fail("Caption is too long (300 characters max).");

        await using var capacity = await _uow.LockWeddingAsync(tenantId, ct);
        var photos = _uow.Repository<GalleryPhoto>();
        if (guest != null)
        {
            // The couple's pre-wedding shoot is theirs to post; guests share from the wedding onwards.
            if (request.Album == GalleryAlbum.PreWedding)
                return Result<PhotoResponse>.Fail("Guests can add photos to the Wedding and After the wedding albums.");
            var count = await photos.Entities().CountAsync(p => p.UploadedByGuestId == guest.Id, ct);
            if (count >= GalleryRules.MaxPhotosPerGuest)
                return Result<PhotoResponse>.Fail($"You can share up to {GalleryRules.MaxPhotosPerGuest} photos.");
        }

        if (await _guard.CanAddPhotoAsync(tenantId, byGuest: guest != null, ct) is { } limit)
            return Result<PhotoResponse>.Fail(limit);

        var stored = await _storage.SaveAsync(tenantId, request.Content, ct);
        if (stored == null)
            return Result<PhotoResponse>.Fail("That file isn't a photo we can read. Please use JPG, PNG or WebP.");

        var photo = new GalleryPhoto
        {
            Id = Guid.NewGuid(),
            Album = request.Album,
            Caption = string.IsNullOrEmpty(caption) ? null : caption,
            FileName = stored.FileName,
            ThumbFileName = stored.ThumbFileName,
            Width = stored.Width,
            Height = stored.Height,
            UploadedByGuestId = guest?.Id,
            UploaderName = guest == null ? GalleryRules.OwnerName : InviteLookups.FullName(guest),
        };
        photos.Add(photo);
        try
        {
            await _uow.SaveAsync(ct);
        }
        catch
        {
            _storage.Delete(tenantId, stored.FileName, stored.ThumbFileName);
            throw;
        }

        return Result<PhotoResponse>.Success(new PhotoResponse
        {
            Id = photo.Id,
            Album = photo.Album,
            Caption = photo.Caption,
            Width = photo.Width,
            Height = photo.Height,
            UploaderName = photo.UploaderName,
            ByGuest = guest != null,
            Mine = guest != null,
            UploadedOn = photo.CreatedOn,
        }, "Photo added.");
    }
}

// ─────────────────────────────── Delete ───────────────────────────────

public class DeletePhotoCommand : IRequest<Result<Guid>>
{
    public Guid Id { get; set; }
    public string? CardCode { get; set; }
}

public class DeletePhotoCommandHandler : IRequestHandler<DeletePhotoCommand, Result<Guid>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;
    private readonly IPhotoStorage _storage;

    public DeletePhotoCommandHandler(IUnitOfWork uow, ITenantContext tenant, IPhotoStorage storage)
    {
        _uow = uow;
        _tenant = tenant;
        _storage = storage;
    }

    public async Task<Result<Guid>> Handle(DeletePhotoCommand request, CancellationToken ct)
    {
        var (ok, guest) = await GalleryRules.Caller(_uow, _tenant, request.CardCode, ct);
        if (!ok || _tenant.TenantId is not { } tenantId)
            return Result<Guid>.Fail(InviteLookups.CardNotFound);

        var repo = _uow.Repository<GalleryPhoto>();
        var photo = await repo.Entities().FirstOrDefaultAsync(p => p.Id == request.Id, ct);
        // Owners remove any photo; guests only their own.
        if (photo == null || (guest != null && photo.UploadedByGuestId != guest.Id))
            return Result<Guid>.Fail("Photo not found.");

        photo.IsDeleted = true;
        repo.Update(photo);
        await _uow.SaveAsync(ct);
        _storage.Delete(tenantId, photo.FileName, photo.ThumbFileName);
        return Result<Guid>.Success(photo.Id, "Photo removed.");
    }
}

// ─────────────────────────────── File ───────────────────────────────

public class GetPhotoFileQuery : IRequest<Stream?>
{
    public Guid Id { get; set; }
    public bool Thumb { get; set; }
    public string? CardCode { get; set; }
}

public class GetPhotoFileQueryHandler : IRequestHandler<GetPhotoFileQuery, Stream?>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;
    private readonly IPhotoStorage _storage;

    public GetPhotoFileQueryHandler(IUnitOfWork uow, ITenantContext tenant, IPhotoStorage storage)
    {
        _uow = uow;
        _tenant = tenant;
        _storage = storage;
    }

    public async Task<Stream?> Handle(GetPhotoFileQuery request, CancellationToken ct)
    {
        var (ok, _) = await GalleryRules.Caller(_uow, _tenant, request.CardCode, ct);
        if (!ok || _tenant.TenantId is not { } tenantId) return null;

        var photo = await _uow.Repository<GalleryPhoto>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.Id, ct);
        return photo == null ? null : _storage.Open(tenantId, request.Thumb ? photo.ThumbFileName : photo.FileName);
    }
}
