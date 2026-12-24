using Byohar.Application.Features.Invitations.Artwork;
using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

// Platform admin: the font list themes choose from.

public record FontFamilyDto(string Name, bool HasHindi, bool IsBuiltIn, bool IsActive, string License, List<FontFace> Files, List<string> UsedIn);

public class GetFontsQuery : IRequest<Result<List<FontFamilyDto>>>;

public class AddFontCommand : IRequest<Result<List<FontFamilyDto>>>
{
    public List<byte[]> Files { get; set; } = [];
    public string? License { get; set; }
    public string? Editor { get; set; }
}

/// <summary>A hidden font isn't offered any more, but designs that use it keep it.</summary>
public class ShowFontCommand : IRequest<Result<List<FontFamilyDto>>>
{
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public class DeleteFontCommand : IRequest<Result<List<FontFamilyDto>>>
{
    public string Name { get; set; } = string.Empty;
}

public class DesignFontHandler(IUnitOfWork uow, IDesignFiles files) :
    IRequestHandler<GetFontsQuery, Result<List<FontFamilyDto>>>,
    IRequestHandler<AddFontCommand, Result<List<FontFamilyDto>>>,
    IRequestHandler<ShowFontCommand, Result<List<FontFamilyDto>>>,
    IRequestHandler<DeleteFontCommand, Result<List<FontFamilyDto>>>
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public async Task<Result<List<FontFamilyDto>>> Handle(GetFontsQuery request, CancellationToken ct) => await ListAsync("", ct);

    public async Task<Result<List<FontFamilyDto>>> Handle(AddFontCommand request, CancellationToken ct)
    {
        var license = request.License?.Trim() ?? "";
        if (request.Files.Count == 0) return Fail("Choose a font file first.");
        if (license.Length is < 3 or > 300) return Fail("Write where the font's licence comes from (3 to 300 letters).");

        var repo = uow.Repository<DesignFont>();
        var added = await repo.Entities().ToListAsync(ct);
        var notes = new List<string>();
        var ready = new List<(byte[] Bytes, FontFile Font)>();
        foreach (var bytes in request.Files)
        {
            if (bytes.Length > MaxBytes) return Fail("A font file can be 5 MB at most.");
            if (FontFile.Read(bytes) is not { } font || font.Family.Length < 2) return Fail("One file isn't a font we can read. Use TTF, OTF or WOFF2.");
            if (font.Restricted) return Fail($"The maker of {font.Family} doesn't allow it in cards and PDFs. Use another font.");
            if (DesignFonts.IsBuiltIn(font.Family)) return Fail($"{font.Family} is already in the list.");
            if (added.Any(f => f.Family.Equals(font.Family, StringComparison.OrdinalIgnoreCase) && f.WeightFrom == font.WeightFrom && f.Italic == font.Italic)
                || ready.Any(f => f.Font.Family == font.Family && f.Font.WeightFrom == font.WeightFrom && f.Font.Italic == font.Italic))
                return Fail($"This style of {font.Family} is already in the list.");
            ready.Add((bytes, font));
        }
        foreach (var (bytes, font) in ready)
        {
            repo.Add(new DesignFont
            {
                Id = Guid.NewGuid(), Family = font.Family, FileName = await files.SaveFontAsync(bytes, font.Extension, ct),
                WeightFrom = font.WeightFrom, WeightTo = font.WeightTo, Italic = font.Italic, HasHindi = font.HasHindi,
                License = license, AddedOn = DateTime.UtcNow, AddedBy = request.Editor,
            });
            if (!font.HasHindi)
                notes.Add(font.MissingHindi.Length > 0
                    ? $"{font.Family} doesn't have these Hindi letters: {string.Join(" ", font.MissingHindi.Take(12))}{(font.MissingHindi.Length > 12 ? " …" : "")}. Use it for English only."
                    : $"{font.Family} can't join Hindi letters (क्ष, श्री). Use it for English only.");
        }
        await uow.SaveAsync(ct);
        return await ListAsync(notes.Count == 0 ? "Font added." : string.Join("\n", notes.Distinct()), ct);
    }

    public async Task<Result<List<FontFamilyDto>>> Handle(ShowFontCommand request, CancellationToken ct)
    {
        var family = await uow.Repository<DesignFont>().Entities().Where(f => f.Family == request.Name).ToListAsync(ct);
        if (family.Count == 0) return Fail("Only fonts you added can be hidden.");
        family.ForEach(f => f.IsActive = request.IsActive);
        await uow.SaveAsync(ct);
        return await ListAsync(request.IsActive ? "Themes can use this font." : "Hidden. Designs that use it keep it.", ct);
    }

    public async Task<Result<List<FontFamilyDto>>> Handle(DeleteFontCommand request, CancellationToken ct)
    {
        var repo = uow.Repository<DesignFont>();
        var family = await repo.Entities().Where(f => f.Family == request.Name).ToListAsync(ct);
        if (family.Count == 0) return Fail("Only fonts you added can be deleted.");
        var name = family[0].Family;
        if ((await UsesAsync(ct)).Any(u => u.Fonts.Contains(name))
            || await uow.Repository<DesignVersion>().Entities().AnyAsync(v => v.ContentJson.Contains("\"" + name + "\""), ct))
            return Fail("A design or an old version uses this font. Hide it instead.");
        foreach (var font in family) repo.Delete(font.Id);
        await uow.SaveAsync(ct);
        family.ForEach(f => files.Delete(f.FileName));
        return await ListAsync("Font deleted.", ct);
    }

    private static Result<List<FontFamilyDto>> Fail(string why) => Result<List<FontFamilyDto>>.Fail(why);

    private async Task<Result<List<FontFamilyDto>>> ListAsync(string message, CancellationToken ct)
    {
        await DesignFonts.RefreshAsync(uow, ct, now: true);
        var uses = await UsesAsync(ct);
        return Result<List<FontFamilyDto>>.Success(DesignFonts.All.OrderBy(f => f.IsBuiltIn).ThenBy(f => f.Name)
            .Select(f => new FontFamilyDto(f.Name, f.HasHindi, f.IsBuiltIn, f.IsActive, f.License, f.Faces,
                uses.Where(u => u.Fonts.Contains(f.Name)).Select(u => u.Design).Distinct().ToList())).ToList(), message);
    }

    /// <summary>The fonts of every theme and artwork, live and draft.</summary>
    private async Task<List<(string Design, HashSet<string> Fonts)>> UsesAsync(CancellationToken ct)
    {
        var designs = await uow.Repository<InvitationTemplate>().Entities().AsNoTracking().Where(t => t.Theme != null || t.Artwork != null || t.DraftJson != null)
            .Select(t => new { t.Name, t.Theme, t.Artwork, t.DraftJson }).ToListAsync(ct);
        return designs.Select(d =>
        {
            var draft = d.DraftJson == null ? null : DesignContent.Read(d.DraftJson);
            var themes = new[] { DesignTheme.Read(d.Theme), draft?.Theme }.OfType<DesignTheme>()
                .SelectMany(t => new[] { t.Main, t.Print }).SelectMany(l => l.Fonts?.Values.ToList() ?? []);
            var boxes = new[] { DesignArtwork.Read(d.Artwork), draft?.Artwork }.OfType<DesignArtwork>().SelectMany(a => a.FontsUsed());
            return (d.Name, themes.Concat(boxes).ToHashSet(StringComparer.OrdinalIgnoreCase));
        }).ToList();
    }
}
