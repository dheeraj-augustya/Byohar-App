using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Byohar.Application.Extensions;
using Byohar.Application.Features.Events;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Requests.Events;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Invitations;
using Xunit;

namespace Byohar.Tests;

/// <summary>The web invitation card: its data, the starter designs and what the public page gives away.</summary>
public class InvitationCardTests
{
    public static TheoryData<string> Designs => new() { "royal", "blush", "midnight" };

    [Theory]
    [InlineData("wajidpur , Noida", "wajidpur, Noida")]
    [InlineData("  Asha   Verma ", "Asha Verma")]
    [InlineData("A ,B ;C", "A,B;C")]
    [InlineData("शर्मा  परिवार", "शर्मा परिवार")]
    [InlineData(null, "")]
    public void NamesAndPlacesAreTidied(string? typed, string saved) => Assert.Equal(saved, TextTidy.Line(typed));

    [Theory]
    [InlineData("https://maps.app.goo.gl/AbC123?g_st=iw", "https://maps.app.goo.gl/AbC123?g_st=iw")]
    [InlineData("Grand Palace\nhttps://maps.app.goo.gl/AbC123", "https://maps.app.goo.gl/AbC123")]
    [InlineData("maps.app.goo.gl/AbC123", "https://maps.app.goo.gl/AbC123")]
    [InlineData("http://www.google.co.in/maps/place/Noida", "https://www.google.co.in/maps/place/Noida")]
    [InlineData("https://maps.google.com/?q=28.6,77.3", "https://maps.google.com/?q=28.6,77.3")]
    [InlineData("  ", null)]
    public void GoogleMapsLinksAreAccepted(string typed, string? saved)
    {
        Assert.True(MapLink.TryRead(typed, out var url));
        Assert.Equal(saved, url);
    }

    [Theory]
    [InlineData("https://evil.example/maps")]
    [InlineData("https://google.com@evil.example/maps")]
    [InlineData("https://google.com.evil.example/maps")]
    [InlineData("https://www.google.com/search?q=x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("near the temple")]
    public void OtherLinksAreRefused(string typed) => Assert.False(MapLink.TryRead(typed, out _));

    [Theory]
    [InlineData("Shubh Vivah", true)]
    [InlineData("Wedding", true)]
    [InlineData("Spring Wedding", true)]
    [InlineData("Wedding & Reception", true)]
    [InlineData("शादी", true)]
    [InlineData("Haldi", false)]
    [InlineData("Haldi Ceremony", false)]
    [InlineData("Wedding Reception", false)]
    [InlineData("Pre-Wedding Party", false)]
    [InlineData("Mehndi & Sangeet", false)]
    public void TheSealFollowsTheFunction(string title, bool wedding)
    {
        var html = Page("royal", [Function(title)]);
        Assert.Equal(wedding, html.Contains("शुभ<br>विवाह"));
        Assert.Equal(!wedding, html.Contains("शुभ<br>निमंत्रण"));
    }

    [Fact]
    public void TimeAndMapLinkArePrinted()
    {
        var c = InvitationModels.Ceremony(Function("Haldi", new TimeOnly(19, 0), "https://maps.app.goo.gl/x"));
        Assert.Equal(("7:00 PM", "19:00", "https://maps.app.goo.gl/x"), (c.Time, c.StartTime, c.MapUrl));
        var plain = InvitationModels.Ceremony(Function("Haldi"));
        Assert.Null(plain.Time);
        Assert.StartsWith("https://www.google.com/maps/search/", plain.MapUrl);
    }

    [Theory, MemberData(nameof(Designs))]
    public void EveryDesignShowsTheNewFieldsAndTheirFallbacks(string design)
    {
        var full = Page(design, [Function("Haldi", new TimeOnly(19, 0)), Function("Wedding")], "Verma Parivar", "98765 43210");
        Assert.Contains("7:00 PM", full);
        Assert.Contains("Verma Parivar", full);
        Assert.Contains("For any help: 98765 43210", full);
        Assert.DoesNotContain("The Family", full);

        var empty = Page(design, [Function("Haldi")]);
        Assert.Contains("The Family", empty);
        Assert.DoesNotContain("For any help", empty);
        Assert.DoesNotContain("{{", empty);
    }

    [Theory, MemberData(nameof(Designs))]
    public void TheListIsHiddenForOneFunction(string design)
    {
        const string list = "<section class=\"(schedule|timeline|program)";
        Assert.DoesNotMatch(list, Page(design, [Function("Haldi")]));
        Assert.Matches(list, Page(design, [Function("Haldi"), Function("Wedding"), Function("Reception")]));
    }

    [Fact]
    public void FunctionsOfOneDayAreInTimeOrder()
    {
        var model = Model([Function("Night"), Function("Evening", new TimeOnly(19, 0)), Function("Morning", new TimeOnly(9, 30))]);
        Assert.Equal(["Morning", "Evening", "Night"], model.Events.Select(e => e.Title));
    }

    [Theory, MemberData(nameof(Designs))]
    public void ThePublicPageGivesTheScriptOnlyWhatItUses(string design)
    {
        var html = Page(design, [Function("Haldi", new TimeOnly(19, 0)), Function("Wedding")], "Verma Parivar", "98765 43210");
        var json = JsonDocument.Parse(Regex.Match(html, @"window\.INVITATION = (\{.*\});</script>").Groups[1].Value).RootElement;
        Assert.False(json.TryGetProperty("guest", out _));
        Assert.False(json.TryGetProperty("events", out _));
        Assert.Equal("2027-02-10", json.GetProperty("ceremony").GetProperty("date").GetString());
        foreach (var secret in new[] { "SecretRelation", "Secret Inviter", "relation", "invitedBy", "members" })
            Assert.DoesNotContain(secret, html);
    }

    [Fact]
    public void AScriptGetsTheFieldsItNames()
    {
        var picked = ScriptData.For(InvitationModels.Sample().ToJson(), "const {guest,events}=INVITATION; guest.firstName; events.map(e=>e.title)");
        Assert.Equal("""{"guest":{"firstName":"Sharma"},"events":[{"title":"Haldi"},{"title":"Mehndi \u0026 Sangeet"},{"title":"Shubh Vivah"},{"title":"Reception"}]}""",
            picked.ToJsonString());
        Assert.Equal("{}", ScriptData.For(InvitationModels.Sample().ToJson(), "").ToJsonString());
    }

    [Theory, MemberData(nameof(Designs))]
    public void StarterCodeIsValid(string design) =>
        Assert.Empty(Placeholders.Validate(Starter(design, "card.html"), InvitationModels.Sample().ToJson(), InvitationDocument.Drawings));

    [Theory, MemberData(nameof(Designs))]
    public void AHindiCardHasNoEnglishLine(string design)
    {
        var model = InvitationModels.Sample(language: CardLanguage.Hindi);
        var html = InvitationDocument.Page(new InvitationDesign(Starter(design, "card.html"), "", "", "", null), model);
        Assert.Contains("<html lang=\"hi\">", html);
        // "Save Image" is the name of the iPhone's own menu item; WhatsApp is a name.
        Assert.DoesNotMatch("[A-Za-z]{2}", CardWords.Of(html).Replace("Save Image", "").Replace("WhatsApp", ""));

        var message = InvitationDocument.Message(new InvitationDesign("", "", "", Starter(design, "message.hi.txt"), null), model);
        Assert.DoesNotMatch("[A-Za-z]{2}", Regex.Replace(message, @"https?://\S+", ""));
        Assert.Contains("समय: शाम 7:00 बजे", message);
        Assert.DoesNotContain("{{", message);
        Assert.Empty(Placeholders.Validate(Starter(design, "message.hi.txt"), model.ToJson()));
    }

    /// <summary>The countdown lines are written by scripts, so they must take their words from the card texts.</summary>
    [Theory, MemberData(nameof(Designs))]
    public void ScriptsHaveNoEnglishSentences(string design) =>
        Assert.DoesNotMatch("(?i)to go|tomorrow!|today is|see you|your invitation", Starter(design, "script.js"));

    [Fact]
    public void HindiDatesAndTimes()
    {
        var c = InvitationModels.Ceremony("हल्दी", new DateTime(2027, 2, 6), "", null, new TimeOnly(19, 0), language: CardLanguage.Hindi);
        Assert.Equal(("शनिवार, 6 फ़रवरी 2027", "शाम 7:00 बजे", "समय: शाम 7:00 बजे"), (c.DateText, c.Time, c.TimeText));
        string At(int hour) => CardDates.Time(new TimeOnly(hour, 30), CardLanguage.Hindi);
        Assert.Equal(["रात 3:30 बजे", "सुबह 4:30 बजे", "सुबह 11:30 बजे", "दोपहर 12:30 बजे", "दोपहर 3:30 बजे", "शाम 4:30 बजे", "शाम 7:30 बजे",
            "रात 8:30 बजे", "रात 12:30 बजे"], new[] { 3, 4, 11, 12, 15, 16, 19, 20, 0 }.Select(At));
    }

    [Fact]
    public void WithoutALanguageACardIsInEnglish()
    {
        var html = Page("royal", [Function("Haldi", new TimeOnly(19, 0))]);
        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("we joyfully invite you and your family to grace", html);
        Assert.Contains("<p class=\"time\">Starts at 7:00 PM</p>", html);
        Assert.Contains("Dear Ravi Kumar, you are warmly invited on Wednesday, 10 February 2027.", html);
        Assert.Contains("<span>Download card</span>", html);
    }

    [Fact]
    public void NamesInTextsAreEscapedAndTakenAsTyped()
    {
        var guest = new Guest { FirstName = "<b>{date}", LastName = "{{x}}", TotalMembers = 1 };
        var model = InvitationModels.ForGuest(guest, "A", [Function("Haldi")], new InvitationLinks(), language: CardLanguage.Hindi);
        Assert.Equal("आप", model.Guest.YouText);
        Assert.Equal("आदरणीय <b>{date} {{x}},", model.T["dearest"]);
        Assert.Contains("आदरणीय &lt;b&gt;{date} {{x}},", Placeholders.Render("{{t.dearest}}", model.ToJson(), htmlEncode: true));
    }

    [Theory]
    [InlineData("startsAt", "Starts at {time}", "{time} से", 0)]
    [InlineData("letter", "Please come", "पधारें", 0)]
    [InlineData("daysToGo", "days left", "{n} दिन", 1)]
    [InlineData("today", "Today, {name}", "आज", 1)]
    [InlineData("today", "Today", " ", 1)]
    [InlineData("today", "{{guest.name}}", "आज", 1)]
    [InlineData("ourOwn", "Our own line", "हमारी पंक्ति", 0)]
    [InlineData("Today", "Clashes with today", "आज", 1)]
    [InlineData("two words", "Text", "पाठ", 1)]
    public void CardTextsAreChecked(string key, string english, string hindi, int errors) =>
        Assert.Equal(errors, CardTextAdminHandler.Validate(new CardTextChange { Key = key, English = english, Hindi = hindi }).Count());

    [Fact]
    public void BuiltInTextsAreValid() => Assert.Empty(CardTexts.BuiltIn.SelectMany(b =>
        CardTextAdminHandler.Validate(new CardTextChange { Key = b.Key, English = b.English, Hindi = b.Hindi })));

    [Theory]
    [InlineData("Haldi", "हल्दी")]
    [InlineData(" haldi  ceremony ", "हल्दी")]
    [InlineData("Mehendi", "मेहंदी")]
    [InlineData("Sangeet", "संगीत")]
    [InlineData("Sangeet Night", "संगीत")]
    [InlineData("Tilak", "तिलक")]
    [InlineData("Ring Ceremony", "सगाई")]
    [InlineData("Shubh Vivah", "शुभ विवाह")]
    [InlineData("Wedding", "शुभ विवाह")]
    [InlineData("Wedding Reception", "आशीर्वाद समारोह")]
    [InlineData("Mehndi & Sangeet", "मेहंदी और संगीत")]
    [InlineData("Haldi, Mehndi and Sangeet", "हल्दी, मेहंदी और संगीत")]
    [InlineData("Haldi at Asha's home", null)]
    [InlineData("Haldi & Pool Party", null)]
    [InlineData("जयमाला", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OnlyCommonFunctionNamesGetHindi(string? title, string? hindi) =>
        Assert.Equal(hindi, FunctionNames.Hindi(title, CardTexts.Default));

    [Fact]
    public void AHindiCardUsesTheHindiValuesAndFallsBackToWhatWasTyped()
    {
        var haldi = Function("Haldi", new TimeOnly(19, 0));
        haldi.TitleHi = "हल्दी की रस्म";
        haldi.LocationHi = "वाजिदपुर, नोएडा";
        haldi.DescriptionHi = "पीले कपड़े पहनें";
        haldi.Description = "Wear yellow";
        var other = Function("Pool Party");
        var guest = new Guest { FirstName = "Ravi", LastName = "Kumar", NameHi = "श्री रवि कुमार", EventId = haldi.Id };

        var hindi = InvitationModels.ForGuest(guest, "W", [haldi, other], new InvitationLinks(), language: CardLanguage.Hindi);
        Assert.Equal(("श्री रवि कुमार", "श्री रवि कुमार"), (hindi.Guest.Name, hindi.Guest.FirstName));
        Assert.Equal(("हल्दी की रस्म", "वाजिदपुर, नोएडा", "पीले कपड़े पहनें"),
            (hindi.Ceremony.Title, hindi.Ceremony.Location, hindi.Ceremony.Description));
        // The map is searched for the place as typed, and an unknown name isn't translated.
        Assert.EndsWith(Uri.EscapeDataString("wajidpur, Noida"), hindi.Ceremony.MapUrl);
        Assert.Contains(hindi.Events, e => e is { Title: "Pool Party", Location: "Wajidpur, Noida" });

        var english = InvitationModels.ForGuest(guest, "W", [haldi, other], new InvitationLinks());
        Assert.Equal(("Ravi Kumar", "Haldi", "Wajidpur, Noida", "Wear yellow"),
            (english.Guest.Name, english.Ceremony.Title, english.Ceremony.Location, english.Ceremony.Description));
    }

    [Theory]
    [InlineData("Shubh Vivah", true)]
    [InlineData("Wedding Reception", false)]
    public void TheSealIsTheSameInHindi(string title, bool wedding) =>
        Assert.Equal(wedding, InvitationModels.Ceremony(Function(title), CardLanguage.Hindi).IsWedding);

    [Fact]
    public void AnOlderAppKeepsTheHindiValuesAndEmptyClearsThem()
    {
        var saved = Function("Haldi");
        saved.TitleHi = "हल्दी";
        saved.LocationHi = "नोएडा";
        var request = new EventRequest { Title = "Haldi", LocationHi = "  " };
        request.Tidy();
        request.ApplyHindi(saved);
        Assert.Equal(("हल्दी", null), (saved.TitleHi, saved.LocationHi));
        Assert.Null(request.HindiProblem());
        Assert.NotNull(new EventRequest { TitleHi = new string('ह', 121) }.HindiProblem());
    }

    [Fact]
    public void AWeddingWithoutALanguageIsEnglish() =>
        Assert.Equal(CardLanguage.English, new Byohar.Domain.Entities.Tenant.Tenant().CardLanguage);

    private static Event Function(string title, TimeOnly? time = null, string? map = null) => new()
    {
        Id = Guid.NewGuid(), Title = title, Date = new DateTime(2027, 2, 10), Location = "wajidpur , Noida", StartTime = time, MapUrl = map,
    };

    private static InvitationModel Model(List<Event> events, string? host = null, string? contact = null) =>
        InvitationModels.ForGuest(new Guest
        {
            FirstName = "Ravi", LastName = "Kumar", TotalMembers = 7, Relation = "SecretRelation", EventId = events[0].Id,
            InvitedBy = new Guest { FirstName = "Secret", LastName = "Inviter" },
        }, "Aarav & Ananya", events, new InvitationLinks { Invitation = "https://x.test/i/1", Card = "https://x.test/c/1" }, host, contact);

    private static string Page(string design, List<Event> events, string? host = null, string? contact = null) =>
        InvitationDocument.Page(new InvitationDesign(Starter(design, "card.html"), Starter(design, "style.css"),
            Starter(design, "script.js"), "", null), Model(events, host, contact));

    private static string Starter(string design, string file)
    {
        var assembly = Assembly.Load("Byohar.Api");
        var name = assembly.GetManifestResourceNames().Single(n => n.Replace('\\', '/') == $"starters/{design}/{file}");
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
}
