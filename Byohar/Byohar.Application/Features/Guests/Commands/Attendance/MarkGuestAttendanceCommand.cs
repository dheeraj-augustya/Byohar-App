using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Guests;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Guests.Commands.Attendance;

/// <summary>Checks a guest family in at the venue, or undoes the check-in.</summary>
public class MarkGuestAttendanceCommand : IRequest<Result<DateTime?>>
{
    public Guid Id { get; set; }
    public bool Arrived { get; set; } = true;

    /// <summary>
    /// When the phone saw them arrive. Set by the app when a check-in made offline syncs
    /// later, so the report shows the real arrival time. Ignored if in the future or
    /// more than 3 days old.
    /// </summary>
    public DateTime? ArrivedAt { get; set; }
}

public class MarkGuestAttendanceCommandHandler
    : IRequestHandler<MarkGuestAttendanceCommand, Result<DateTime?>>
{
    private readonly IUnitOfWork _unitOfWork;

    public MarkGuestAttendanceCommandHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<Result<DateTime?>> Handle(MarkGuestAttendanceCommand request, CancellationToken ct)
    {
        var repo = _unitOfWork.Repository<Guest>();
        var guest = await repo.Entities().FirstOrDefaultAsync(x => x.Id == request.Id, ct);
        if (guest == null)
            return Result<DateTime?>.Fail("Guest not found.");

        // Keep the first check-in time if they are marked arrived twice.
        var now = DateTime.UtcNow;
        var seen = request.ArrivedAt?.ToUniversalTime();
        var when = seen is { } t && t <= now.AddMinutes(5) && t >= now.AddDays(-3) ? (t > now ? now : t) : now;
        guest.ArrivedOn = request.Arrived ? guest.ArrivedOn ?? when : null;
        repo.Update(guest);
        await _unitOfWork.SaveAsync(ct);

        return Result<DateTime?>.Success(
            guest.ArrivedOn,
            request.Arrived ? "Marked as arrived." : "Check-in removed.");
    }
}
