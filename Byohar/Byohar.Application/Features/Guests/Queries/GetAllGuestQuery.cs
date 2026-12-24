using Byohar.Application.Mappings;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Requests;
using Byohar.Application.Responses.Guests;
using Byohar.Application.Specifications.Guests;
using Byohar.Domain.Entities.Guests;
using Byohar.Infrastructure.Extensions;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text;

namespace Byohar.Application.Features.Guests.Queries
{
    public class GetAllGuestQuery : FilterPagedRequest, IRequest<Result<PaginatedResult<GuestResponse>>>,
        Byohar.Application.Interfaces.Common.ITenantCachedQuery
    {
        public Guid? EventId { get; set; }

        public bool? IsActive { get; set; } = true;
    }

    public class GetAllGuestQueryHandler
        : IRequestHandler<GetAllGuestQuery, Result<PaginatedResult<GuestResponse>>>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly ILogger<GetAllGuestQueryHandler> _logger;

        public GetAllGuestQueryHandler(IUnitOfWork unitOfWork, ILogger<GetAllGuestQueryHandler> logger)
        {
            _unitOfWork = unitOfWork;
            _logger = logger;
        }

        public async Task<Result<PaginatedResult<GuestResponse>>> Handle(
            GetAllGuestQuery request,
            CancellationToken ct)
        {
            try
            {
                var guestFilter = new GuestFilterSpecification(request);

                var query = _unitOfWork
                    .Repository<Guest>()
                    .Entities()
                    .Include(x => x.Address)
                    .Include(x => x.InvitedBy)
                    .AsNoTracking()
                    .Specify(guestFilter)
                    .OrderByDescending(x => x.CreatedOn);

                var pagedData = await query.ToPaginatedListAsync(
                    request.PageNumber,
                    request.PageSize);

                var result = pagedData.Map(g => g.ToResponse());

                return Result<PaginatedResult<GuestResponse>>.Success(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving guests");
                return Result<PaginatedResult<GuestResponse>>.Fail("Something went wrong");
            }
        }
    }
}
