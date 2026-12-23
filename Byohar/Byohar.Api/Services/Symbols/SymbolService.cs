using Byohar.Application.Extensions;
using Byohar.Application.Features.Symbols;
using Byohar.Domain.Entities.Invitations;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Symbols;

/// <param name="Svg">Cleaned markup, or null for a picture.</param>
/// <param name="ImageUrl">Address of the picture on this server, or null for an SVG.</param>
public record SymbolDto(Guid Id, string NameEn, string NameHi, string? BlessingHi, string? BlessingEn, SymbolCategory Category,
    string? Svg, string? ImageUrl, bool HasOwnColors, bool IsVisible);

/// <summary>An uploaded file as it will be stored, shown before saving.</summary>
/// <param name="ImageUrl">The picture as a data: address.</param>
public record SymbolFilePreview(string? Svg, string? ImageUrl, bool HasOwnColors, IReadOnlyList<string> Removed);

public class SymbolForm
{
    public string? NameEn { get; set; }
    public string? NameHi { get; set; }
    public string? BlessingHi { get; set; }
    public string? BlessingEn { get; set; }
    public SymbolCategory Category { get; set; }
    public bool IsVisible { get; set; } = true;

    /// <summary>Needed for a new symbol. Without one, a saved symbol keeps its file.</summary>
    public IFormFile? File { get; set; }
}

public record SymbolOrder(List<Guid>? Ids);
public record SymbolVisibility(bool Visible);

/// <summary>The library of card symbols. Platform admins only (checked by the controller).</summary>
public class SymbolService(ApplicationDbContext db)
{
    public const int MaxText = 60;
    private const string NotFound = "Symbol not found.";

    public async Task<List<SymbolDto>> ListAsync(CancellationToken ct) =>
        (await db.CardSymbols.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.CreatedOn)
            .Select(s => new { s.Id, s.NameEn, s.NameHi, s.BlessingHi, s.BlessingEn, s.Category, s.Svg, s.FileVersion, s.HasOwnColors, s.IsVisible })
            .ToListAsync(ct))
        .Select(s => new SymbolDto(s.Id, s.NameEn, s.NameHi, s.BlessingHi, s.BlessingEn, s.Category, s.Svg,
            s.Svg == null ? ImageUrl(s.Id, s.FileVersion) : null, s.HasOwnColors, s.IsVisible)).ToList();

    public static string ImageUrl(Guid id, int version) => Byohar.Application.Features.Invitations.CardTopOptions.PicturePath(id, version);

    public Task<byte[]?> ImageAsync(Guid id, CancellationToken ct) =>
        db.CardSymbols.AsNoTracking().Where(s => s.Id == id).Select(s => s.WebImage).FirstOrDefaultAsync(ct);

    public async Task<Result<SymbolFilePreview>> PreviewAsync(IFormFile? file, CancellationToken ct)
    {
        var (read, error) = await ReadAsync(file, ct);
        return read == null ? Result<SymbolFilePreview>.Fail(error!) : Result<SymbolFilePreview>.Success(new SymbolFilePreview(read.Svg,
            read.WebImage == null ? null : "data:image/png;base64," + Convert.ToBase64String(read.WebImage), read.HasOwnColors, read.Removed));
    }

    /// <summary>Adds a symbol at the end of the list, or changes one.</summary>
    public async Task<Result<SymbolDto>> SaveAsync(Guid? id, SymbolForm form, string admin, CancellationToken ct)
    {
        var problems = new List<string>();
        string? Text(string? value, string label, bool required)
        {
            var text = TextTidy.LineOrNull(value);
            if (text == null && required) problems.Add($"Enter the {label}.");
            if (text?.Length > MaxText) problems.Add($"The {label} is too long ({MaxText} letters max).");
            return text;
        }
        var nameEn = Text(form.NameEn, "English name", required: true);
        var nameHi = Text(form.NameHi, "Hindi name", required: true);
        var blessingHi = Text(form.BlessingHi, "Hindi line", required: false);
        var blessingEn = Text(form.BlessingEn, "line for English cards", required: false);
        if (!Enum.IsDefined(form.Category)) problems.Add("Choose a category.");
        if (id == null && form.File == null) problems.Add("Choose a file first.");
        if (problems.Count > 0) return Result<SymbolDto>.Fail(problems);

        StoredFile? file = null;
        if (form.File != null)
        {
            (file, var error) = await ReadAsync(form.File, ct);
            if (file == null) return Result<SymbolDto>.Fail(error!);
        }

        CardSymbol? symbol;
        if (id == null)
        {
            var last = await db.CardSymbols.MaxAsync(s => (int?)s.SortOrder, ct) ?? -1;
            symbol = new CardSymbol { Id = Guid.NewGuid(), SortOrder = last + 1, CreatedOn = DateTime.UtcNow };
            db.CardSymbols.Add(symbol);
        }
        else
        {
            symbol = await db.CardSymbols.FirstOrDefaultAsync(s => s.Id == id, ct);
            if (symbol == null) return Result<SymbolDto>.Fail(NotFound);
            if (file != null) symbol.FileVersion++;
        }
        (symbol.NameEn, symbol.NameHi, symbol.BlessingHi, symbol.BlessingEn) = (nameEn!, nameHi!, blessingHi, blessingEn);
        (symbol.Category, symbol.IsVisible) = (form.Category, form.IsVisible);
        (symbol.UpdatedOn, symbol.UpdatedBy) = (DateTime.UtcNow, admin);
        if (file != null)
            (symbol.Svg, symbol.PrintImage, symbol.WebImage, symbol.HasOwnColors) = (file.Svg, file.PrintImage, file.WebImage, file.HasOwnColors);
        await db.SaveChangesAsync(ct);
        return Result<SymbolDto>.Success((await ListAsync(ct)).First(s => s.Id == symbol.Id), "Symbol saved.");
    }

    /// <summary>Ids in the new order. Symbols another admin added meanwhile go to the end.</summary>
    public async Task<Result<List<SymbolDto>>> ReorderAsync(List<Guid> ids, CancellationToken ct)
    {
        var current = await db.CardSymbols.OrderBy(s => s.SortOrder).ThenBy(s => s.CreatedOn).Select(s => s.Id).ToListAsync(ct);
        var order = ids.Distinct().Where(current.Contains).ToList();
        order.AddRange(current.Except(order));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        for (var i = 0; i < order.Count; i++)
        {
            var (id, position) = (order[i], i);
            await db.CardSymbols.Where(s => s.Id == id && s.SortOrder != position).ExecuteUpdateAsync(s => s.SetProperty(x => x.SortOrder, position), ct);
        }
        await tx.CommitAsync(ct);
        return Result<List<SymbolDto>>.Success(await ListAsync(ct), "Order saved.");
    }

    public async Task<Result<string>> ShowAsync(Guid id, bool visible, string admin, CancellationToken ct)
    {
        var changed = await db.CardSymbols.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsVisible, visible)
            .SetProperty(x => x.UpdatedOn, DateTime.UtcNow).SetProperty(x => x.UpdatedBy, admin), ct);
        return changed == 0 ? Result<string>.Fail(NotFound) : Result<string>.Success("", visible ? "Families can choose it again." : "Hidden from families.");
    }

    /// <summary>The deleted symbol's name.</summary>
    public async Task<Result<string>> DeleteAsync(Guid id, CancellationToken ct)
    {
        var name = await db.CardSymbols.Where(s => s.Id == id).Select(s => s.NameEn).FirstOrDefaultAsync(ct);
        if (name == null) return Result<string>.Fail(NotFound);
        var designs = (await db.InvitationTemplates.AsNoTracking().Where(t => t.DefaultSymbolId == id || t.AllowedSymbolIds != null)
                .Select(t => new { t.Name, t.DefaultSymbolId, t.AllowedSymbolIds }).ToListAsync(ct))
            .Where(t => t.DefaultSymbolId == id || t.AllowedSymbolIds!.Contains(id)).Select(t => t.Name).ToList();
        var weddings = await db.Tenants.CountAsync(t => t.CardSymbolId == id, ct);
        var orders = await db.PrintOrders.CountAsync(o => o.Items.Any(i => i.SymbolId == id), ct);
        if (weddings > 0) designs.Add(weddings == 1 ? "1 wedding" : $"{weddings} weddings");
        if (orders > 0) designs.Add(orders == 1 ? "1 printed card order" : $"{orders} printed card orders");
        if (designs.Count > 0) return Result<string>.Fail($"This symbol is used in {string.Join(", ", designs)}, so it can't be deleted. Hide it instead.");
        await db.CardSymbols.Where(s => s.Id == id).ExecuteDeleteAsync(ct);
        return Result<string>.Success(name, "Symbol deleted.");
    }

    // ───────────── Files ─────────────

    private sealed record StoredFile(string? Svg, byte[]? PrintImage, byte[]? WebImage, bool HasOwnColors, IReadOnlyList<string> Removed);

    /// <summary>Goes by what is in the file, not by its name.</summary>
    private static async Task<(StoredFile? File, string? Error)> ReadAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is not { Length: > 0 }) return (null, "Choose a file first.");
        if (file.Length > SymbolPicture.MaxBytes) return (null, "The file is too large (15 MB max).");
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        if (SymbolPicture.IsPng(bytes))
        {
            var (print, web, problem) = SymbolPicture.Read(bytes);
            return problem != null ? (null, problem) : (new StoredFile(null, print, web, true, []), null);
        }
        // Text that starts with a tag; anything else (JPG, PDF, Word…) isn't worth parsing.
        var start = System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (!start.StartsWith('<')) return (null, "Use an SVG or a transparent PNG.");
        var (svg, error) = SvgCleaner.Clean(bytes);
        return svg == null ? (null, error) : (new StoredFile(svg.Markup, null, null, svg.HasOwnColors, svg.Removed), null);
    }
}
