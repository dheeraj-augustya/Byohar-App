using System.Text.RegularExpressions;
using Byohar.Application.Extensions;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Application.Features.Invitations;

// Platform admin: the "Word list" page. The controller allows platform admins only.

public class HindiWordDto
{
    public string English { get; set; } = string.Empty;
    public string Hindi { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;

    /// <summary>The built-in Hindi; null for a word the admin added.</summary>
    public string? DefaultHindi { get; set; }
}

public class HindiWordChange
{
    public string? English { get; set; }
    public string? Hindi { get; set; }
}

public class GetWordListQuery : IRequest<Result<List<HindiWordDto>>> { }

/// <summary>Saves the given words; the others stay as they are.</summary>
public class SaveWordsCommand : IRequest<Result<List<HindiWordDto>>>
{
    public List<HindiWordChange> Items { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Editor { get; set; }
}

/// <summary>Removes a word the admin added, or puts a built-in word back.</summary>
public class DeleteWordCommand : IRequest<Result<List<HindiWordDto>>>
{
    public string English { get; set; } = string.Empty;
}

/// <summary>What the system would write for a text now.</summary>
public class TestWordQuery : IRequest<Result<WordTest>>
{
    public string? Text { get; set; }
}

/// <param name="Sure">False when some word isn't in the list and was written by its sound.</param>
public record WordTest(string Hindi, bool Sure);

public partial class WordListHandler(IUnitOfWork uow) :
    IRequestHandler<GetWordListQuery, Result<List<HindiWordDto>>>,
    IRequestHandler<SaveWordsCommand, Result<List<HindiWordDto>>>,
    IRequestHandler<DeleteWordCommand, Result<List<HindiWordDto>>>,
    IRequestHandler<TestWordQuery, Result<WordTest>>
{
    [GeneratedRegex("^[a-z]+( [a-z]+){0,2}$")]
    private static partial Regex Phrase();

    private static readonly string[] Relations =
    [
        "son", "daughter", "wife", "husband", "brother", "sister", "father", "mother", "mama", "mami", "chacha", "chachi", "tau", "tai",
        "bua", "phupha", "mausi", "mausa", "nana", "nani", "dada", "dadi", "bhaiya", "bhabhi", "didi", "jija", "uncle", "aunty", "cousin",
        "friend", "friends", "family friends", "neighbour", "neighbours", "colleague", "colleagues", "guest", "guests",
    ];

    /// <summary>Loads the admin's words into the converter. Called at start-up and before a book is made.</summary>
    public static async Task RefreshAsync(IQueryable<HindiWord> words, CancellationToken ct) =>
        Hinglish.Use((await words.AsNoTracking().ToListAsync(ct)).Select(w => KeyValuePair.Create(w.English, w.Hindi)));

    public async Task<Result<List<HindiWordDto>>> Handle(GetWordListQuery request, CancellationToken ct) =>
        Result<List<HindiWordDto>>.Success(await ListAsync(ct));

    public async Task<Result<List<HindiWordDto>>> Handle(SaveWordsCommand request, CancellationToken ct)
    {
        foreach (var item in request.Items) item.English = TextTidy.Line(item.English).ToLowerInvariant();
        var errors = request.Items.SelectMany(Validate).ToList();
        if (request.Items.GroupBy(i => i.English).Any(g => g.Count() > 1)) errors.Add("The same word is there twice.");
        if (errors.Count > 0) return Result<List<HindiWordDto>>.Fail(errors);

        var texts = await CardTexts.LoadAsync(uow, ct);
        var repo = uow.Repository<HindiWord>();
        var stored = await repo.Entities().ToListAsync(ct);
        foreach (var item in request.Items)
        {
            var (english, hindi) = (item.English!, TextTidy.Line(item.Hindi));
            var row = stored.FirstOrDefault(s => s.English == english);
            // Back to the built-in word: nothing to store.
            if (BuiltIn(english, texts) == hindi)
            {
                if (row != null) repo.Delete(english);
                continue;
            }
            if (row == null) repo.Add(row = new HindiWord { English = english });
            row.Hindi = hindi;
            row.UpdatedOn = DateTime.UtcNow;
            row.UpdatedBy = request.Editor;
        }
        return await SavedAsync("Words saved.", ct);
    }

    public async Task<Result<List<HindiWordDto>>> Handle(DeleteWordCommand request, CancellationToken ct)
    {
        var english = TextTidy.Line(request.English).ToLowerInvariant();
        var repo = uow.Repository<HindiWord>();
        if (!await repo.Entities().AnyAsync(w => w.English == english, ct)) return Result<List<HindiWordDto>>.Fail("Word not found.");
        repo.Delete(english);
        return await SavedAsync("Word removed.", ct);
    }

    public Task<Result<WordTest>> Handle(TestWordQuery request, CancellationToken ct)
    {
        var text = TextTidy.Line(request.Text);
        return Task.FromResult(text.Length is 0 or > 200
            ? Result<WordTest>.Fail("Type a word or a short text to test.")
            : Result<WordTest>.Success(new WordTest(Hinglish.ToHindi(text), Hinglish.AllKnown(text))));
    }

    public static IEnumerable<string> Validate(HindiWordChange item)
    {
        var hindi = TextTidy.Line(item.Hindi);
        if (item.English is not { Length: <= 60 } english || !Phrase().IsMatch(english))
            yield return $"“{item.English}”: use one to three words in English letters.";
        else if (hindi.Length is 0 or > 100 || !Hinglish.HasHindi(hindi))
            yield return $"“{english}”: enter the Hindi (100 letters max).";
        else if (Hinglish.HasLatin(hindi))
            yield return $"“{english}”: the Hindi still has English letters.";
    }

    private async Task<Result<List<HindiWordDto>>> SavedAsync(string message, CancellationToken ct)
    {
        await uow.SaveAsync(ct);
        await RefreshAsync(uow.Repository<HindiWord>().Entities(), ct);
        return Result<List<HindiWordDto>>.Success(await ListAsync(ct), message);
    }

    // A function name is printed with its card text; every other word with the shared word list.
    private static string? BuiltIn(string english, CardTexts texts) =>
        IsFunction(english) ? FunctionNames.CardText(english, texts) : Hinglish.Data.Words.GetValueOrDefault(english);

    // "ring" is also a gift.
    private static bool IsFunction(string english) => english != "ring" && FunctionNames.AllSpellings.Contains(english);

    private async Task<List<HindiWordDto>> ListAsync(CancellationToken ct)
    {
        var own = await uow.Repository<HindiWord>().Entities().AsNoTracking().ToDictionaryAsync(w => w.English, w => w.Hindi, ct);
        var texts = await CardTexts.LoadAsync(uow, ct);
        string Group(string word) => Hinglish.Data.Short.Contains(word) ? "Short forms"
            : IsFunction(word) ? "Function names"
            : Relations.Contains(word) ? "Relations"
            : "Other words";
        // Single letters are the converter's alphabet, not words.
        var builtIn = FunctionNames.AllSpellings.Where(IsFunction).Concat(Hinglish.Data.Words.Keys.Where(w => w.Length > 1)).Distinct().ToList();
        string[] order = ["Added by you", "Short forms", "Function names", "Relations", "Other words"];
        return builtIn.Select(w => new HindiWordDto
            {
                English = w, Group = Group(w), DefaultHindi = BuiltIn(w, texts), Hindi = own.GetValueOrDefault(w) ?? BuiltIn(w, texts)!,
            })
            .Concat(own.Where(o => !builtIn.Contains(o.Key)).Select(o => new HindiWordDto { English = o.Key, Hindi = o.Value, Group = order[0] }))
            .OrderBy(w => Array.IndexOf(order, w.Group)).ThenBy(w => w.English, StringComparer.Ordinal).ToList();
    }
}
