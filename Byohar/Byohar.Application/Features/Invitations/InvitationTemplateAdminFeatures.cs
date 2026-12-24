using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations.Artwork;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Interfaces.Messaging;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Application.Features.Invitations;

// Platform admin: create, edit, preview, duplicate, delete and choose the default invitation design.
// The controller allows platform admins only.

// ─────────────────────────────── DTOs ───────────────────────────────

public class InvitationTemplateSummary
{
    public Guid Id { get; set; }
    public DesignKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Category { get; set; }
    public string AccentColor { get; set; } = string.Empty;
    public string? CoverImageUrl { get; set; }
    public bool IsActive { get; set; }
    public bool IsDefault { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedOn { get; set; }
    public DateTime? UpdatedOn { get; set; }

    /// <summary>The published version. 0 = customers have never seen this design.</summary>
    public int Version { get; set; }

    /// <summary>There are changes customers don't see yet.</summary>
    public bool HasDraft { get; set; }

    /// <summary>Weddings showing this design (for the default: also those that never chose one).</summary>
    public int WeddingsUsing { get; set; }
}

public class InvitationTemplateDto : InvitationTemplateSummary
{
    public string Html { get; set; } = string.Empty;
    public string Css { get; set; } = string.Empty;
    public string Script { get; set; } = string.Empty;
    public string CompiledScript { get; set; } = string.Empty;
    public string MessageTemplate { get; set; } = string.Empty;
    public string? MessageTemplateHi { get; set; }
    public string? PrintHtml { get; set; }
    public string? PrintCss { get; set; }
    public DesignSymbols Symbols { get; set; } = new();
    public DesignTheme? Theme { get; set; }

    /// <summary>Pictures and boxes of a design made from artwork. Null = written as code.</summary>
    public DesignArtwork? Artwork { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTime? DraftOn { get; set; }
    public string? DraftBy { get; set; }
}

public class InvitationPreview
{
    public string Page { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    /// <summary>The printed card's two sheets with cut and fold lines. Null when there is no Print HTML.</summary>
    public string? PrintPage { get; set; }
    public List<string> Errors { get; set; } = new();

    /// <summary>What the Theme tab can change in this design (the web card or the book) and in its printed card.</summary>
    public ThemeOptions Options { get; set; } = new();
    public ThemeOptions PrintOptions { get; set; } = new();
}

public static class InvitationTemplateMapping
{
    /// <summary>The design as the admin edits it: with the draft's changes, when there is one.</summary>
    public static InvitationTemplateDto ToDto(InvitationTemplate t, int weddingsUsing) => ToDto(t, DesignContent.Working(t), weddingsUsing);

    private static InvitationTemplateDto ToDto(InvitationTemplate t, DesignContent c, int weddingsUsing) => new()
    {
        Id = t.Id,
        Kind = t.Kind,
        Name = c.Name,
        Description = c.Description,
        Category = c.Category,
        AccentColor = c.AccentColor,
        CoverImageUrl = c.CoverImageUrl,
        IsActive = t.IsActive,
        IsDefault = t.IsDefault,
        SortOrder = t.SortOrder,
        CreatedOn = t.CreatedOn,
        UpdatedOn = t.UpdatedOn,
        WeddingsUsing = weddingsUsing,
        Html = c.Html,
        Css = c.Css,
        Script = c.Script,
        CompiledScript = c.CompiledScript,
        MessageTemplate = c.MessageTemplate,
        MessageTemplateHi = c.MessageTemplateHi,
        PrintHtml = c.PrintHtml,
        PrintCss = c.PrintCss,
        Symbols = c.Symbols,
        Theme = c.Theme,
        Artwork = c.Artwork,
        UpdatedBy = t.UpdatedBy,
        Version = t.Version,
        HasDraft = t.Version == 0 || t.DraftJson != null,
        DraftOn = t.DraftOn,
        DraftBy = t.DraftBy,
    };

    /// <param name="links">Needed for the invitation page, whose pictures and fonts must have a full address.</param>
    /// <param name="files">For pages that must hold their fonts and pictures themselves; see <see cref="DesignFiles.Embedded"/>.</param>
    public static InvitationDesign ToDesign(this InvitationTemplate t, IInvitationLinks? links = null,
        CardLanguage language = CardLanguage.English, Func<string, string?>? files = null) =>
        new(t.Html, t.Css, t.CompiledScript, Message(t.MessageTemplate, t.MessageTemplateHi, language), links == null ? t.CoverImageUrl : links.ShareImage(t.CoverImageUrl))
        {
            Look = DesignTheme.Read(t.Theme)?.Main,
            Files = files ?? (links == null ? null : DesignFiles.Linked(links.Full)),
        };

    /// <summary>The WhatsApp text for a language; a design without a Hindi text uses its English one.</summary>
    public static string Message(string? english, string? hindi, CardLanguage language) =>
        language == CardLanguage.Hindi && !string.IsNullOrWhiteSpace(hindi) ? hindi : english ?? "";

    /// <summary>Weddings using the design; the default also counts weddings that never chose.</summary>
    public static Task<int> WeddingsUsingAsync(IUnitOfWork uow, InvitationTemplate t, CancellationToken ct)
    {
        var weddings = uow.Repository<TenantEntity>().Entities();
        return t.Kind == DesignKind.ShagunBook
            ? weddings.CountAsync(w => w.ShagunBookTemplateId == t.Id || (t.IsDefault && w.ShagunBookTemplateId == null), ct)
            : weddings.CountAsync(w => w.InvitationTemplateId == t.Id || (t.IsDefault && w.InvitationTemplateId == null), ct);
    }

    /// <summary>The sample data a design of this kind is previewed and checked with.</summary>
    public static JsonElement SampleJson(DesignKind kind, CardTexts texts, CardLanguage language = CardLanguage.English) =>
        kind == DesignKind.ShagunBook ? ShagunBookBuilder.Sample(language: language).ToJson() : InvitationModels.Sample(language: language, texts: texts).ToJson();
}

// ─────────────────────────────── List / get ───────────────────────────────

public class GetInvitationTemplatesQuery : IRequest<Result<List<InvitationTemplateSummary>>> { }

public class GetInvitationTemplateQuery : IRequest<Result<InvitationTemplateDto>>
{
    public Guid Id { get; set; }
}

/// <summary>The sample data designs are previewed with; also documents every placeholder.</summary>
public class GetInvitationPlaceholdersQuery : IRequest<Result<JsonElement>>
{
    public DesignKind Kind { get; set; }
    public CardLanguage Language { get; set; }
}

public class InvitationTemplateQueryHandler :
    IRequestHandler<GetInvitationTemplatesQuery, Result<List<InvitationTemplateSummary>>>,
    IRequestHandler<GetInvitationTemplateQuery, Result<InvitationTemplateDto>>,
    IRequestHandler<GetInvitationPlaceholdersQuery, Result<JsonElement>>
{
    private readonly IUnitOfWork _uow;

    public InvitationTemplateQueryHandler(IUnitOfWork uow) => _uow = uow;

    public async Task<Result<List<InvitationTemplateSummary>>> Handle(GetInvitationTemplatesQuery request, CancellationToken ct)
    {
        var templates = await _uow.Repository<InvitationTemplate>().Entities().AsNoTracking()
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new InvitationTemplateSummary
            {
                Id = t.Id,
                Kind = t.Kind,
                Name = t.Name,
                Description = t.Description,
                Category = t.Category,
                AccentColor = t.AccentColor,
                CoverImageUrl = t.CoverImageUrl,
                IsActive = t.IsActive,
                IsDefault = t.IsDefault,
                SortOrder = t.SortOrder,
                CreatedOn = t.CreatedOn,
                UpdatedOn = t.UpdatedOn,
                Version = t.Version,
                HasDraft = t.Version == 0 || t.DraftJson != null,
            })
            .ToListAsync(ct);

        var weddings = _uow.Repository<TenantEntity>().Entities().AsNoTracking();
        var cards = await weddings.GroupBy(w => w.InvitationTemplateId)
            .Select(g => new { TemplateId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var books = await weddings.GroupBy(w => w.ShagunBookTemplateId)
            .Select(g => new { TemplateId = g.Key, Count = g.Count() }).ToListAsync(ct);
        foreach (var t in templates)
        {
            var usage = t.Kind == DesignKind.ShagunBook ? books : cards;
            var onDefault = usage.FirstOrDefault(u => u.TemplateId == null)?.Count ?? 0;
            t.WeddingsUsing = (usage.FirstOrDefault(u => u.TemplateId == t.Id)?.Count ?? 0) + (t.IsDefault ? onDefault : 0);
        }

        return Result<List<InvitationTemplateSummary>>.Success(templates);
    }

    public async Task<Result<InvitationTemplateDto>> Handle(GetInvitationTemplateQuery request, CancellationToken ct)
    {
        var t = await _uow.Repository<InvitationTemplate>().Entities().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.Id, ct);
        return t == null
            ? Result<InvitationTemplateDto>.Fail("Design not found.")
            : Result<InvitationTemplateDto>.Success(
                InvitationTemplateMapping.ToDto(t, await InvitationTemplateMapping.WeddingsUsingAsync(_uow, t, ct)));
    }

    public async Task<Result<JsonElement>> Handle(GetInvitationPlaceholdersQuery request, CancellationToken ct) =>
        Result<JsonElement>.Success(
            InvitationTemplateMapping.SampleJson(request.Kind, await CardTexts.LoadAsync(_uow, ct), request.Language));
}

// ─────────────────────────────── Preview (unsaved draft) ───────────────────────────────

public class PreviewInvitationDesignQuery : IRequest<Result<InvitationPreview>>
{
    public DesignKind Kind { get; set; }
    public string? Html { get; set; }
    public string? Css { get; set; }
    public string? CompiledScript { get; set; }
    public string? MessageTemplate { get; set; }
    public string? MessageTemplateHi { get; set; }

    /// <summary>The language to draw the card, the WhatsApp text and the print sheets in.</summary>
    public CardLanguage Language { get; set; }
    public string? CoverImageUrl { get; set; }
    public string? PrintHtml { get; set; }
    public string? PrintCss { get; set; }
    public DesignSymbols? Symbols { get; set; }
    public DesignTheme? Theme { get; set; }

    /// <summary>When set, the design's code is made from it and the code sent along is not used.</summary>
    public DesignArtwork? Artwork { get; set; }

    /// <summary>Puts the code made from the artwork in place. Call it after the font list is read.</summary>
    internal void UseArtwork()
    {
        if (Artwork == null) return;
        var code = ArtworkCode.Of(Kind, Artwork);
        (Html, Css, CompiledScript, PrintHtml, PrintCss) = (code.Html, code.Css, code.Script, code.PrintHtml, code.PrintCss);
    }

    internal List<string> LookProblems() => [.. Theme?.Problems() ?? [], .. Artwork?.Problems(Kind) ?? []];
}

public class PreviewInvitationDesignQueryHandler(IInvitationLinks links, IUnitOfWork uow, IDesignFiles files)
    : IRequestHandler<PreviewInvitationDesignQuery, Result<InvitationPreview>>
{
    public async Task<Result<InvitationPreview>> Handle(PreviewInvitationDesignQuery request, CancellationToken ct)
    {
        await DesignFonts.RefreshAsync(uow, ct);
        request.UseArtwork();
        // Through ToJson and back, so the preview is checked and tidied like a saved theme.
        var theme = DesignTheme.Read(request.Theme?.ToJson());
        var embedded = DesignFiles.Embedded(files, small: true);
        var (html, css) = (request.Html ?? "", request.Css ?? "");
        if (request.Kind == DesignKind.ShagunBook)
        {
            var book = ShagunBookBuilder.Sample(language: request.Language);
            var bookDesign = new InvitationDesign(html, css, request.CompiledScript ?? "", "", null) { Look = theme?.Main, Files = embedded };
            return Result<InvitationPreview>.Success(new InvitationPreview
            {
                Page = ShagunBookDocument.Page(bookDesign, book),
                Errors = Placeholders.Validate(bookDesign.Html, book.ToJson()).Select(e => "Book HTML: " + e)
                    .Concat(request.LookProblems()).ToList(),
                // The boxes have their own fonts and colours.
                Options = request.Artwork == null ? ThemeStyle.Options(html, css) : new ThemeOptions(),
            });
        }

        // Realistic-looking links, so the WhatsApp preview reads exactly as guests will see it.
        const string sampleCode = "SAMPLE01";
        var texts = await CardTexts.LoadAsync(uow, ct);
        var sample = InvitationModels.Sample(links: new InvitationLinks
        {
            Invitation = links.Invitation(sampleCode),
            Card = links.Card(sampleCode),
        }, language: request.Language, texts: texts,
            head: await DesignSymbols.HeadAsync(uow, request.Symbols, request.Language, texts, ct));
        var design = new InvitationDesign(html, css, request.CompiledScript ?? "",
            InvitationTemplateMapping.Message(request.MessageTemplate, request.MessageTemplateHi, request.Language), links.ShareImage(request.CoverImageUrl))
            { Look = theme?.Main, Files = embedded };
        var json = sample.ToJson();
        var errors = Placeholders.Validate(design.Html, json, InvitationDocument.Drawings).Select(e => "Card HTML: " + e)
            .Concat(Placeholders.Validate(request.MessageTemplate ?? "", json).Select(e => "WhatsApp message: " + e))
            .Concat(Placeholders.Validate(request.MessageTemplateHi ?? "", json).Select(e => "Hindi WhatsApp message: " + e))
            .Concat(PrintCode.Validate(request.PrintHtml, request.PrintCss, json))
            .Concat(request.LookProblems())
            .ToList();

        return Result<InvitationPreview>.Success(new InvitationPreview
        {
            Page = InvitationDocument.Page(design, sample),
            Message = InvitationDocument.Message(design, sample),
            PrintPage = string.IsNullOrWhiteSpace(request.PrintHtml)
                ? null
                : PrintCardDocument.Page(request.PrintHtml, request.PrintCss ?? "", sample, links.PrintFonts, preview: true, look: theme?.Print, files: embedded),
            Errors = errors,
            Options = ThemeStyle.Options(html, css),
            PrintOptions = request.Artwork == null ? ThemeStyle.Options(request.PrintHtml ?? "", request.PrintCss ?? "") : new ThemeOptions(),
        });
    }
}

// ─────────────────────────────── Create / update ───────────────────────────────

public class SaveInvitationTemplateCommand : IRequest<Result<InvitationTemplateDto>>
{
    /// <summary>Null creates a new design.</summary>
    public Guid? Id { get; set; }

    /// <summary>Used when creating; an existing design keeps its kind.</summary>
    public DesignKind Kind { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Category { get; set; }
    public string AccentColor { get; set; } = "#6E1423";
    public string? CoverImageUrl { get; set; }
    public string Html { get; set; } = string.Empty;
    public string? Css { get; set; }
    public string? Script { get; set; }
    public string? CompiledScript { get; set; }
    public string MessageTemplate { get; set; } = string.Empty;

    /// <summary>The WhatsApp text of Hindi cards. Null leaves it as it is; empty = use the English one.</summary>
    public string? MessageTemplateHi { get; set; }

    /// <summary>The printed card. Null leaves a saved design's print code as it is; empty removes it.</summary>
    public string? PrintHtml { get; set; }
    public string? PrintCss { get; set; }

    /// <summary>Null leaves a saved design's symbols as they are.</summary>
    public DesignSymbols? Symbols { get; set; }

    /// <summary>Colours, fonts, sizes, pictures and sections. Null = none chosen.</summary>
    public DesignTheme? Theme { get; set; }

    /// <summary>A design made from artwork: the server makes its code from this and ignores the code sent along.</summary>
    public DesignArtwork? Artwork { get; set; }

    /// <summary>False saves a draft that only admins see; true shows it to customers.</summary>
    public bool Publish { get; set; }

    /// <summary>Set by the controller from the signed-in admin, never from the request body.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Editor { get; set; }
}

public partial class SaveInvitationTemplateCommandHandler : IRequestHandler<SaveInvitationTemplateCommand, Result<InvitationTemplateDto>>
{
    private const int MaxMarkup = 200_000;
    private const int MaxScript = 150_000;

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"^/share-images/[0-9a-f]{32}\.jpg$")]
    private static partial Regex UploadedImage();

    private readonly IUnitOfWork _uow;

    public SaveInvitationTemplateCommandHandler(IUnitOfWork uow) => _uow = uow;

    public async Task<Result<InvitationTemplateDto>> Handle(SaveInvitationTemplateCommand r, CancellationToken ct)
    {
        var repo = _uow.Repository<InvitationTemplate>();
        InvitationTemplate? template = null;
        if (r.Id is { } id)
        {
            template = await repo.Entities().FirstOrDefaultAsync(t => t.Id == id, ct);
            if (template == null) return Result<InvitationTemplateDto>.Fail("Design not found.");
        }

        if (template != null) r.Kind = template.Kind;
        await DesignFonts.RefreshAsync(_uow, ct);
        if (r.Artwork != null)
        {
            var problems = r.Artwork.Problems(r.Kind);
            if (r.Publish) problems.AddRange(r.Artwork.Missing(r.Kind));
            if (problems.Count > 0) return Result<InvitationTemplateDto>.Fail(problems);
            var code = ArtworkCode.Of(r.Kind, r.Artwork);
            (r.Html, r.Css, r.Script, r.CompiledScript, r.PrintHtml, r.PrintCss) = (code.Html, code.Css, code.Script, code.Script, code.PrintHtml, code.PrintCss);
        }
        var errors = Validate(r, InvitationTemplateMapping.SampleJson(r.Kind, await CardTexts.LoadAsync(_uow, ct)));
        if (r.Kind == DesignKind.Invitation && r.Symbols != null) errors.AddRange(await r.Symbols.ProblemsAsync(_uow, ct));
        if (r.Theme != null) errors.AddRange(r.Theme.Problems().Distinct());
        if (errors.Count > 0) return Result<InvitationTemplateDto>.Fail(errors);

        var now = DateTime.UtcNow;
        if (template == null)
        {
            template = new InvitationTemplate
            {
                Id = Guid.NewGuid(),
                CreatedOn = now,
                Kind = r.Kind,
                // The very first design of its kind becomes the default, so weddings always have one.
                IsDefault = !await repo.Entities().AnyAsync(t => t.Kind == r.Kind, ct),
            };
            repo.Add(template);
        }

        var before = DesignContent.Working(template);
        var publish = r.Publish || template is { IsDefault: true, Version: 0 };
        var content = new DesignContent
        {
            Name = r.Name.Trim(),
            Description = Clean(r.Description),
            Category = Clean(r.Category),
            AccentColor = r.AccentColor.Trim().ToUpperInvariant(),
            CoverImageUrl = Clean(r.CoverImageUrl),
            Html = r.Html,
            Css = r.Css ?? string.Empty,
            Script = r.Script ?? string.Empty,
            CompiledScript = string.IsNullOrWhiteSpace(r.Script) ? string.Empty : r.CompiledScript ?? string.Empty,
            MessageTemplate = r.Kind == DesignKind.ShagunBook ? string.Empty : (r.MessageTemplate ?? "").Trim(),
            MessageTemplateHi = r.Kind == DesignKind.ShagunBook ? null : r.MessageTemplateHi?.Trim() ?? before.MessageTemplateHi,
            PrintHtml = r.Kind == DesignKind.ShagunBook ? null : r.PrintHtml ?? before.PrintHtml,
            PrintCss = r.Kind == DesignKind.ShagunBook ? null : r.PrintCss ?? before.PrintCss,
            Symbols = r.Kind == DesignKind.ShagunBook ? before.Symbols : r.Symbols ?? before.Symbols,
            Theme = DesignTheme.Read(r.Theme?.ToJson()),
            Artwork = r.Artwork,
        };

        if (publish)
        {
            // The first time, owners also start to see it.
            if (template.Version == 0) template.IsActive = true;
            content.ApplyTo(template);
            (template.DraftJson, template.DraftOn, template.DraftBy) = (null, null, null);
            (template.UpdatedOn, template.UpdatedBy) = (now, r.Editor);
            _uow.Repository<DesignVersion>().Add(NextVersion(template, r.Editor, now));
        }
        else if (template.Version == 0) content.ApplyTo(template); // Never published: nobody else sees it, so there is nothing to keep apart.
        else template.DraftJson = content.ToJson();
        if (!publish) (template.DraftOn, template.DraftBy) = (now, r.Editor);
        await _uow.SaveAsync(ct);
        return Result<InvitationTemplateDto>.Success(
            InvitationTemplateMapping.ToDto(template, await InvitationTemplateMapping.WeddingsUsingAsync(_uow, template, ct)),
            publish ? $"Published. Customers now see version {template.Version}." : "Draft saved. Customers don't see it until you publish.");
    }

    /// <summary>Numbers the design's live state as its next version.</summary>
    public static DesignVersion NextVersion(InvitationTemplate t, string? by, DateTime now) => new()
    {
        Id = Guid.NewGuid(), DesignId = t.Id, Number = ++t.Version, ContentJson = DesignContent.Live(t).ToJson(), PublishedOn = now, PublishedBy = by,
    };

    private static List<string> Validate(SaveInvitationTemplateCommand r, JsonElement sample)
    {
        var errors = ValidateCommon(r);
        if (r.Kind == DesignKind.ShagunBook)
        {
            errors.AddRange(Placeholders.Validate(r.Html ?? "", sample).Select(e => "Book HTML: " + e));
            return errors;
        }

        CheckMessage("WhatsApp message", r.MessageTemplate?.Trim() ?? "");
        if (!string.IsNullOrWhiteSpace(r.MessageTemplateHi)) CheckMessage("Hindi WhatsApp message", r.MessageTemplateHi.Trim());
        errors.AddRange(Placeholders.Validate(r.Html ?? "", sample, InvitationDocument.Drawings).Select(e => "Card HTML: " + e));
        errors.AddRange(PrintCode.Validate(r.PrintHtml, r.PrintCss, sample));
        return errors;

        void CheckMessage(string name, string message)
        {
            if (message.Length is < 20 or > 1500) errors.Add($"{name} must be 20 to 1,500 characters.");
            if (!message.Contains("{{links.invitation}}"))
                errors.Add(name + " must include {{links.invitation}} so guests can open their card.");
            errors.AddRange(Placeholders.Validate(message, sample).Select(e => $"{name}: {e}"));
        }
    }

    private static List<string> ValidateCommon(SaveInvitationTemplateCommand r)
    {
        var errors = new List<string>();
        var name = r.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 80) errors.Add("Enter a name (2 to 80 characters).");
        if ((r.Description?.Trim().Length ?? 0) > 300) errors.Add("Description is too long (300 characters max).");
        if ((r.Category?.Trim().Length ?? 0) > 40) errors.Add("Category is too long (40 characters max).");
        if (!HexColor().IsMatch(r.AccentColor?.Trim() ?? "")) errors.Add("Accent colour must look like #6E1423.");
        if (!string.IsNullOrWhiteSpace(r.CoverImageUrl)
            && !UploadedImage().IsMatch(r.CoverImageUrl.Trim())
            && (!InvitationDocument.IsWebUrl(r.CoverImageUrl.Trim()) || r.CoverImageUrl.Trim().Length > 500))
            errors.Add("Cover image must be a full https:// address (500 characters max).");

        if (string.IsNullOrWhiteSpace(r.Html)) errors.Add("The design needs some HTML.");
        if ((r.Html?.Length ?? 0) > MaxMarkup) errors.Add("Card HTML is too large (200,000 characters max).");
        if ((r.Css?.Length ?? 0) > MaxMarkup) errors.Add("CSS is too large (200,000 characters max).");
        if ((r.Script?.Length ?? 0) > MaxScript || (r.CompiledScript?.Length ?? 0) > MaxScript)
            errors.Add("Script is too large (150,000 characters max).");
        if (!string.IsNullOrWhiteSpace(r.Script) && string.IsNullOrWhiteSpace(r.CompiledScript))
            errors.Add("The TypeScript wasn't compiled. Fix any script errors and save again.");
        return errors;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

// ─────────────────────────────── Default / duplicate / delete ───────────────────────────────

public class SetDefaultInvitationTemplateCommand : IRequest<Result<Guid>>
{
    public Guid Id { get; set; }
}

public class DuplicateInvitationTemplateCommand : IRequest<Result<InvitationTemplateDto>>
{
    public Guid Id { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Editor { get; set; }
}

public class DeleteInvitationTemplateCommand : IRequest<Result<string>>
{
    public Guid Id { get; set; }
}

public class InvitationTemplateCommandHandler :
    IRequestHandler<SetDefaultInvitationTemplateCommand, Result<Guid>>,
    IRequestHandler<DuplicateInvitationTemplateCommand, Result<InvitationTemplateDto>>,
    IRequestHandler<DeleteInvitationTemplateCommand, Result<string>>
{
    private readonly IUnitOfWork _uow;

    public InvitationTemplateCommandHandler(IUnitOfWork uow) => _uow = uow;

    public async Task<Result<Guid>> Handle(SetDefaultInvitationTemplateCommand request, CancellationToken ct)
    {
        var repo = _uow.Repository<InvitationTemplate>();
        var target = await repo.Entities().FirstOrDefaultAsync(t => t.Id == request.Id, ct);
        if (target == null) return Result<Guid>.Fail("Design not found.");
        if (!target.IsActive) return Result<Guid>.Fail("Show this design to owners before making it the default.");
        if (target.IsDefault) return Result<Guid>.Success(target.Id, "This is already the default design.");

        // Two saves: the unique index allows only one default at any moment.
        var current = await repo.Entities().Where(t => t.IsDefault && t.Kind == target.Kind).ToListAsync(ct);
        foreach (var t in current) t.IsDefault = false;
        await _uow.SaveAsync(ct);
        target.IsDefault = true;
        await _uow.SaveAsync(ct);
        return Result<Guid>.Success(target.Id, $"“{target.Name}” is now the default design.");
    }

    public async Task<Result<InvitationTemplateDto>> Handle(DuplicateInvitationTemplateCommand request, CancellationToken ct)
    {
        var repo = _uow.Repository<InvitationTemplate>();
        var source = await repo.Entities().AsNoTracking().FirstOrDefaultAsync(t => t.Id == request.Id, ct);
        if (source == null) return Result<InvitationTemplateDto>.Fail("Design not found.");

        var now = DateTime.UtcNow;
        var content = DesignContent.Working(source);
        content.Name = (content.Name.Length > 73 ? content.Name[..73] : content.Name) + " (copy)";
        var copy = new InvitationTemplate
        {
            Id = Guid.NewGuid(),
            Kind = source.Kind,
            // A copy starts as a draft so owners don't see a half-edited design.
            IsActive = false,
            IsDefault = false,
            SortOrder = source.SortOrder + 1,
            CreatedOn = now,
            DraftOn = now,
            DraftBy = request.Editor,
        };
        content.ApplyTo(copy);
        repo.Add(copy);
        await _uow.SaveAsync(ct);
        return Result<InvitationTemplateDto>.Success(InvitationTemplateMapping.ToDto(copy, 0),
            "Copy created. Owners see it after you publish it.");
    }

    public async Task<Result<string>> Handle(DeleteInvitationTemplateCommand request, CancellationToken ct)
    {
        var repo = _uow.Repository<InvitationTemplate>();
        var template = await repo.Entities().FirstOrDefaultAsync(t => t.Id == request.Id, ct);
        if (template == null) return Result<string>.Fail("Design not found.");
        if (template.IsDefault)
            return Result<string>.Fail("The default design can't be deleted. Make another design the default first.");

        // Weddings using it go back to the default design.
        var weddings = await _uow.Repository<TenantEntity>().Entities()
            .Where(w => w.InvitationTemplateId == template.Id || w.ShagunBookTemplateId == template.Id).ToListAsync(ct);
        foreach (var w in weddings)
        {
            if (w.InvitationTemplateId == template.Id) w.InvitationTemplateId = null;
            if (w.ShagunBookTemplateId == template.Id) w.ShagunBookTemplateId = null;
        }

        // A version somebody ordered is kept: it says what their cards were printed from.
        var ordered = await _uow.Repository<Byohar.Domain.Entities.PrintOrders.PrintOrder>().Entities()
            .Where(o => o.DesignId == template.Id).Select(o => o.DesignVersion).Distinct().ToListAsync(ct);
        foreach (var old in await _uow.Repository<DesignVersion>().Entities()
                     .Where(v => v.DesignId == template.Id && !ordered.Contains(v.Number)).Select(v => v.Id).ToListAsync(ct))
            _uow.Repository<DesignVersion>().Delete(old);

        repo.Delete(template.Id);
        await _uow.SaveAsync(ct);
        return Result<string>.Success(template.Name, weddings.Count == 0
            ? "Design deleted."
            : $"Design deleted. {weddings.Count} wedding{(weddings.Count == 1 ? "" : "s")} now use the default design.");
    }
}
