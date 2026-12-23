using System.Reflection;
using System.Text.RegularExpressions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.PrintOrders;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.Tenant;
using Xunit;

namespace Byohar.Tests;

/// <summary>The family's choice for the top of the card, on the web card and on printed cards.</summary>
public class CardTopTests
{
    private const string Ganesh = "॥ श्री गणेशाय नमः ॥";
    private static readonly CardSymbol Symbol = new()
    {
        Id = Guid.NewGuid(), Svg = "<svg class=\"symbol foil\" viewBox=\"0 0 9 9\"></svg>", BlessingHi = "॥ राधे राधे ॥", BlessingEn = "<b>Radhe</b>",
    };

    public static TheoryData<string> Designs => ["royal", "blush", "midnight"];

    private static string Starter(string file)
    {
        var assembly = Assembly.Load("Byohar.Api");
        using var reader = new StreamReader(assembly.GetManifestResourceStream(
            assembly.GetManifestResourceNames().Single(n => n.Replace('\\', '/') == "starters/" + file))!);
        return reader.ReadToEnd();
    }

    /// <summary>The page up to the "Download card" parts, which are the same everywhere.</summary>
    private static string Page(string design, CardHead? head, CardLanguage language = CardLanguage.English, string? seal = null) =>
        InvitationDocument.Page(new InvitationDesign(Starter(design + "/card.html"), "", "", "", null),
            InvitationModels.Sample(language: language, head: head, sealText: seal)).Split("<script>")[0];

    [Theory, MemberData(nameof(Designs))]
    public void AnOldWeddingsCardStaysAsItWas(string design)
    {
        var page = Page(design, null, CardLanguage.Hindi);
        Assert.Contains("<html lang=\"hi\">", page); // no data-top, so no new letters either
        Assert.DoesNotContain("symbol", page);
        Assert.Equal(design == "royal", page.Contains($"<p class=\"blessing\">{Ganesh}</p>"));
        Assert.Equal(design == "royal", page.Contains(Ganesh));
    }

    [Theory, MemberData(nameof(Designs))]
    public void EveryDesignShowsTheSymbolAboveItsLine(string design)
    {
        var page = Page(design, CardHead.Of(Symbol, CardLanguage.English));
        // Without "foil": shining text styles would make the drawing invisible. Typed text stays escaped.
        Assert.Matches("(?s)<svg class=\"symbol\" viewBox=\"0 0 9 9\"></svg>\\s*<p class=\"blessing\">&lt;b&gt;Radhe&lt;/b&gt;</p>", page);
        Assert.Contains("data-top", page);
        Assert.Contains("width:130px;", page);
        Assert.Contains("max-height:112px", page);
        Assert.True(page.IndexOf("class=\"symbol\"", StringComparison.Ordinal) < page.IndexOf("class=\"names", StringComparison.Ordinal));
        Assert.Contains("॥ राधे राधे ॥", Page(design, CardHead.Of(Symbol, CardLanguage.Hindi), CardLanguage.Hindi));

        var line = Page(design, new CardHead(null, Ganesh));
        Assert.Contains($"<p class=\"blessing\">{Ganesh}</p>", line);
        Assert.DoesNotContain("class=\"symbol", line);
        var nothing = Page(design, CardHead.Nothing);
        Assert.DoesNotContain("class=\"blessing", nothing);
        Assert.DoesNotContain("class=\"symbol", nothing);
    }

    [Fact]
    public void AColourPictureIsPutIntoTheWebPageSmall()
    {
        var head = CardHead.Of(new CardSymbol { PrintImage = [1, 2, 3], WebImage = [4, 5, 6] }, CardLanguage.English);
        Assert.Contains("base64,BAUG", head.WebSymbol);
        Assert.Contains("base64,AQID", head.Symbol);
    }

    [Fact]
    public void TheSealIsChangedOnlyOnAWeddingWithoutSymbol()
    {
        static string Seal(string page) => Regex.Replace(Regex.Match(page, "(?s)class=\"seal-text\">(.*?)</span>").Groups[1].Value, "<br>", " ");
        Assert.Equal("शुभ विवाह", Seal(Page("royal", null, seal: "मंगल")));
        Assert.Equal("शुभ विवाह", Seal(Page("royal", CardHead.Of(Symbol, CardLanguage.Hindi), seal: "मंगल")));
        Assert.Equal("शुभ विवाह", Seal(Page("royal", CardHead.Nothing)));
        Assert.Equal("&lt;i&gt; A", Seal(Page("royal", CardHead.Nothing, seal: " <i>  A ")).Replace("&#32;", " "));

        var haldi = new Byohar.Domain.Entities.Events.Event { Id = Guid.NewGuid(), Title = "Haldi", Date = new DateTime(2027, 2, 10) };
        // Whatever its place in the list, a preview shows the wedding, so the owner sees their own seal words.
        var preview = InvitationModels.Sample("A & B", [haldi, new Event { Title = "Mehendi", Date = haldi.Date }, new Event { Title = "Sangeet", Date = haldi.Date },
            new Event { Title = "Wedding", Date = haldi.Date.AddDays(1) }], head: CardHead.Nothing, sealText: "मंगल");
        Assert.Equal("मंगल", preview.SealText);

        var other = InvitationModels.Sample("A & B", [haldi], head: CardHead.Nothing, sealText: "मंगल");
        Assert.Null(other.SealText);
        Assert.Equal("शुभ निमंत्रण", Seal(InvitationDocument.Page(new InvitationDesign(Starter("royal/card.html"), "", "", "", null), other)));
    }

    [Fact]
    public void ANewWeddingStartsWithTheDesignsDefaultAndAnOldOneIsLeftAlone()
    {
        var design = new InvitationTemplate { DefaultTop = CardTop.Symbol, DefaultSymbolId = Symbol.Id };
        var wedding = new Tenant();
        Assert.Equal(CardTopChoice.Of(wedding), CardTopChoice.Of(wedding).On(design)); // before symbols: never changed by a design

        CardTopChoice.DefaultOf(design).ApplyTo(wedding);
        Assert.Equal((CardTop.Symbol, Symbol.Id, false), (wedding.CardTop, wedding.CardSymbolId, wedding.CardTopByFamily));
        // Not chosen by the family yet: it follows the next design.
        Assert.Equal(CardTop.Line, CardTopChoice.Of(wedding).On(new InvitationTemplate()).Top);
        Assert.Equal(CardTop.Line, CardTopChoice.DefaultOf(null).Top);
    }

    [Fact]
    public void AFamilysOwnChoiceMovesToEveryDesignThatAllowsIt()
    {
        var own = new CardTopChoice(CardTop.Symbol, Symbol.Id, null, "", true);
        Assert.Equal(own, own.On(new InvitationTemplate()));
        Assert.Equal(own, own.On(new InvitationTemplate { AllowedSymbolIds = [Symbol.Id] }));
        Assert.Equal(CardTop.Nothing, own.On(new InvitationTemplate { AllowedSymbolIds = [], DefaultTop = CardTop.Nothing }).Top);
        var nothing = own with { Top = CardTop.Nothing, SymbolId = null };
        Assert.Equal(nothing, nothing.On(new InvitationTemplate { AllowedSymbolIds = [], DefaultTop = CardTop.Line }));
    }

    [Fact]
    public void ThePrintedCardHasItsOwnTop()
    {
        var wedding = new Tenant { Name = "Aarav & Ananya", CardTop = CardTop.Symbol, CardSymbolId = Symbol.Id };
        var filled = PrintCardDetails.From(wedding, [], CardLanguage.Hindi, CardTexts.Default, head: CardHead.Of(Symbol, CardLanguage.Hindi));
        Assert.Equal((CardTop.Symbol, Symbol.Id, "॥ राधे राधे ॥"), (filled.Top, filled.SymbolId, filled.Line));

        // An old wedding's printed card keeps the line it always had.
        var old = PrintCardDetails.From(new Tenant { Name = "A & B" }, [], CardLanguage.English, CardTexts.Default);
        Assert.Equal((CardTop.Line, null, Ganesh), (old.Top, old.SymbolId, old.Line));

        filled.Line = new string('क', 61);
        Assert.Contains(CardTopChoice.LineTooLong, filled.Problems(new DateOnly(2026, 1, 1)));
        filled.Top = CardTop.Nothing;
        filled.Tidy();
        Assert.Equal((null, null), (filled.SymbolId, filled.Line));
        Assert.Null(filled.ToModel(CardLanguage.Hindi, CardTexts.Default).Blessing);
        Assert.Equal(Ganesh, new PrintCardDetails().ToModel(CardLanguage.Hindi, CardTexts.Default).Blessing); // sent by an older app
    }
}
