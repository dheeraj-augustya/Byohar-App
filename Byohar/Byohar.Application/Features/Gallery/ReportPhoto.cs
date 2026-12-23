using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Gallery;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Gallery;

/// <summary>The photo someone wants to report. Null when they may not see it, or it is gone.</summary>
public class FindReportedPhotoQuery : IRequest<ReportedPhoto?>
{
    public Guid Id { get; set; }
    public string? CardCode { get; set; }
}

public record ReportedPhoto(Guid PhotoId, Guid TenantId, Guid? ReportedByGuestId);

public class FindReportedPhotoQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    : IRequestHandler<FindReportedPhotoQuery, ReportedPhoto?>
{
    public async Task<ReportedPhoto?> Handle(FindReportedPhotoQuery request, CancellationToken ct)
    {
        var (ok, guest) = await GalleryRules.Caller(uow, tenant, request.CardCode, ct);
        if (!ok || tenant.TenantId is not { } tenantId) return null;
        var exists = await uow.Repository<GalleryPhoto>().Entities().AsNoTracking().AnyAsync(p => p.Id == request.Id, ct);
        return exists ? new ReportedPhoto(request.Id, tenantId, guest?.Id) : null;
    }
}
