using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

// Platform admin: old versions of a design, and who may choose it.

public record DesignVersionDto(int Number, DateTime PublishedOn, string? PublishedBy, bool IsLive);

public class GetDesignVersionsQuery : IRequest<Result<List<DesignVersionDto>>>
{
    public Guid Id { get; set; }
}

/// <summary>Puts an old version in the editor as the draft. Customers see it only once it is published again.</summary>
public class RestoreDesignVersionCommand : IRequest<Result<InvitationTemplateDto>>
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public string? Editor { get; set; }
}

public class DiscardDesignDraftCommand : IRequest<Result<InvitationTemplateDto>>
{
    public Guid Id { get; set; }
}

/// <summary>Whether owners can choose the design, and its place in their list. Works at once, without publishing.</summary>
public class ShowDesignCommand : IRequest<Result<InvitationTemplateDto>>
{
    public Guid Id { get; set; }
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
}

public class DesignVersionHandler(IUnitOfWork uow) :
    IRequestHandler<GetDesignVersionsQuery, Result<List<DesignVersionDto>>>,
    IRequestHandler<RestoreDesignVersionCommand, Result<InvitationTemplateDto>>,
    IRequestHandler<DiscardDesignDraftCommand, Result<InvitationTemplateDto>>,
    IRequestHandler<ShowDesignCommand, Result<InvitationTemplateDto>>
{
    private const string NotFound = "Design not found.";

    private Task<InvitationTemplate?> FindAsync(Guid id, CancellationToken ct) =>
        uow.Repository<InvitationTemplate>().Entities().FirstOrDefaultAsync(t => t.Id == id, ct);

    private async Task<Result<InvitationTemplateDto>> SavedAsync(InvitationTemplate t, string message, CancellationToken ct)
    {
        await uow.SaveAsync(ct);
        return Result<InvitationTemplateDto>.Success(InvitationTemplateMapping.ToDto(t, await InvitationTemplateMapping.WeddingsUsingAsync(uow, t, ct)), message);
    }

    public async Task<Result<List<DesignVersionDto>>> Handle(GetDesignVersionsQuery request, CancellationToken ct)
    {
        var live = await uow.Repository<InvitationTemplate>().Entities().Where(t => t.Id == request.Id).Select(t => t.Version).FirstOrDefaultAsync(ct);
        return Result<List<DesignVersionDto>>.Success(await uow.Repository<DesignVersion>().Entities().AsNoTracking()
            .Where(v => v.DesignId == request.Id).OrderByDescending(v => v.Number)
            .Select(v => new DesignVersionDto(v.Number, v.PublishedOn, v.PublishedBy, v.Number == live)).ToListAsync(ct));
    }

    public async Task<Result<InvitationTemplateDto>> Handle(RestoreDesignVersionCommand request, CancellationToken ct)
    {
        if (await FindAsync(request.Id, ct) is not { } design) return Result<InvitationTemplateDto>.Fail(NotFound);
        var old = await uow.Repository<DesignVersion>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(v => v.DesignId == request.Id && v.Number == request.Number, ct);
        if (old == null) return Result<InvitationTemplateDto>.Fail("This version was not found.");
        (design.DraftJson, design.DraftOn, design.DraftBy) = (old.ContentJson, DateTime.UtcNow, request.Editor);
        return await SavedAsync(design, $"Version {old.Number} is now your draft. Check it, then publish it.", ct);
    }

    public async Task<Result<InvitationTemplateDto>> Handle(DiscardDesignDraftCommand request, CancellationToken ct)
    {
        if (await FindAsync(request.Id, ct) is not { } design) return Result<InvitationTemplateDto>.Fail(NotFound);
        (design.DraftJson, design.DraftOn, design.DraftBy) = (null, null, null);
        return await SavedAsync(design, "Draft removed. This is what customers see.", ct);
    }

    public async Task<Result<InvitationTemplateDto>> Handle(ShowDesignCommand request, CancellationToken ct)
    {
        if (await FindAsync(request.Id, ct) is not { } design) return Result<InvitationTemplateDto>.Fail(NotFound);
        if (design.IsDefault && !request.IsActive)
            return Result<InvitationTemplateDto>.Fail("The default design can't be hidden. Make another design the default first.");
        if (request.IsActive && design.Version == 0) return Result<InvitationTemplateDto>.Fail("Publish this design first.");
        (design.IsActive, design.SortOrder) = (request.IsActive, request.SortOrder);
        return await SavedAsync(design, request.IsActive ? "Owners can choose this design." : "Hidden from owners.", ct);
    }
}
