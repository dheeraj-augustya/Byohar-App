using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

// The invitation pages guests open from WhatsApp (no login: the card code is the access).

/// <summary>One guest's invitation card as a full HTML page.</summary>
public class GetInvitationPageQuery : IRequest<Result<string>>
{
    public string CardCode { get; set; } = string.Empty;
}

/// <summary>
/// A design with a sample guest. With a wedding's invite code (already public: it's in the
/// wedding QR) it shows that wedding's name and ceremonies, so owners see their own details.
/// </summary>
public class GetInvitationSampleQuery : IRequest<Result<string>>
{
    public Guid TemplateId { get; set; }
    public string? InviteCode { get; set; }

    /// <summary>Null = the wedding's own card language, or English without a wedding.</summary>
    public CardLanguage? Language { get; set; }
}

public class InvitationPageQueryHandler :
    IRequestHandler<GetInvitationPageQuery, Result<string>>,
    IRequestHandler<GetInvitationSampleQuery, Result<string>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;
    private readonly IInvitationLinks _links;

    public InvitationPageQueryHandler(IUnitOfWork uow, ITenantContext tenant, IInvitationLinks links)
    {
        _uow = uow;
        _tenant = tenant;
        _links = links;
    }

    public async Task<Result<string>> Handle(GetInvitationPageQuery request, CancellationToken ct)
    {
        var guest = await InviteLookups.ResolveCard(_uow, _tenant, request.CardCode, ct);
        if (guest == null) return Result<string>.Fail(InviteLookups.CardNotFound);

        var invitation = await InvitationComposer.ForGuest(_uow, _links, guest, ct);
        return invitation == null
            ? Result<string>.Fail(InvitationComposer.NoDesign)
            : Html(invitation.Page);
    }

    public async Task<Result<string>> Handle(GetInvitationSampleQuery request, CancellationToken ct)
    {
        var template = await _uow.Repository<InvitationTemplate>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == request.TemplateId, ct);
        if (template == null) return Result<string>.Fail("Design not found.");
        await Themes.DesignFonts.RefreshAsync(_uow, ct);

        string? weddingName = null;
        if (template.Kind == DesignKind.ShagunBook)
        {
            if (!string.IsNullOrWhiteSpace(request.InviteCode)
                && await InviteLookups.ResolveInvite(_uow, _tenant, request.InviteCode, ct) is { } owner)
                weddingName = owner.Name;
            return Html(Byohar.Application.Features.ShagunBook.ShagunBookDocument.Page(template.ToDesign(_links),
                Byohar.Application.Features.ShagunBook.ShagunBookBuilder.Sample(weddingName, request.Language ?? CardLanguage.English)));
        }
        List<Event>? events = null;
        string? hostFamily = null, contact = null, sealText = null;
        var top = CardTopChoice.DefaultOf(template);
        var language = request.Language ?? CardLanguage.English;
        if (!string.IsNullOrWhiteSpace(request.InviteCode)
            && await InviteLookups.ResolveInvite(_uow, _tenant, request.InviteCode, ct) is { } wedding)
        {
            language = request.Language ?? wedding.CardLanguage;
            weddingName = InvitationModels.Pick(language, wedding.NameHi, wedding.Name);
            hostFamily = InvitationModels.Pick(language, wedding.HostFamilyHi, wedding.HostFamily);
            contact = wedding.Contact;
            sealText = wedding.SealText;
            // Another design is shown as it would look once chosen.
            top = CardTopChoice.Of(wedding);
            if ((await InvitationComposer.DesignFor(_uow, wedding.InvitationTemplateId, ct))?.Id != template.Id) top = top.On(template);
            events = await _uow.Repository<Event>().Entities().AsNoTracking().Where(e => e.IsActive).ToListAsync(ct);
        }

        var texts = await CardTexts.LoadAsync(_uow, ct);
        var model = InvitationModels.Sample(weddingName, events, hostFamily: hostFamily, contact: contact,
            language: language, texts: texts, head: await top.HeadAsync(_uow, language, texts, ct, forWeb: true), sealText: sealText);
        return Html(InvitationDocument.Page(template.ToDesign(_links, language), model));
    }

    // Not Result<string>.Success(html): with T = string that call binds to Success(string message).
    private static Result<string> Html(string page) => new() { Succeeded = true, Data = page };
}
