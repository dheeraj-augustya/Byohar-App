using System.Text.Json;
using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Shagun;
using Byohar.Application.Features.ShagunBook;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.Shagun;
using Xunit;

namespace Byohar.Tests;

/// <summary>Shagun given by families, in Hindi and English.</summary>
public class ShagunFamilyTests
{
    private static readonly DateTime Day = new(2027, 2, 10, 6, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Madan = Guid.NewGuid();

    private static BookSource Gave(Guid family, string name, decimal cash, int hour, string? giver = null) =>
        new(name, null, null, null, "Haldi", cash, null, null, Day.AddHours(hour))
        {
            Family = family, Giver = giver, GiverRelation = giver == null ? null : MemberRelation.Son,
        };

    private static ShagunBookModel Book(CardLanguage language, params BookSource[] sources) =>
        ShagunBookBuilder.Build("A & B", sources, [new BookCeremonySource("Haldi", Day, null, "हल्दी")], Day, language: language);

    [Fact]
    public void WordListExamplesAreConverted()
    {
        Assert.All(Hinglish.Data.Tests, t => Assert.Equal(t[1], Hinglish.ToHindi(t[0])));
        Assert.All(Hinglish.Data.LatinTests, t => Assert.Equal(t[1], Hinglish.ToLatin(t[0])));
    }

    [Fact]
    public void AFamilyIsOneGroupHoweverLateItsMembersGive()
    {
        var book = Book(CardLanguage.English, Gave(Madan, "Madan", 5100, 0), Gave(Guid.NewGuid(), "Suresh", 1100, 1),
            Gave(Madan, "Madan", 2100, 9, "Ramesh"));
        var rows = book.LedgerPages.Single().Rows;
        Assert.Equal(["1", "1.1", "1.2", "2"], rows.Select(r => r.No));
        Assert.Equal(["Madan", "Madan", "Ramesh", "Suresh"], rows.Select(r => r.Name));
        Assert.Equal("₹7,200", rows[0].FamilyTotalText);
        Assert.Null(rows[0].CashText); // or the column would count the family twice
        Assert.Equal("son", rows[2].Detail);
        Assert.Equal(2, book.Totals.Families);
        Assert.Equal(3, book.Totals.Entries);
        Assert.Equal("₹8,300", book.LedgerPages[0].PageTotalText);
        Assert.Equal("₹7,200", book.Top[0].CashText);
    }

    [Fact]
    public void AMemberWhoGaveAloneIsNamedBesideTheMainGuest()
    {
        Assert.Equal("by Ramesh (son)", Book(CardLanguage.English, Gave(Madan, "Madan", 500, 0, "Ramesh")).LedgerPages[0].Rows.Single().Detail);
        var hindi = Book(CardLanguage.Hindi, Gave(Madan, "Madan", 500, 0, "Ramesh")).LedgerPages[0].Rows.Single();
        Assert.Equal("मदन", hindi.Name);
        Assert.Equal("रमेश (बेटा) द्वारा", hindi.Detail);
        Assert.Equal("हल्दी", hindi.Ceremony);
    }

    [Fact]
    public void PagesHoldAllRowsAndNoHeadingEndsAPage()
    {
        var sources = Enumerable.Range(0, 17).Select(i => Gave(Guid.NewGuid(), $"Guest {i}", 100, i)).ToList();
        sources.AddRange(Enumerable.Range(0, 30).Select(i => Gave(Madan, "Madan", 10, 20 + i)));
        var book = Book(CardLanguage.English, [.. sources]);
        Assert.All(book.LedgerPages, p => Assert.InRange(p.Rows.Count, 1, ShagunBookBuilder.RowsPerPage));
        Assert.All(book.LedgerPages, p => Assert.False(p.Rows[^1].IsFamily));
        Assert.Equal(47, book.LedgerPages.Sum(p => p.Entries.Count));
        Assert.Equal(book.Totals.CashText, book.LedgerPages[^1].CarriedForwardText);
    }

    [Theory]
    [InlineData(0, "शून्य रुपये मात्र")]
    [InlineData(1, "एक रुपया मात्र")]
    [InlineData(451151, "चार लाख इक्यावन हज़ार एक सौ इक्यावन रुपये मात्र")]
    [InlineData(1230000000, "एक सौ तेईस करोड़ रुपये मात्र")]
    public void AmountsAreWrittenInHindi(int amount, string words) =>
        Assert.Equal(words, ShagunBookBuilder.RupeesInWords(amount, CardLanguage.Hindi));

    [Fact]
    public void HindiHasAWordForEveryNumberBelowAHundred()
    {
        var all = Enumerable.Range(0, 100).Select(n => ShagunBookBuilder.RupeesInWords(n, CardLanguage.Hindi)).ToList();
        Assert.Equal(100, all.Distinct().Count());
        Assert.StartsWith("निन्यानवे", all[99]);
        Assert.StartsWith("पचास", all[50]);
    }

    [Theory]
    [InlineData("book-royal")]
    [InlineData("book-ivory")]
    public void StarterBooksAreFullyInTheChosenLanguage(string key)
    {
        var html = File.ReadAllText(Path.Combine(Root(), "Byohar.Api", "Invitations", "Starters", key, "book.html"));
        foreach (var language in new[] { CardLanguage.English, CardLanguage.Hindi })
        {
            var book = ShagunBookBuilder.Sample(language: language);
            Assert.Empty(Placeholders.Validate(html, book.ToJson()));
        }
        var hindi = Placeholders.Render(html, ShagunBookBuilder.Sample(language: CardLanguage.Hindi).ToJson(), htmlEncode: true);
        var seen = System.Text.RegularExpressions.Regex.Replace(hindi, "<!--.*?-->|<[^>]+>", " ", System.Text.RegularExpressions.RegexOptions.Singleline);
        // Only the venues keep the owner's English (they are proper names).
        seen = seen.Replace("Shubh Vatika, Jaipur", "").Replace("The Leela Palace, Jaipur", "").Replace("Rambagh Palace, Jaipur", "")
            .Replace("&amp;", "").Replace("&#39;", "").Replace(" II", "").Replace(" I ", "");
        Assert.DoesNotMatch("[A-Za-z]{2,}", seen);
    }

    [Fact]
    public void GiftsAreCheckedAndWrittenAsOneLine()
    {
        ShagunRequest With(params ShagunGiftLine[] gifts) => new() { GuestId = Madan, GiftItems = [.. gifts] };
        var glass = new ShagunGiftLine { Name = "Silver glass", Quantity = 2 };
        Assert.Null(ShagunRules.Validate(With(glass)));
        Assert.Equal("Silver glass × 2", ShagunRules.Line([glass], false));
        Assert.Equal("चाँदी का गिलास × 2", ShagunRules.Line([glass], true));
        Assert.NotNull(ShagunRules.Validate(With()));
        Assert.NotNull(ShagunRules.Validate(With(new ShagunGiftLine { Name = " " })));
        Assert.NotNull(ShagunRules.Validate(With(new ShagunGiftLine { Name = "Saree", Quantity = 0 })));
    }

    [Fact]
    public void StarterGiftsNameKnownCeremonies()
    {
        var known = CardTexts.BuiltIn.Select(l => l.Key).ToHashSet();
        Assert.All(GiftList.Starters, g => Assert.All(g.Ceremonies!.Split(','), c => Assert.Contains(c, known)));
        Assert.Equal(["fnMehndi", "fnSangeet"], FunctionNames.Keys("Mehndi & Sangeet", CardTexts.Default));
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetDirectoryName(Path.GetDirectoryName(here))!;
}
