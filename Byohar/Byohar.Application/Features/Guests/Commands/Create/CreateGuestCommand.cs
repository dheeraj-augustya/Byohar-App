using AutoMapper;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Requests.Addresses;
using Byohar.Application.Requests.Guests;
using Byohar.Domain.Entities.Addresses;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Byohar.Application.Features.Guests.Commands.Create;

public class CreateGuestCommand : GuestRequest, IRequest<Result<Guid>>
{
}

public class CreateGuestCommandHandler
    : IRequestHandler<CreateGuestCommand, Result<Guid>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ILogger<CreateGuestCommandHandler> _logger;

    private readonly Byohar.Application.Interfaces.Billing.ISubscriptionGuard _guard;
    private readonly Byohar.Application.Interfaces.User.ITenantContext _tenant;

    public CreateGuestCommandHandler(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ILogger<CreateGuestCommandHandler> logger,
        Byohar.Application.Interfaces.Billing.ISubscriptionGuard guard,
        Byohar.Application.Interfaces.User.ITenantContext tenant)
    {
        _guard = guard;
        _tenant = tenant;
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _logger = logger;
    }

    public async Task<Result<Guid>> Handle(
        CreateGuestCommand request,
        CancellationToken ct)
    {
        try
        {
            request.Tidy();
            if (request.EventId == Guid.Empty)
                return Result<Guid>.Fail("Event is required.");

            if (string.IsNullOrWhiteSpace(request.FirstName))
                return Result<Guid>.Fail("Guest name is required.");
            if (request.NameHi?.Length > GuestRequest.MaxNameHi) return Result<Guid>.Fail(GuestRequest.NameHiTooLong);

            var eventExists = await _unitOfWork
                .Repository<Event>()
                .Entities()
                .AnyAsync(x => x.Id == request.EventId, ct);

            if (!eventExists)
                return Result<Guid>.Fail("Event not found.");

            if (_tenant.TenantId is not { } tenantId) return Result<Guid>.Fail("Wedding not found.");
            await using var capacity = await _unitOfWork.LockWeddingAsync(tenantId, ct);
            if (await _guard.CanAddFamilyAsync(tenantId, byGuest: false, ct) is { } limit)
                return Result<Guid>.Fail(limit);

            Guid? addressId = request.AddressId;

            if (addressId.HasValue)
            {
                var addressExists = await _unitOfWork
                    .Repository<Address>()
                    .Entities()
                    .AnyAsync(x => x.Id == addressId.Value, ct);

                if (!addressExists)
                    return Result<Guid>.Fail("Address not found.");
            }
            else if (HasAddress(request.Address))
            {
                var address = _mapper.Map<Address>(request.Address);

                address.Id = Guid.NewGuid();

                _unitOfWork.Repository<Address>().Add(address);

                addressId = address.Id;
            }

            var guest = _mapper.Map<Guest>(request);

            guest.Id = Guid.NewGuid();
            guest.AddressId = addressId;
            guest.NameHi = Byohar.Application.Extensions.TextTidy.LineOrNull(request.NameHi);
            guest.CardCode = Byohar.Application.Features.Invites.ShortCode.New(12);
            guest.IsActive = request.IsActive;
            // Same rule as UpdateGuestCommand: a guest entry is at least one person.
            guest.TotalMembers = request.TotalMembers <= 0 ? 1 : request.TotalMembers;
            guest.CreatedOn = DateTime.UtcNow;

            _unitOfWork.Repository<Guest>().Add(guest);

            await _unitOfWork.SaveAsync(ct);

            _logger.LogInformation(
                "Guest created successfully: {GuestId}",
                guest.Id);

            return Result<Guid>.Success(
                guest.Id,
                "Guest created successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error occurred while creating guest");

            return Result<Guid>.Fail(ex.Message);
        }
    }

    // Mirrors UpdateGuestCommandHandler.HasAddress: an all-blank address
    // object must not create an empty Addresses row.
    private static bool HasAddress(AddressRequest? address)
    {
        return address != null &&
               (
                   !string.IsNullOrWhiteSpace(address.AddressLine1) ||
                   !string.IsNullOrWhiteSpace(address.AddressLine2) ||
                   !string.IsNullOrWhiteSpace(address.City) ||
                   !string.IsNullOrWhiteSpace(address.State) ||
                   !string.IsNullOrWhiteSpace(address.PinCode)
               );
    }
}
