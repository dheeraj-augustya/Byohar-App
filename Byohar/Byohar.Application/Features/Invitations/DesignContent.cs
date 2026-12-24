using System.Text.Json;
using Byohar.Application.Features.Invitations.Artwork;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Domain.Entities.Invitations;

namespace Byohar.Application.Features.Invitations;

/// <summary>
/// Everything about a design that is published: its code, texts, symbols and theme. A draft and every old version are
/// one of these as JSON. Whether owners see the design, its place in the list and the default are not part of it.
/// </summary>
public class DesignContent
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Category { get; set; }
    public string AccentColor { get; set; } = string.Empty;
    public string? CoverImageUrl { get; set; }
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

    /// <summary>Null for a design written as code.</summary>
    public DesignArtwork? Artwork { get; set; }

    /// <summary>What customers see.</summary>
    public static DesignContent Live(InvitationTemplate t) => new()
    {
        Name = t.Name, Description = t.Description, Category = t.Category, AccentColor = t.AccentColor, CoverImageUrl = t.CoverImageUrl,
        Html = t.Html, Css = t.Css, Script = t.Script, CompiledScript = t.CompiledScript,
        MessageTemplate = t.MessageTemplate, MessageTemplateHi = t.MessageTemplateHi, PrintHtml = t.PrintHtml, PrintCss = t.PrintCss,
        Symbols = DesignSymbols.Of(t), Theme = DesignTheme.Read(t.Theme), Artwork = DesignArtwork.Read(t.Artwork),
    };

    /// <summary>What the admin is working on: the draft, or the live design when there is none.</summary>
    public static DesignContent Working(InvitationTemplate t) => t.DraftJson == null ? Live(t) : Read(t.DraftJson);

    public static DesignContent Read(string json) => JsonSerializer.Deserialize<DesignContent>(json, JsonSerializerOptions.Web)!;

    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    public void ApplyTo(InvitationTemplate t)
    {
        (t.Name, t.Description, t.Category, t.AccentColor, t.CoverImageUrl) = (Name, Description, Category, AccentColor, CoverImageUrl);
        (t.Html, t.Css, t.Script, t.CompiledScript) = (Html, Css, Script, CompiledScript);
        (t.MessageTemplate, t.MessageTemplateHi, t.PrintHtml, t.PrintCss) = (MessageTemplate, MessageTemplateHi, PrintHtml, PrintCss);
        Symbols.ApplyTo(t);
        t.Theme = Theme?.ToJson();
        t.Artwork = Artwork?.ToJson();
    }
}
