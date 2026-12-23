using System.Text.RegularExpressions;
using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.ShagunBook;
using Byohar.Domain.Entities.Invitations;
using Byohar.Infrastructure.Services.Printing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Byohar.Tests;

/// <summary>The words, numbers and pages of the printed Shagun book.</summary>
public class ShagunBookTests
{
    private static readonly DateTime Day = new(2027, 2, 10, 6, 0, 0, DateTimeKind.Utc);

    private static BookSource Gave(int i, decimal cash, string? gift = null, string name = "Madan Lal") =>
        new($"{name} {i}", "Mama ji", "wajidpur , Noida", null, "VIP Night", cash, gift, null, Day.AddMinutes(i)) { Family = Guid.NewGuid() };

    private static ShagunBookModel Book(CardLanguage language, IEnumerable<BookSource> sources) => ShagunBookBuilder.Build(
        "Aarav & Ananya", sources.ToList(), [new BookCeremonySource("VIP Night", Day, "wajidpur , Noida")], Day, language: language);

    [Fact]
    public void CountsAgreeWithTheirWord()
    {
        var one = Book(CardLanguage.English, [Gave(1, 1100, "Saree")]).Totals;
        Assert.Equal(("1 family", "1 blessing", "1 gift"), (one.FamiliesText, one.EntriesText, one.GiftsText));
        Assert.Equal(("Family", "Blessing", "Gift"), (one.FamiliesLabel, one.EntriesLabel, one.GiftsLabel));
        var many = Enumerable.Range(1, 26).Select(i => Gave(i, 1100, "Saree")).ToList();
        var english = Book(CardLanguage.English, many).Totals;
        Assert.Equal(("26 families", "26 blessings", "26 gifts"), (english.FamiliesText, english.EntriesText, english.GiftsText));
        var hindi = Book(CardLanguage.Hindi, many).Totals;
        Assert.Equal(("26 परिवार", "26 आशीर्वाद", "26 उपहार"), (hindi.FamiliesText, hindi.EntriesText, hindi.GiftsText));
        Assert.Equal("1 परिवार", Book(CardLanguage.Hindi, [Gave(1, 1)]).Totals.FamiliesText);
    }

    [Fact]
    public void AGiftWithoutMoneyIsNotInTheAverage()
    {
        var book = Book(CardLanguage.English, [Gave(1, 1000), Gave(2, 3000), Gave(3, 0, "Silver glass")]);
        Assert.Equal("₹2,000", book.Totals.AverageText);
        Assert.Equal("–", book.LedgerPages[0].Rows[2].CashText);
        Assert.True(book.HasFigures);
        Assert.False(Book(CardLanguage.English, [Gave(1, 1000)]).HasFigures);
        Assert.False(Book(CardLanguage.English, [Gave(1, 0, "Saree"), Gave(2, 0, "Saree")]).HasFigures);
        Assert.False(Book(CardLanguage.English, [Gave(1, 1000)]).HasGifts);
    }

    [Theory]
    [InlineData(100000, "₹1,00,000", "One Lakh Rupees Only", "एक लाख रुपये मात्र")]
    [InlineData(15000000, "₹1,50,00,000", "One Crore Fifty Lakh Rupees Only", "एक करोड़ पचास लाख रुपये मात्र")]
    public void MoneyIsWrittenTheIndianWay(int amount, string figures, string english, string hindi)
    {
        Assert.Equal(figures, ShagunBookBuilder.Rupees(amount));
        Assert.Equal(english, ShagunBookBuilder.RupeesInWords(amount));
        Assert.Equal(hindi, ShagunBookBuilder.RupeesInWords(amount, CardLanguage.Hindi));
    }

    [Fact]
    public void WordsAreConvertedButNamesAndPlacesWaitForTheOwner()
    {
        var row = Book(CardLanguage.Hindi, [Gave(1, 100)]).Entries[0];
        Assert.Equal(("Madan Lal 1", "Wajidpur, Noida", "मामा जी"), (row.Name, row.City, row.Relation));
        Assert.StartsWith("वीआईपी", row.Ceremony);
        var accepted = Book(CardLanguage.Hindi, [Gave(1, 100) with { NameHi = "मदन लाल", CityHi = "नोएडा" }]).Entries[0];
        Assert.Equal(("मदन लाल", "नोएडा"), (accepted.Name, accepted.City));
    }

    [Theory]
    [InlineData("wajidpur , Noida", "Wajidpur, Noida")]
    [InlineData("  the leela ,udaipur  ", "The leela, Udaipur")]
    [InlineData("नोएडा ,सेक्टर 63", "नोएडा, सेक्टर 63")]
    [InlineData(" ", null)]
    public void PlacesAreTidied(string typed, string? printed) => Assert.Equal(printed, TextTidy.Place(typed));

    [Theory]
    [InlineData("start at 7pm", "Starts at 7:00 PM", "समय: शाम 7:00 बजे")]
    [InlineData("Starts at 7.30 PM onwards", "Starts at 7:30 PM", "समय: शाम 7:30 बजे")]
    [InlineData("11 am", "Starts at 11:00 AM", "समय: सुबह 11:00 बजे")]
    [InlineData("Dinner at 9pm", "Dinner at 9:00 PM", "Dinner at 9:00 PM")]
    [InlineData("Hall 25pm", "Hall 25pm", "Hall 25pm")]
    public void TypedTimesAreWrittenProperly(string typed, string english, string hindi)
    {
        Assert.Equal(english, ClockTimes.Tidy(typed, CardLanguage.English, CardTexts.Default));
        Assert.Equal(hindi, ClockTimes.Tidy(typed, CardLanguage.Hindi, CardTexts.Default));
    }

    [Fact]
    public void TheAdminsWordComesFirst()
    {
        try
        {
            Hinglish.Use([new("mandap decor", "मंडप सजावट"), new("haldi", "हल्दी रस्म")]);
            Assert.Equal("मंडप सजावट", Hinglish.ToHindi("Mandap Decor"));
            Assert.Equal("हल्दी रस्म", FunctionNames.Hindi("Haldi Ceremony", CardTexts.Default));
        }
        finally { Hinglish.Use([]); }
        Assert.True(Hinglish.AllKnown("VIP Night"));
        Assert.False(Hinglish.AllKnown("Zorawarpur Night"));
    }

    [Theory]
    [InlineData("vip", "वीआईपी", 0)]
    [InlineData("two words", "दो शब्द", 0)]
    [InlineData("v.i.p", "वीआईपी", 1)]
    [InlineData("vip", "VIP", 1)]
    [InlineData("vip", "", 1)]
    public void WordsAreChecked(string english, string hindi, int errors) =>
        Assert.Equal(errors, WordListHandler.Validate(new HindiWordChange { English = english, Hindi = hindi }).Count());

    [Fact]
    public void NoHindiLineOfTheBookHasEnglishWords() =>
        Assert.All(BookTexts.In(CardLanguage.Hindi).Where(t => t.Key != "savePdf" && t.Key != "makingPdf"), t => Assert.DoesNotMatch("[A-Za-z]", t.Value));

    [Fact]
    public void OnlyARealBookOffersItsPdf()
    {
        var design = new InvitationDesign("<div class=\"sheet\"></div>", "", "", "", null);
        Assert.Contains("file=pdf", ShagunBookDocument.Page(design, Book(CardLanguage.Hindi, [])));
        Assert.DoesNotContain("file=pdf", ShagunBookDocument.Page(design, ShagunBookBuilder.Sample()));
        Assert.DoesNotContain("id=\"book-tools\"", ShagunBookDocument.PdfPage(design, Book(CardLanguage.Hindi, [])));
    }

    /// <summary>
    /// Makes every book design as a real PDF. Needs Chrome and the internet, so it runs only when
    /// BYOHAR_BOOK_PDFS names a folder for the files.
    /// </summary>
    [Theory]
    [InlineData("book-royal", CardLanguage.English)]
    [InlineData("book-royal", CardLanguage.Hindi)]
    [InlineData("book-ivory", CardLanguage.English)]
    [InlineData("book-ivory", CardLanguage.Hindi)]
    public async Task EveryBookIsAProperPdf(string key, CardLanguage language)
    {
        if (Environment.GetEnvironmentVariable("BYOHAR_BOOK_PDFS") is not { Length: > 0 } folder) return;
        string Read(string file) => File.ReadAllText(Path.Combine(Root(), "Byohar.Api", "Invitations", "Starters", key, file));
        var design = new InvitationDesign(Read("book.html"), Read("style.css"), Read("script.js"), "", null);
        await using var printer = new ChromePrintPdfRenderer(new ConfigurationBuilder().Build(), NullLogger<ChromePrintPdfRenderer>.Instance);
        const string longName = "Shriman Raghavendra Pratap Narayan Singh Chaudhary evam Samast Parivar, Wajidpur";
        var books = new Dictionary<string, ShagunBookModel>
        {
            ["sample"] = ShagunBookBuilder.Sample(language: language),
            ["0"] = Book(language, []),
            ["1"] = Book(language, [Gave(1, 100000)]),
            ["long"] = Book(language, Enumerable.Range(1, 40).Select(i => Gave(i, i * 1100, i % 2 == 0 ? "VIP silver dinner set, DJ system, Banarasi saree, gold chain" : null, longName) with
            {
                NameHi = "श्रीमान राघवेंद्र प्रताप नारायण सिंह चौधरी एवं समस्त परिवार, वाजिदपुर",
            })),
            ["500"] = Book(language, Enumerable.Range(1, 500).Select(i => Gave(i, i % 7 == 0 ? 0 : i * 11, i % 5 == 0 || i % 7 == 0 ? "Silver glass" : null))),
        };
        Directory.CreateDirectory(folder);
        await Task.WhenAll(books.Select(async b =>
        {
            var html = ShagunBookDocument.PdfPage(design, b.Value);
            var name = Path.Combine(folder, $"{key}-{(language == CardLanguage.Hindi ? "hi" : "en")}-{b.Key}");
            await File.WriteAllTextAsync(name + ".html", html);
            var pdf = await printer.RenderBookAsync(html);
            Assert.True(pdf.Succeeded, $"{name}: {string.Join(" ", pdf.Messages)}");
            await File.WriteAllBytesAsync(name + ".pdf", pdf.Data!);
        }));
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetDirectoryName(Path.GetDirectoryName(here))!;
}
