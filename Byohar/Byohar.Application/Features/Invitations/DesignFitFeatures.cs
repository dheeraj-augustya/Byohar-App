using Byohar.Application.Features.Invitations.Themes;
using Byohar.Application.Features.ShagunBook;
using Byohar.Application.Interfaces.Persistance;
using Byohar.Application.Interfaces.Printing;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Byohar.Shared.Wrapper;
using MediatR;

namespace Byohar.Application.Features.Invitations;

/// <summary>One place where text doesn't fit.</summary>
/// <param name="Case">"Hindi, very long names".</param>
/// <param name="Where">"Page 3", "Printed card" or the part's heading.</param>
public record FitProblem(string Case, string Where, string Text, string Reason);

/// <param name="Cases">Everything that was tried, so "no problems" says what it covers.</param>
public record FitReport(List<string> Cases, List<FitProblem> Problems);

/// <summary>The admin's "Test" button: draws the design being edited with short and very long names, and with few and many entries.</summary>
public class TestDesignFitQuery : PreviewInvitationDesignQuery, IRequest<Result<FitReport>>;

public class TestDesignFitQueryHandler(IUnitOfWork uow, IPrintPdfRenderer renderer, IDesignFiles files)
    : IRequestHandler<TestDesignFitQuery, Result<FitReport>>
{
    private const string LongNameEn = "Raghavendra Pratap Narayan Singh & Mahalakshmi Chandrashekhari Devi";
    private const string LongNameHi = "राघवेंद्र प्रताप नारायण सिंह संग महालक्ष्मी चंद्रशेखरी देवी";

    public async Task<Result<FitReport>> Handle(TestDesignFitQuery request, CancellationToken ct)
    {
        await DesignFonts.RefreshAsync(uow, ct);
        if (request.LookProblems() is { Count: > 0 } wrong) return Result<FitReport>.Fail(wrong);
        request.UseArtwork();
        var theme = DesignTheme.Read(request.Theme?.ToJson());
        var embedded = DesignFiles.Embedded(files, small: true);
        var design = new InvitationDesign(request.Html ?? "", request.Css ?? "", request.CompiledScript ?? "", "", null) { Look = theme?.Main, Files = embedded };
        var pages = new List<(string Case, string Html, FitPage Kind)>();
        foreach (var language in new[] { CardLanguage.Hindi, CardLanguage.English })
        {
            var tag = language == CardLanguage.Hindi ? "Hindi" : "English";
            if (request.Kind == DesignKind.ShagunBook)
                pages.AddRange(Books(language).Select(b => ($"{tag}, {b.Name}", ShagunBookDocument.PdfPage(design, b.Model), FitPage.Book)));
            else
            {
                var texts = await CardTexts.LoadAsync(uow, ct);
                var head = await DesignSymbols.HeadAsync(uow, request.Symbols, language, texts, ct);
                foreach (var (name, model) in Cards(language, texts, head))
                {
                    pages.Add(($"{tag}, {name}", InvitationDocument.Page(design, model), FitPage.Card));
                    if (!string.IsNullOrWhiteSpace(request.PrintHtml))
                        pages.Add(($"{tag}, {name}, printed card", PrintCardDocument.Page(request.PrintHtml, request.PrintCss ?? "", model, renderer.FontBaseUrl,
                            preview: false, look: theme?.Print, files: embedded), FitPage.Print));
                }
            }
        }

        // The renderer decides how many run at once.
        var results = await Task.WhenAll(pages.Select(p => renderer.FitProblemsAsync(p.Html, p.Kind, ct)));
        if (results.FirstOrDefault(r => !r.Succeeded) is { } failed) return Result<FitReport>.Fail(failed.Messages);
        return Result<FitReport>.Success(new FitReport(pages.Select(p => p.Case).ToList(),
            pages.Zip(results).SelectMany(p => p.Second.Data!.Select(f => f with { Case = p.First.Case })).ToList()));
    }

    private static IEnumerable<(string Name, InvitationModel Model)> Cards(CardLanguage language, CardTexts texts, CardHead head)
    {
        var hindi = language == CardLanguage.Hindi;
        InvitationModel Card(string names, int functions, string family, string contact, bool long_) => InvitationModels.Sample(names, Enumerable.Range(0, functions).Select(i => new Event
        {
            Title = hindi ? (long_ ? "मेहंदी एवं महिला संगीत समारोह" : "शुभ विवाह") : long_ ? "Mehndi and Ladies Sangeet Ceremony" : "Shubh Vivah",
            Date = DateTime.UtcNow.Date.AddDays(40 + i), IsActive = true,
            Location = hindi ? (long_ ? "श्री राधाकृष्ण मंगल कार्यालय, स्टेशन रोड के पास, वाजिदपुर, जिला बुलंदशहर" : "जयपुर")
                : long_ ? "Shri Radhakrishna Mangal Karyalaya, near Station Road, Wajidpur, District Bulandshahr" : "Jaipur",
        }).ToList(), hostFamily: family, contact: contact, language: language, texts: texts, head: head);
        yield return ("short names, 1 function", hindi ? Card("ओम संग उमा", 1, "राव परिवार", "राव", false) : Card("Om & Uma", 1, "Rao Parivar", "Rao", false));
        yield return ("very long names, 5 functions", hindi
            ? Card(LongNameHi, 5, "श्रीमान सूर्यनारायण विश्वेश्वरैया चौधरी एवं समस्त परिवार", "सूर्यनारायण विश्वेश्वरैया चौधरी, 98765 43210", true)
            : Card(LongNameEn, 5, "Shriman Suryanarayan Vishweshwaraiya Chaudhary evam Parivar", "Suryanarayan Vishweshwaraiya Chaudhary, 98765 43210", true));
    }

    private static IEnumerable<(string Name, ShagunBookModel Model)> Books(CardLanguage language)
    {
        var hindi = language == CardLanguage.Hindi;
        var day = DateTime.UtcNow.Date;
        List<BookCeremonySource> functions = [new("Haldi", day.AddDays(-2), "Jaipur", "हल्दी", "जयपुर"), new("Shubh Vivah", day.AddDays(-1), "The Leela Palace, Jaipur", "शुभ विवाह", "द लीला पैलेस, जयपुर")];
        ShagunBookModel Book(string name, int entries, bool long_) => ShagunBookBuilder.Build(name, Enumerable.Range(1, entries).Select(i =>
        {
            var gift = long_ ? i % 2 == 0 : i % 5 == 0;
            return new BookSource(long_ ? "Shriman Raghavendra Pratap Narayan Singh Chaudhary evam Samast Parivar" : $"Ramesh Verma {i}", "Family friend", "Jaipur", null,
                i % 3 == 0 ? "Haldi" : "Shubh Vivah", i % 7 == 0 ? 0 : i * 101, !gift && i % 7 != 0 ? null : long_ ? "Silver dinner set, Banarasi saree, gold chain, brass lamp" : "Silver glass",
                null, day.AddHours(-i))
            {
                Family = Guid.NewGuid(), CityHi = "जयपुर", CeremonyHi = i % 3 == 0 ? "हल्दी" : "शुभ विवाह",
                NameHi = long_ ? "श्रीमान राघवेंद्र प्रताप नारायण सिंह चौधरी एवं समस्त परिवार" : $"रमेश वर्मा {i}",
                GiftsHi = !gift && i % 7 != 0 ? null : long_ ? "चाँदी का डिनर सेट, बनारसी साड़ी, सोने की चेन, पीतल का दीपक" : "चाँदी का गिलास",
            };
        }).ToList(), functions, Notifications.WeddingClock.Now, language: language);
        yield return ("short name, 1 entry", Book(hindi ? "ओम संग उमा" : "Om & Uma", 1, false));
        yield return ("very long names, 40 entries", Book(hindi ? LongNameHi : LongNameEn, 40, true));
        yield return ("500 entries", Book(hindi ? "आरव संग अनन्या" : "Aarav & Ananya", 500, false));
    }
}
