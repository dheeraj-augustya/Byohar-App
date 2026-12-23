using AutoMapper;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Requests.Events;
using Byohar.Domain.Entities.Events;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;
using MediatR;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text;

namespace Byohar.Application.Features.Events.Commands.Create;

public class CreateEventCommand : EventRequest, IRequest<Result<Guid>>
{
}

public class CreateEventCommandHandler
    : IRequestHandler<CreateEventCommand, Result<Guid>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ILogger<CreateEventCommandHandler> _logger;

    private readonly Byohar.Application.Interfaces.Billing.ISubscriptionGuard _guard;
    private readonly Byohar.Application.Interfaces.User.ITenantContext _tenant;

    public CreateEventCommandHandler(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ILogger<CreateEventCommandHandler> logger,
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
        CreateEventCommand request,
        CancellationToken ct)
    {
        try
        {
            request.Tidy();
            if (!MapLink.TryRead(request.MapUrl, out var mapUrl)) return Result<Guid>.Fail(MapLink.Invalid);
            request.MapUrl = mapUrl;
            if (request.HindiProblem() is { } problem) return Result<Guid>.Fail(problem);

            var repo = _unitOfWork.Repository<Event>();

            if (_tenant.TenantId is { } tenantId
                && await _guard.CanAddCeremonyAsync(tenantId, ct) is { } limit)
                return Result<Guid>.Fail(limit);

            bool exists = await repo.Entities()
                .AnyAsync(x => x.Title == request.Title, ct);

            if (exists)
            {
                _logger.LogWarning(
                    "Event already exists with title: {Title}",
                    request.Title);

                return Result<Guid>.Fail(
                    $"Event '{request.Title}' already exists.");
            }

            var entity = _mapper.Map<Event>(request);

            entity.Date = request.Date.Date;
            request.ApplyHindi(entity);
            repo.Add(entity);

            await _unitOfWork.SaveAsync(ct);

            _logger.LogInformation(
                "Event created successfully: {EventId}",
                entity.Id);

            return Result<Guid>.Success(
                entity.Id,
                "Event created successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error occurred while creating event");

            return Result<Guid>.Fail(ex.Message);
        }
    }
}