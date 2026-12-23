using Byohar.Application.Features.Invites;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Invitations;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Application.Features.Invitations;

/// <summary>One guest's invitation, ready to show or send.</summary>
public sealed record ComposedInvitation(InvitationDesign Design, InvitationModel Model)
{
    public string Message => InvitationDocument.Message(Design, Model);
    public string Page => InvitationDocument.Page(Design, Model);
}

/// <summary>
/// Builds invitations. Used by the owner's Send button, the public invitation page and the
/// automatic WhatsApp job, so every path shows exactly the same card and text.
/// The request must already be scoped to the guest's wedding (events are tenant-filtered).
/// </summary>
public static class InvitationComposer
{
    public const string NoDesign = "No invitation design is set up yet. Please contact Shagun support.";

    /// <summary>The wedding's chosen design (even if since hidden), else the platform default.</summary>
    public static async Task<InvitationTemplate?> DesignFor(IUnitOfWork uow, Guid? chosenId, CancellationToken ct)
    {
        await Themes.DesignFonts.RefreshAsync(uow, ct);
        var templates = uow.Repository<InvitationTemplate>().Entities().AsNoTracking().Where(t => t.Kind == DesignKind.Invitation);
        if (chosenId is { } id && await templates.FirstOrDefaultAsync(t => t.Id == id, ct) is { } chosen)
            return chosen;
        return await templates.OrderByDescending(t => t.IsDefault).ThenByDescending(t => t.IsActive)
            .ThenBy(t => t.SortOrder).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// The guest's invitation. Gives the guest a card code if they don't have one yet
    /// (the caller saves). Null when no design exists at all.
    /// </summary>
    public static async Task<ComposedInvitation?> ForGuest(IUnitOfWork uow, IInvitationLinks links, Guest guest,
        CancellationToken ct)
    {
        var wedding = await uow.Repository<TenantEntity>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == guest.TenantId, ct);
        var template = await DesignFor(uow, wedding?.InvitationTemplateId, ct);
        if (template == null) return null;

        var texts = await CardTexts.LoadAsync(uow, ct);
        var language = wedding?.CardLanguage ?? CardLanguage.English;
        guest.CardCode ??= ShortCode.New(12);
        var events = await uow.Repository<Event>().Entities().AsNoTracking()
            .Where(e => e.IsActive).ToListAsync(ct);
        var model = InvitationModels.ForGuest(guest,
            InvitationModels.Pick(language, wedding?.NameHi, wedding?.Name ?? "Our wedding")!, events, new InvitationLinks
        {
            Invitation = links.Invitation(guest.CardCode),
            Card = links.Card(guest.CardCode),
        }, InvitationModels.Pick(language, wedding?.HostFamilyHi, wedding?.HostFamily), wedding?.Contact, language, texts,
            wedding == null ? null : await CardTopChoice.Of(wedding).HeadAsync(uow, language, texts, ct, forWeb: true), wedding?.SealText);
        return new ComposedInvitation(template.ToDesign(links, language), model);
    }

    /// <summary>Sends the invitation from the business WhatsApp number (approved "Invitation" template).</summary>
    public static Task<WhatsAppSendResult> SendAutomatically(IWhatsAppSender sender, string to, InvitationModel m,
        CancellationToken ct)
    {
        var c = m.Ceremony;
        var hindi = m.Language == "hi";
        return sender.SendAsync(new WhatsAppTemplateMessage(to, WhatsAppTemplateKind.Invitation,
        [
            m.Guest.Name,
            m.Wedding.Name,
            OrDash(c.Title),
            OrDash(c.DateText),
            c.Location ?? (hindi ? "स्थान की जानकारी कार्ड पर है" : "Venue details on the card"),
            m.Links.Invitation,
        ], hindi), ct);
    }

    private static string OrDash(string value) => string.IsNullOrWhiteSpace(value) ? "-" : value;
}
