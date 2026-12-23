using System.Text.RegularExpressions;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

// Platform admin: the "Card texts" page. The controller allows platform admins only.

public class CardTextDto
{
    public string Key { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public string English { get; set; } = string.Empty;
    public string Hindi { get; set; } = string.Empty;

    /// <summary>The built-in wording; null for a text the admin added.</summary>
    public string? DefaultEnglish { get; set; }
    public string? DefaultHindi { get; set; }

    /// <summary>Names of the designs that show it.</summary>
    public List<string> UsedIn { get; set; } = new();
}

public class GetCardTextsQuery : IRequest<Result<List<CardTextDto>>> { }

public class CardTextChange
{
    public string? Key { get; set; }
    public string? English { get; set; }
    public string? Hindi { get; set; }
}

/// <summary>Saves the given texts; the others stay as they are. A new key adds a text.</summary>
public class SaveCardTextsCommand : IRequest<Result<List<CardTextDto>>>
{
    public List<CardTextChange> Items { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Editor { get; set; }
}

/// <summary>Removes a text the admin added. Built-in texts can't be removed.</summary>
public class DeleteCardTextCommand : IRequest<Result<List<CardTextDto>>>
{
    public string Key { get; set; } = string.Empty;
}

public partial class CardTextAdminHandler(IUnitOfWork uow) :
    IRequestHandler<GetCardTextsQuery, Result<List<CardTextDto>>>,
    IRequestHandler<SaveCardTextsCommand, Result<List<CardTextDto>>>,
    IRequestHandler<DeleteCardTextCommand, Result<List<CardTextDto>>>
{
    public const int MaxLength = 500;
    private const string OwnGroup = "Added by you";

    /// <summary>Slots a line may leave out: the sentence still says everything.</summary>
    private static readonly string[] Optional = ["you"];

    [GeneratedRegex("^[a-z][A-Za-z0-9]{1,39}$")]
    private static partial Regex ValidKey();

    public async Task<Result<List<CardTextDto>>> Handle(GetCardTextsQuery request, CancellationToken ct) =>
        Result<List<CardTextDto>>.Success(await ListAsync(ct));

    public async Task<Result<List<CardTextDto>>> Handle(SaveCardTextsCommand request, CancellationToken ct)
    {
        var errors = request.Items.SelectMany(Validate).ToList();
        if (request.Items.GroupBy(i => i.Key, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            errors.Add("The same key is there twice.");
        if (errors.Count > 0) return Result<List<CardTextDto>>.Fail(errors);

        var repo = uow.Repository<CardText>();
        var stored = await repo.Entities().ToListAsync(ct);
        foreach (var item in request.Items)
        {
            var (key, english, hindi) = (item.Key!, item.English!.Trim(), item.Hindi!.Trim());
            var row = stored.FirstOrDefault(s => s.Key == key);
            // Back to the built-in wording: nothing to store.
            if (CardTexts.BuiltIn.Any(b => b.Key == key && b.English == english && b.Hindi == hindi))
            {
                if (row != null) repo.Delete(key);
                continue;
            }
            if (row == null) repo.Add(row = new CardText { Key = key });
            row.English = english;
            row.Hindi = hindi;
            row.UpdatedOn = DateTime.UtcNow;
            row.UpdatedBy = request.Editor;
        }
        await uow.SaveAsync(ct);
        return Result<List<CardTextDto>>.Success(await ListAsync(ct), "Card texts saved.");
    }

    public async Task<Result<List<CardTextDto>>> Handle(DeleteCardTextCommand request, CancellationToken ct)
    {
        var text = (await ListAsync(ct)).FirstOrDefault(t => t.Key == request.Key);
        if (text == null) return Result<List<CardTextDto>>.Fail("Text not found.");
        if (text.DefaultEnglish != null) return Result<List<CardTextDto>>.Fail("Built-in texts can't be deleted.");
        if (text.UsedIn.Count > 0)
            return Result<List<CardTextDto>>.Fail($"Still used in: {string.Join(", ", text.UsedIn)}. Remove it from the design first.");

        uow.Repository<CardText>().Delete(text.Key);
        await uow.SaveAsync(ct);
        return Result<List<CardTextDto>>.Success(await ListAsync(ct), "Text deleted.");
    }

    public static IEnumerable<string> Validate(CardTextChange item)
    {
        var key = item.Key ?? "";
        var builtIn = CardTexts.BuiltIn.FirstOrDefault(b => b.Key == key);
        if (!ValidKey().IsMatch(key)
            || (builtIn == null && CardTexts.BuiltIn.Any(b => b.Key.Equals(key, StringComparison.OrdinalIgnoreCase))))
        {
            yield return $"“{key}”: use a new key of 2 to 40 English letters and digits, starting with a small letter.";
            yield break;
        }

        foreach (var (language, value) in new[] { ("English", item.English), ("Hindi", item.Hindi) })
        {
            var text = value?.Trim() ?? "";
            if (text.Length is 0 or > MaxLength)
            {
                yield return $"“{key}”: enter the {language} text ({MaxLength} characters max).";
                continue;
            }
            if (text.Contains("{{")) yield return $"“{key}” ({language}): placeholders in double braces don't work inside a text.";
            if (builtIn == null) continue;
            var known = CardTexts.Slots(builtIn.English).Union(CardTexts.Slots(builtIn.Hindi)).ToList();
            var used = CardTexts.Slots(text);
            foreach (var missing in known.Except(used).Except(Optional))
                yield return $"“{key}” ({language}): keep {{{missing}}} in the text.";
            foreach (var unknown in used.Except(known))
                yield return $"“{key}” ({language}): {{{unknown}}} can't be used here.";
        }
    }

    private async Task<List<CardTextDto>> ListAsync(CancellationToken ct)
    {
        var stored = await uow.Repository<CardText>().Entities().AsNoTracking().OrderBy(t => t.Key).ToListAsync(ct);
        var designs = await uow.Repository<InvitationTemplate>().Entities().AsNoTracking().OrderBy(t => t.SortOrder)
            .Select(t => new { t.Name, Code = t.Html + t.Script + t.MessageTemplate + t.MessageTemplateHi + t.PrintHtml })
            .ToListAsync(ct);

        List<string> UsedIn(string key)
        {
            // Designs show the "startsAt" line as {{timeText}}.
            var use = new Regex(key == "startsAt" ? @"\btimeText\b" : $@"\bt\??\.{key}\b");
            return designs.Where(d => use.IsMatch(d.Code)).Select(d => d.Name).ToList();
        }

        var list = CardTexts.BuiltIn.Select(b =>
        {
            var changed = stored.FirstOrDefault(s => s.Key == b.Key);
            return new CardTextDto
            {
                Key = b.Key, Group = b.Group, English = changed?.English ?? b.English, Hindi = changed?.Hindi ?? b.Hindi,
                DefaultEnglish = b.English, DefaultHindi = b.Hindi, UsedIn = UsedIn(b.Key),
            };
        }).ToList();
        list.AddRange(stored.Where(s => CardTexts.BuiltIn.All(b => b.Key != s.Key)).Select(s => new CardTextDto
        {
            Key = s.Key, Group = OwnGroup, English = s.English, Hindi = s.Hindi, UsedIn = UsedIn(s.Key),
        }));
        return list;
    }
}
