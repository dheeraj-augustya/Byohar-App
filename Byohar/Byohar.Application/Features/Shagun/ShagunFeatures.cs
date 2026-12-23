using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Requests;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Shagun;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Shagun;

public class ShagunRequest
{
    public Guid GuestId { get; set; }
    public decimal CashAmount { get; set; }
    public string? Gifts { get; set; }
    public string? Notes { get; set; }
}

public class ShagunResponse
{
    public Guid Id { get; set; }
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string? Relation { get; set; }
    public string? MobileNumber { get; set; }
    public string? City { get; set; }
    public decimal CashAmount { get; set; }
    public string? Gifts { get; set; }
    public string? Notes { get; set; }
    public DateTime ReceivedOn { get; set; }
}

public static class ShagunRules
{
    public static string? Validate(ShagunRequest r)
    {
        if (r.GuestId == Guid.Empty) return "Choose the guest who gave the shagun.";
        if (r.CashAmount < 0) return "Cash amount cannot be negative.";
        if (r.CashAmount > 100_000_000) return "Cash amount looks too large.";
        if (decimal.Round(r.CashAmount, 2) != r.CashAmount)
            return "Use at most two decimal places for cash.";
        if (r.CashAmount == 0 && string.IsNullOrWhiteSpace(r.Gifts))
            return "Enter a cash amount or describe the gift.";
        return null;
    }

    public static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

#region Queries

public class GetAllShagunQuery : PagedRequest, IRequest<Result<PaginatedResult<ShagunResponse>>>,
    Byohar.Application.Interfaces.Common.ITenantCachedQuery
{
    public Guid? GuestId { get; set; }
}

public class GetAllShagunQueryHandler
    : IRequestHandler<GetAllShagunQuery, Result<PaginatedResult<ShagunResponse>>>
{
    private readonly IUnitOfWork _unitOfWork;

    public GetAllShagunQueryHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<Result<PaginatedResult<ShagunResponse>>> Handle(GetAllShagunQuery request, CancellationToken ct)
    {
        var query = _unitOfWork.Repository<ShagunEntry>().Entities()
            .Where(x => x.Guest != null && !x.Guest.IsDeleted);

        if (request.GuestId.HasValue)
            query = query.Where(x => x.GuestId == request.GuestId.Value);

        if (!string.IsNullOrWhiteSpace(request.StringSearch))
        {
            var s = request.StringSearch.Trim();
            query = query.Where(x =>
                x.Guest!.FirstName.Contains(s) ||
                (x.Guest.LastName ?? "").Contains(s) ||
                (x.Guest.MobileNumber ?? "").Contains(s) ||
                (x.Gifts ?? "").Contains(s) ||
                (x.Notes ?? "").Contains(s));
        }

        var pageSize = request.PageSize <= 0 ? 50 : Math.Min(request.PageSize, 500);
        var page = request.PageNumber <= 0 ? 1 : request.PageNumber;
        var total = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(x => x.CreatedOn)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new ShagunResponse
            {
                Id = x.Id,
                GuestId = x.GuestId,
                GuestName = (x.Guest!.FirstName + " " + (x.Guest.LastName ?? "")).Trim(),
                Relation = x.Guest.Relation,
                MobileNumber = x.Guest.MobileNumber,
                City = x.Guest.Address != null ? x.Guest.Address.City : null,
                CashAmount = x.CashAmount,
                Gifts = x.Gifts,
                Notes = x.Notes,
                ReceivedOn = x.CreatedOn,
            })
            .AsNoTracking()
            .ToListAsync(ct);

        return Result<PaginatedResult<ShagunResponse>>.Success(
            PaginatedResult<ShagunResponse>.Success(items, total, page, pageSize));
    }
}

#endregion

#region Commands

public class CreateShagunCommand : ShagunRequest, IRequest<Result<Guid>>
{
    /// <summary>
    /// Optional id chosen by the app. An entry saved offline is re-sent until the app hears
    /// back; if the first try did reach the server, the repeat finds this id and is not
    /// saved twice.
    /// </summary>
    public Guid? Id { get; set; }
}

public class CreateShagunCommandHandler : IRequestHandler<CreateShagunCommand, Result<Guid>>
{
    private readonly IUnitOfWork _unitOfWork;

    private readonly Byohar.Application.Interfaces.User.ITenantContext _tenant;

    public CreateShagunCommandHandler(IUnitOfWork unitOfWork, Byohar.Application.Interfaces.User.ITenantContext tenant)
    {
        _unitOfWork = unitOfWork;
        _tenant = tenant;
    }

    public async Task<Result<Guid>> Handle(CreateShagunCommand request, CancellationToken ct)
    {
        var error = ShagunRules.Validate(request);
        if (error != null) return Result<Guid>.Fail(error);

        // Tenant-filtered: a guest of another owner is simply "not found".
        if (_tenant.TenantId is not Guid weddingId) return Result<Guid>.Fail("Wedding not found.");
        await using var paymentLock = await _unitOfWork.LockWeddingAsync(weddingId, ct);
        var ceremony = await _unitOfWork.Repository<Guest>().Entities()
            .Where(x => x.Id == request.GuestId).Select(x => (Guid?)x.EventId).SingleOrDefaultAsync(ct);
        if (ceremony == null) return Result<Guid>.Fail("Guest not found.");

        if (request.Id is { } clientId && clientId != Guid.Empty)
        {
            var previous = await _unitOfWork.Repository<ShagunEntry>().Entities()
                .SingleOrDefaultAsync(x => x.Id == clientId, ct);
            if (previous != null)
                return previous.GuestId == request.GuestId && previous.CashAmount == request.CashAmount
                    && previous.Gifts == ShagunRules.Clean(request.Gifts)
                    && previous.Notes == ShagunRules.Clean(request.Notes)
                    ? Result<Guid>.Success(clientId, "Shagun saved.")
                    : Result<Guid>.Fail("This entry already exists with different details. Edit it instead.");
        }

        var entry = new ShagunEntry
        {
            Id = request.Id is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
            GuestId = request.GuestId,
            ReceiptEventId = ceremony.Value,
            CashAmount = decimal.Round(request.CashAmount, 2),
            Gifts = ShagunRules.Clean(request.Gifts),
            Notes = ShagunRules.Clean(request.Notes),
        };
        _unitOfWork.Repository<ShagunEntry>().Add(entry);
        await _unitOfWork.SaveAsync(ct);

        // The guest sees a thank-you on their card. Never let it undo a saved shagun.
        var thanked = false;
        try
        {
            await Byohar.Application.Features.Notifications.NotificationWriter
                .ShagunThanks(_unitOfWork, _tenant, entry.Id, entry.GuestId, ct);
            thanked = await _unitOfWork.SaveAsync(ct) > 0;
        }
        catch
        {
            // Thank-you is best effort; the owner can still thank them in person.
        }

        return Result<Guid>.Success(entry.Id, thanked ? "Shagun saved. Thank-you sent to their guest card." : "Shagun saved.");
    }
}

public class UpdateShagunCommand : ShagunRequest, IRequest<Result<Guid>>
{
    public Guid Id { get; set; }
}

public class UpdateShagunCommandHandler : IRequestHandler<UpdateShagunCommand, Result<Guid>>
{
    private readonly IUnitOfWork _unitOfWork;

    public UpdateShagunCommandHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<Result<Guid>> Handle(UpdateShagunCommand request, CancellationToken ct)
    {
        var error = ShagunRules.Validate(request);
        if (error != null) return Result<Guid>.Fail(error);

        var repo = _unitOfWork.Repository<ShagunEntry>();
        var entry = await repo.Entities().FirstOrDefaultAsync(x => x.Id == request.Id, ct);
        if (entry == null) return Result<Guid>.Fail("Shagun entry not found.");

        var guestExists = await _unitOfWork.Repository<Guest>().Entities()
            .AnyAsync(x => x.Id == request.GuestId, ct);
        if (!guestExists) return Result<Guid>.Fail("Guest not found.");

        entry.GuestId = request.GuestId;
        entry.CashAmount = decimal.Round(request.CashAmount, 2);
        entry.Gifts = ShagunRules.Clean(request.Gifts);
        entry.Notes = ShagunRules.Clean(request.Notes);
        repo.Update(entry);
        await _unitOfWork.SaveAsync(ct);

        return Result<Guid>.Success(entry.Id, "Shagun updated.");
    }
}

public class DeleteShagunCommand : IRequest<Result<Guid>>
{
    public Guid Id { get; set; }
}

public class DeleteShagunCommandHandler : IRequestHandler<DeleteShagunCommand, Result<Guid>>
{
    private readonly IUnitOfWork _unitOfWork;

    public DeleteShagunCommandHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<Result<Guid>> Handle(DeleteShagunCommand request, CancellationToken ct)
    {
        var repo = _unitOfWork.Repository<ShagunEntry>();
        var entry = await repo.Entities().FirstOrDefaultAsync(x => x.Id == request.Id, ct);
        if (entry == null) return Result<Guid>.Fail("Shagun entry not found.");

        // Soft delete keeps an audit trail of money records.
        entry.IsDeleted = true;
        entry.DeletedOn = DateTime.UtcNow;
        repo.Update(entry);
        await _unitOfWork.SaveAsync(ct);

        return Result<Guid>.Success(entry.Id, "Shagun entry removed.");
    }
}

#endregion
