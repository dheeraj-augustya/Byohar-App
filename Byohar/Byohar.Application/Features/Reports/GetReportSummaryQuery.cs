using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Shagun;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Reports;

/// <summary>Wedding report (PRD §11): invited, attended, absent, cash and gifts.</summary>
public class ReportSummaryResponse
{
    public int InvitedFamilies { get; set; }
    public int InvitedPeople { get; set; }
    public int ArrivedFamilies { get; set; }
    public int ArrivedPeople { get; set; }
    public int AbsentFamilies { get; set; }
    public decimal TotalCash { get; set; }
    public int GiftCount { get; set; }
    public int ShagunEntries { get; set; }
    public int InactiveFamiliesGaveShagun { get; set; }
    public int FamiliesGaveShagun { get; set; }
    public List<EventReport> Events { get; set; } = new();
}

public class EventReport
{
    public Guid EventId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public int InvitedFamilies { get; set; }
    public int ArrivedFamilies { get; set; }
    public decimal TotalCash { get; set; }
}

public class GetReportSummaryQuery : IRequest<Result<ReportSummaryResponse>>, Byohar.Application.Interfaces.Common.ITenantCachedQuery { }

public class GetReportSummaryQueryHandler : IRequestHandler<GetReportSummaryQuery, Result<ReportSummaryResponse>>
{
    private readonly IUnitOfWork _unitOfWork;

    public GetReportSummaryQueryHandler(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<Result<ReportSummaryResponse>> Handle(GetReportSummaryQuery request, CancellationToken ct)
    {
        // Only active invitations count; inactive guests were removed from the list.
        var guests = await _unitOfWork.Repository<Guest>().Entities()
            .Where(g => g.IsActive)
            .Select(g => new { g.Id, g.EventId, g.TotalMembers, Arrived = g.ArrivedOn != null })
            .AsNoTracking()
            .ToListAsync(ct);

        var shagun = await _unitOfWork.Repository<ShagunEntry>().Entities()
            .Where(s => s.Guest != null && !s.Guest.IsDeleted)
            .Select(s => new { s.GuestId, EventId = s.ReceiptEventId, s.Guest!.IsActive, s.CashAmount, s.Gifts })
            .AsNoTracking()
            .ToListAsync(ct);

        var events = await _unitOfWork.Repository<Event>().Entities()
            .Select(e => new { e.Id, e.Title, e.Date })
            .AsNoTracking()
            .ToListAsync(ct);

        var report = new ReportSummaryResponse
        {
            InvitedFamilies = guests.Count,
            InvitedPeople = guests.Sum(g => Math.Max(1, g.TotalMembers)),
            ArrivedFamilies = guests.Count(g => g.Arrived),
            ArrivedPeople = guests.Where(g => g.Arrived).Sum(g => Math.Max(1, g.TotalMembers)),
            TotalCash = shagun.Sum(s => s.CashAmount),
            GiftCount = shagun.Count(s => !string.IsNullOrWhiteSpace(s.Gifts)),
            ShagunEntries = shagun.Count,
            InactiveFamiliesGaveShagun = shagun.Where(s => !s.IsActive).Select(s => s.GuestId).Distinct().Count(),
            FamiliesGaveShagun = shagun.Select(s => s.GuestId).Distinct().Count(),
            Events = events
                .OrderBy(e => e.Date)
                .Select(e => new EventReport
                {
                    EventId = e.Id,
                    Title = e.Title,
                    Date = e.Date,
                    InvitedFamilies = guests.Count(g => g.EventId == e.Id),
                    ArrivedFamilies = guests.Count(g => g.EventId == e.Id && g.Arrived),
                    TotalCash = shagun.Where(s => s.EventId == e.Id).Sum(s => s.CashAmount),
                })
                .ToList(),
        };
        report.AbsentFamilies = report.InvitedFamilies - report.ArrivedFamilies;

        return Result<ReportSummaryResponse>.Success(report);
    }
}
