using Byohar.Application.Extensions;
using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Billing;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Application.Features.Invitations;

// The wedding owner: pick a design, send one guest their invitation, or send everyone's.

// ─────────────────────────────── DTOs ───────────────────────────────

public class InvitationDesignOption
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Category { get; set; }
    public string AccentColor { get; set; } = string.Empty;
    public string? CoverImageUrl { get; set; }
    public bool IsDefault { get; set; }

    /// <summary>Opens the design with a sample guest and this wedding's ceremonies.</summary>
    public string PreviewUrl { get; set; } = string.Empty;
}

public class InvitationOverview
{
    /// <summary>The design guests see (the chosen one, or the default).</summary>
    public Guid? SelectedTemplateId { get; set; }

    /// <summary>False when the wedding follows the platform default.</summary>
    public bool ChoseDesign { get; set; }

    public List<InvitationDesignOption> Designs { get; set; } = new();

    /// <summary>What stands at the top of the card; null = never chosen (a wedding from before symbols).</summary>
    public CardTop? Top { get; set; }
    public Guid? SymbolId { get; set; }

    /// <summary>The blessing line on the card, in the card language.</summary>
    public string? Line { get; set; }

    /// <summary>The family's own words on the seal; empty = the usual ones.</summary>
    public string? SealText { get; set; }

    /// <summary>The design has a round seal whose words can be changed.</summary>
    public bool HasSeal { get; set; }

    public CardTopOptions? TopOptions { get; set; }

    /// <summary>The language of every card and guest link.</summary>
    public CardLanguage CardLanguage { get; set; }

    /// <summary>The couple's names as typed, and for Hindi cards.</summary>
    public string WeddingName { get; set; } = string.Empty;
    public string? WeddingNameHi { get; set; }

    /// <summary>The inviting family on Hindi cards; empty = <see cref="HostFamily"/>.</summary>
    public string? HostFamilyHi { get; set; }

    /// <summary>The inviting family printed on cards; empty = "The Family".</summary>
    public string? HostFamily { get; set; }

    /// <summary>Who guests can call for help, printed on cards.</summary>
    public string? Contact { get; set; }

    /// <summary>The server sends WhatsApp messages itself (no tap per guest).</summary>
    public bool WhatsAppAutomatic { get; set; }

    public bool AutoSendInvitations { get; set; }

    public int Families { get; set; }
    public int Invited { get; set; }
    public int NotInvited { get; set; }
    public int NotInvitedWithoutMobile { get; set; }
}

public class InvitationSendResponse
{
    /// <summary>True when the server delivered it on WhatsApp; false = the owner sends it with <see cref="WhatsAppUrl"/>.</summary>
    public bool SentAutomatically { get; set; }

    public string Message { get; set; } = string.Empty;
    public string InvitationUrl { get; set; } = string.Empty;

    /// <summary>wa.me chat with the message filled in; null when the guest has no usable mobile number.</summary>
    public string? WhatsAppUrl { get; set; }

    public DateTime SentOn { get; set; }

    /// <summary>Why automatic sending didn't happen, when it was expected to.</summary>
    public string? Note { get; set; }
}

// ─────────────────────────────── Overview ───────────────────────────────

public class GetInvitationOverviewQuery : IRequest<Result<InvitationOverview>> { }

public class GetInvitationOverviewQueryHandler : IRequestHandler<GetInvitationOverviewQuery, Result<InvitationOverview>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;
    private readonly IInvitationLinks _links;
    private readonly IWhatsAppSender _whatsApp;

    public GetInvitationOverviewQueryHandler(IUnitOfWork uow, ITenantContext tenant, IInvitationLinks links,
        IWhatsAppSender whatsApp)
    {
        _uow = uow;
        _tenant = tenant;
        _links = links;
        _whatsApp = whatsApp;
    }

    public async Task<Result<InvitationOverview>> Handle(GetInvitationOverviewQuery request, CancellationToken ct)
    {
        var wedding = await _uow.Repository<TenantEntity>().Entities()
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId, ct);
        if (wedding == null) return Result<InvitationOverview>.Fail("Wedding not found.");
        if (string.IsNullOrEmpty(wedding.InviteCode))
        {
            // Without it a preview could only show sample names, not this family's names, symbol and line.
            wedding.InviteCode = ShortCode.New(10);
            await _uow.SaveAsync(ct);
        }

        var selected = await InvitationComposer.DesignFor(_uow, wedding.InvitationTemplateId, ct);
        var designs = await _uow.Repository<InvitationTemplate>().Entities().AsNoTracking()
            .Where(t => t.Kind == DesignKind.Invitation && (t.IsActive || t.Id == wedding.InvitationTemplateId))
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new InvitationDesignOption
            {
                Id = t.Id,
                Name = t.Name,
                Description = t.Description,
                Category = t.Category,
                AccentColor = t.AccentColor,
                CoverImageUrl = t.CoverImageUrl,
                IsDefault = t.IsDefault,
            })
            .ToListAsync(ct);
        foreach (var d in designs)
        {
            d.PreviewUrl = _links.Sample(d.Id, wedding.InviteCode);
            d.CoverImageUrl = _links.ShareImage(d.CoverImageUrl);
        }

        var texts = await CardTexts.LoadAsync(_uow, ct);
        var top = CardTopChoice.Of(wedding);
        var line = top.Top == null ? CardHead.PlainLine(texts, wedding.CardLanguage)
            : (await top.HeadAsync(_uow, wedding.CardLanguage, texts, ct, forWeb: true))!.Line;

        var guests = _uow.Repository<Guest>().Entities().AsNoTracking().Where(g => g.IsActive);
        var counts = await guests
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Families = g.Count(),
                Invited = g.Count(x => x.InvitationSentOn != null),
                NoMobile = g.Count(x => x.InvitationSentOn == null && (x.MobileNumber == null || x.MobileNumber == "")),
            })
            .FirstOrDefaultAsync(ct);

        return Result<InvitationOverview>.Success(new InvitationOverview
        {
            SelectedTemplateId = selected?.Id,
            ChoseDesign = wedding.InvitationTemplateId != null,
            Designs = designs,
            Top = top.Top,
            SymbolId = top.SymbolId,
            Line = line,
            SealText = wedding.SealText,
            HasSeal = selected?.Html.Contains("{{sealText}}") == true,
            TopOptions = await CardTopOptions.LoadAsync(_uow, _links, wedding, selected, texts, ct),
            CardLanguage = wedding.CardLanguage,
            WeddingName = wedding.Name,
            WeddingNameHi = wedding.NameHi,
            HostFamily = wedding.HostFamily,
            HostFamilyHi = wedding.HostFamilyHi,
            Contact = wedding.Contact,
            WhatsAppAutomatic = _whatsApp.IsConfigured,
            AutoSendInvitations = wedding.AutoSendInvitations,
            Families = counts?.Families ?? 0,
            Invited = counts?.Invited ?? 0,
            NotInvited = (counts?.Families ?? 0) - (counts?.Invited ?? 0),
            NotInvitedWithoutMobile = counts?.NoMobile ?? 0,
        });
    }
}

// ─────────────────────────────── Settings ───────────────────────────────

public class UpdateInvitationSettingsCommand : IRequest<Result<bool>>
{
    /// <summary>Design to use; null = follow the platform default.</summary>
    public Guid? TemplateId { get; set; }

    public bool AutoSendInvitations { get; set; } = true;

    /// <summary>Null (an older app) leaves it as it is.</summary>
    public CardLanguage? CardLanguage { get; set; }
}

public class UpdateInvitationSettingsCommandHandler : IRequestHandler<UpdateInvitationSettingsCommand, Result<bool>>
{
    private readonly IUnitOfWork _uow;
    private readonly ITenantContext _tenant;

    public UpdateInvitationSettingsCommandHandler(IUnitOfWork uow, ITenantContext tenant)
    {
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<bool>> Handle(UpdateInvitationSettingsCommand request, CancellationToken ct)
    {
        var wedding = await _uow.Repository<TenantEntity>().Entities()
            .FirstOrDefaultAsync(t => t.Id == _tenant.TenantId, ct);
        if (wedding == null) return Result<bool>.Fail("Wedding not found.");

        if (request.TemplateId is { } id && id != wedding.InvitationTemplateId
            && !await _uow.Repository<InvitationTemplate>().Entities().AnyAsync(t => t.Id == id && t.IsActive && t.Kind == DesignKind.Invitation, ct))
            return Result<bool>.Fail("That design is no longer available. Please choose another.");

        if (request.CardLanguage is { } language)
        {
            if (!Enum.IsDefined(language)) return Result<bool>.Fail("Choose English or Hindi.");
            wedding.CardLanguage = language;
        }
        var before = await InvitationComposer.DesignFor(_uow, wedding.InvitationTemplateId, ct);
        var after = await InvitationComposer.DesignFor(_uow, request.TemplateId, ct);
        wedding.InvitationTemplateId = request.TemplateId;
        if (after != null && after.Id != before?.Id) CardTopChoice.Of(wedding).On(after).ApplyTo(wedding);
        wedding.AutoSendInvitations = request.AutoSendInvitations;
        await _uow.SaveAsync(ct);
        return Result<bool>.Success(true, "Invitation settings saved.");
    }
}

// ─────────────────────────────── Top of the card ───────────────────────────────

/// <summary>What stands at the top of every card of this wedding.</summary>
public class UpdateCardTopCommand : IRequest<Result<bool>>
{
    public CardTop Top { get; set; }

    /// <summary>Needed when <see cref="Top"/> is a symbol.</summary>
    public Guid? SymbolId { get; set; }

    /// <summary>The blessing line in the wedding's card language; empty = no line.</summary>
    public string? Line { get; set; }

    /// <summary>The words on the seal of a card without symbol and line; empty = the usual ones.</summary>
    public string? SealText { get; set; }
}

public class UpdateCardTopCommandHandler(IUnitOfWork uow, ITenantContext tenant) : IRequestHandler<UpdateCardTopCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(UpdateCardTopCommand request, CancellationToken ct)
    {
        var line = TextTidy.LineOrNull(request.Line);
        var seal = TextTidy.LineOrNull(request.SealText);
        if (line?.Length > CardTopChoice.MaxLine) return Result<bool>.Fail(CardTopChoice.LineTooLong);
        if (seal?.Length > CardTopChoice.MaxSeal) return Result<bool>.Fail("The seal text is too long (24 letters max).");

        var wedding = await uow.Repository<TenantEntity>().Entities().FirstOrDefaultAsync(t => t.Id == tenant.TenantId, ct);
        if (wedding == null) return Result<bool>.Fail("Wedding not found.");
        var design = await InvitationComposer.DesignFor(uow, wedding.InvitationTemplateId, ct);
        if (await CardTopChoice.ProblemAsync(uow, request.Top, request.SymbolId, wedding, design, ct) is { } problem) return Result<bool>.Fail(problem);

        var symbolId = request.Top == CardTop.Symbol ? request.SymbolId : null;
        // The other language's own line belongs to the old symbol, so it goes when the symbol changes.
        var same = wedding.CardTop == request.Top && wedding.CardSymbolId == symbolId;
        var texts = await CardTexts.LoadAsync(uow, ct);
        var usual = (await CardHead.LoadAsync(uow, request.Top, symbolId, null, wedding.CardLanguage, texts, ct, forWeb: true)).Line;
        var own = request.Top == CardTop.Nothing || line == usual ? null : line ?? "";
        var hindi = wedding.CardLanguage == CardLanguage.Hindi;
        new CardTopChoice(request.Top, symbolId, hindi ? (same ? wedding.CardLineEn : null) : own, hindi ? own : same ? wedding.CardLineHi : null, true)
            .ApplyTo(wedding);
        if (request.Top == CardTop.Nothing) wedding.SealText = seal;
        await uow.SaveAsync(ct);
        return Result<bool>.Success(true, "The top of your card is saved.");
    }
}

// ─────────────────────────────── Card details ───────────────────────────────

/// <summary>
/// What every card of this wedding says about the hosts. Empty clears a field; a missing Hindi
/// field (an older app) stays as it is.
/// </summary>
public class UpdateCardDetailsCommand : IRequest<Result<bool>>
{
    public string? HostFamily { get; set; }
    public string? Contact { get; set; }
    public string? WeddingNameHi { get; set; }
    public string? HostFamilyHi { get; set; }
}

public class UpdateCardDetailsCommandHandler(IUnitOfWork uow, ITenantContext tenant)
    : IRequestHandler<UpdateCardDetailsCommand, Result<bool>>
{
    private const int MaxLength = 80;

    public async Task<Result<bool>> Handle(UpdateCardDetailsCommand request, CancellationToken ct)
    {
        var hostFamily = TextTidy.LineOrNull(request.HostFamily);
        var contact = TextTidy.LineOrNull(request.Contact);
        var hostFamilyHi = TextTidy.LineOrNull(request.HostFamilyHi);
        var nameHi = TextTidy.LineOrNull(request.WeddingNameHi);
        if (hostFamily?.Length > MaxLength || hostFamilyHi?.Length > MaxLength) return Result<bool>.Fail("Family name is too long (80 characters max).");
        if (contact?.Length > MaxLength) return Result<bool>.Fail("Contact is too long (80 characters max).");
        if (nameHi?.Length > Byohar.Application.Requests.Guests.GuestRequest.MaxNameHi)
            return Result<bool>.Fail(Byohar.Application.Requests.Guests.GuestRequest.NameHiTooLong);

        var wedding = await uow.Repository<TenantEntity>().Entities()
            .FirstOrDefaultAsync(t => t.Id == tenant.TenantId, ct);
        if (wedding == null) return Result<bool>.Fail("Wedding not found.");

        wedding.HostFamily = hostFamily;
        wedding.Contact = contact;
        if (request.HostFamilyHi != null) wedding.HostFamilyHi = hostFamilyHi;
        if (request.WeddingNameHi != null) wedding.NameHi = nameHi;
        await uow.SaveAsync(ct);
        return Result<bool>.Success(true, "Card details saved.");
    }
}

// ─────────────────────────────── Hindi function name ───────────────────────────────

/// <summary>What a Hindi card says for a ceremony name when the owner leaves its Hindi name empty.</summary>
public class HindiTitleResponse
{
    public CardLanguage CardLanguage { get; set; }

    /// <summary>"हल्दी" for "Haldi"; null when the name isn't a common one, so it's shown as typed.</summary>
    public string? Title { get; set; }
}

public class GetHindiTitleQuery : IRequest<Result<HindiTitleResponse>>
{
    public string? Title { get; set; }
}

public class GetHindiTitleQueryHandler(IUnitOfWork uow, ITenantContext tenant)
    : IRequestHandler<GetHindiTitleQuery, Result<HindiTitleResponse>>
{
    public async Task<Result<HindiTitleResponse>> Handle(GetHindiTitleQuery request, CancellationToken ct)
    {
        var language = await uow.Repository<TenantEntity>().Entities().AsNoTracking()
            .Where(t => t.Id == tenant.TenantId).Select(t => t.CardLanguage).FirstOrDefaultAsync(ct);
        return Result<HindiTitleResponse>.Success(new HindiTitleResponse
        {
            CardLanguage = language,
            Title = FunctionNames.Hindi(request.Title, await CardTexts.LoadAsync(uow, ct)),
        });
    }
}

// ─────────────────────────────── Send one ───────────────────────────────

public class SendInvitationCommand : IRequest<Result<InvitationSendResponse>>
{
    public Guid GuestId { get; set; }
}

public class SendInvitationCommandHandler : IRequestHandler<SendInvitationCommand, Result<InvitationSendResponse>>
{
    private readonly IUnitOfWork _uow;
    private readonly IInvitationLinks _links;
    private readonly IWhatsAppSender _whatsApp;
    private readonly IWeddingFeatures _features;
    private readonly ITenantContext _tenant;

    public SendInvitationCommandHandler(IUnitOfWork uow, IInvitationLinks links, IWhatsAppSender whatsApp,
        IWeddingFeatures features, ITenantContext tenant)
    {
        _uow = uow;
        _links = links;
        _whatsApp = whatsApp;
        _features = features;
        _tenant = tenant;
    }

    public async Task<Result<InvitationSendResponse>> Handle(SendInvitationCommand request, CancellationToken ct)
    {
        if (_tenant.TenantId is { } tenantId
            && await _features.BlockedAsync(tenantId, Byohar.Domain.Entities.Tenant.WeddingFeatures.SendInvitations, ct) is { } off)
            return Result<InvitationSendResponse>.Fail(off);

        var guests = _uow.Repository<Guest>();
        var guest = await guests.Entities()
            .Include(g => g.InvitedBy)
            .FirstOrDefaultAsync(g => g.Id == request.GuestId, ct);
        if (guest == null) return Result<InvitationSendResponse>.Fail("Guest not found.");
        if (!guest.IsActive) return Result<InvitationSendResponse>.Fail("This guest is inactive. Make them active first.");

        var invitation = await InvitationComposer.ForGuest(_uow, _links, guest, ct);
        if (invitation == null) return Result<InvitationSendResponse>.Fail(InvitationComposer.NoDesign);

        var message = invitation.Message;
        var response = new InvitationSendResponse
        {
            Message = message,
            InvitationUrl = invitation.Model.Links.Invitation,
            WhatsAppUrl = WhatsAppNumber.ChatLink(guest.MobileNumber, message),
        };

        var to = WhatsAppNumber.Normalize(guest.MobileNumber);
        if (_whatsApp.IsConfigured && to != null)
        {
            if (guest.InvitationClaimId != null)
                return Result<InvitationSendResponse>.Fail("Delivery is pending confirmation. Check WhatsApp first.");
            guest.InvitationClaimId = Guid.NewGuid();
            try { await _uow.SaveAsync(ct); }
            catch (DbUpdateConcurrencyException)
            {
                return Result<InvitationSendResponse>.Fail("This guest changed. Refresh before sending.");
            }
            var sent = await InvitationComposer.SendAutomatically(_whatsApp, to, invitation.Model, ct);
            if (sent.Uncertain)
                return Result<InvitationSendResponse>.Fail("Delivery unknown. Verify with WhatsApp before retrying.");
            guest.InvitationClaimId = null;
            response.SentAutomatically = sent.Sent;
            if (!sent.Sent) response.Note = $"WhatsApp couldn't deliver it automatically ({sent.Error}). Send it yourself instead.";
        }

        // Counted as sent once the owner opens WhatsApp with it (or it went automatically).
        guest.InvitationSentOn = DateTime.UtcNow;
        guest.InvitationOnHold = false;
        guests.Update(guest);
        await _uow.SaveAsync(ct);

        response.SentOn = guest.InvitationSentOn.Value;
        return Result<InvitationSendResponse>.Success(response,
            response.SentAutomatically ? $"Invitation sent to {guest.FirstName} on WhatsApp." : "Invitation ready to send.");
    }
}

// ─────────────────────────────── Send all (automatic WhatsApp only) ───────────────────────────────

public class SendAllInvitationsCommand : IRequest<Result<int>> { }

public class SendAllInvitationsCommandHandler : IRequestHandler<SendAllInvitationsCommand, Result<int>>
{
    private const int MaxPerRequest = 300;

    private readonly IUnitOfWork _uow;
    private readonly IInvitationLinks _links;
    private readonly IWhatsAppSender _whatsApp;
    private readonly IWeddingFeatures _features;
    private readonly ITenantContext _tenant;

    public SendAllInvitationsCommandHandler(IUnitOfWork uow, IInvitationLinks links, IWhatsAppSender whatsApp,
        IWeddingFeatures features, ITenantContext tenant)
    {
        _uow = uow;
        _links = links;
        _whatsApp = whatsApp;
        _features = features;
        _tenant = tenant;
    }

    public async Task<Result<int>> Handle(SendAllInvitationsCommand request, CancellationToken ct)
    {
        if (_tenant.TenantId is { } tenantId
            && await _features.BlockedAsync(tenantId, Byohar.Domain.Entities.Tenant.WeddingFeatures.SendInvitations, ct) is { } off)
            return Result<int>.Fail(off);
        if (!_whatsApp.IsConfigured)
            return Result<int>.Fail("Automatic WhatsApp isn't set up yet, so invitations are sent one by one from each guest.");

        var (sent, failed) = await InvitationDelivery.SendPendingInvitations(_uow, _links, _whatsApp,
            includeSelfRegistered: false, MaxPerRequest, ct);
        if (sent == 0 && failed == 0)
            return Result<int>.Success(0, "Every guest with a mobile number already has their invitation.");
        return Result<int>.Success(sent, failed == 0
            ? $"Sent {sent} invitation{(sent == 1 ? "" : "s")} on WhatsApp."
            : $"Sent {sent} invitation{(sent == 1 ? "" : "s")}. {failed} couldn't be delivered; send those yourself.");
    }
}
