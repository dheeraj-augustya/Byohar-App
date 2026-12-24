using System.Net;
using System.Text;
using System.Text.Json;
using Byohar.Api.Services.Addresses;
using Byohar.Api.Services.HelpDesk;
using Byohar.Api.Services.PrintOrders;
using Byohar.Persistance.Contexts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Byohar.Tests;

/// <summary>The Help Desk page's settings and the address search that uses its key. Google is played by <see cref="Google"/>.</summary>
public class HelpDeskTests(BookDb fixture) : IClassFixture<BookDb>
{
    private const string Key = "AIzaTESTTESTTESTTESTTESTTESTTESTTEST123";

    private sealed class Google(Func<HttpRequestMessage, string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<(string Url, string Body)> Asked { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            Asked.Add((request.RequestUri!.ToString(), body));
            Assert.Equal(Key, request.Headers.GetValues("X-Goog-Api-Key").Single());
            Assert.DoesNotContain(Key, request.RequestUri.ToString());
            var (status, text) = answer(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private readonly AddressSearchHealth _health = new();

    private async Task<T> Desk<T>(Func<HelpDeskService, Task<T>> action, bool serverKey = false)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var config = new ConfigurationBuilder().AddInMemoryCollection(serverKey ? [new("GoogleMaps:ApiKey", Key)] : []).Build();
        return await action(new HelpDeskService(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
            scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>(), config, _health));
    }

    private Task<T> Search<T>(Google google, Func<AddressSearch, Task<T>> action) =>
        Desk(desk => action(new AddressSearch(new HttpClient(google), desk, _health, NullLogger<AddressSearch>.Instance)), serverKey: true);

    private static JsonElement Place(params (string Name, string Type)[] parts) => JsonSerializer.SerializeToElement(new
    {
        addressComponents = parts.Select(p => new { longText = p.Name, shortText = p.Name, types = new[] { p.Type } }),
    });

    [Fact]
    public void EveryPartOfAnAddressIsWrittenOnce()
    {
        var village = AddressSearch.Parts(Place(("Shankargarh", "locality"), ("Prayagraj", "administrative_area_level_3"),
            ("Uttar Pradesh", "administrative_area_level_1"), ("India", "country"), ("212108", "postal_code")), "Shankargarh");
        Assert.Equal(new FoundAddress("", "Shankargarh, Prayagraj", "Uttar Pradesh", "212108"), village);

        var shop = AddressSearch.Parts(Place(("12", "street_number"), ("MG Road", "route"), ("Sector 18", "sublocality_level_1"), ("Noida", "locality"),
            ("Uttar Pradesh", "administrative_area_level_1"), ("201301", "postal_code")), "Sharma Sweets");
        Assert.Equal("Sharma Sweets, 12, MG Road, Sector 18", shop.Area);
        // The tapped line is the street itself.
        Assert.Equal("MG Road", AddressSearch.Parts(Place(("MG Road", "route"), ("Noida", "locality")), "MG Road").Area);
        // No PIN from Google: left for the customer, never guessed.
        Assert.Equal(new FoundAddress("", "", "", ""), AddressSearch.Parts(Place(("India", "country")), ""));
        Assert.Equal("Jammu and Kashmir", IndianStates.Find("jammu & kashmir"));
        Assert.Equal(36, IndianStates.All.Distinct().Count());
    }

    [Fact]
    public async Task SearchThenPickSharesOneSession()
    {
        var google = new Google((r, _) => (HttpStatusCode.OK, r.Method == HttpMethod.Post
            ? """{"suggestions":[{"placePrediction":{"placeId":"ChIJabcdefghij","structuredFormat":{"mainText":{"text":"MG Road"},"secondaryText":{"text":"Noida, Uttar Pradesh"}}}},{"queryPrediction":{}}]}"""
            : Place(("MG Road", "route"), ("Noida", "locality"), ("Uttar Pradesh", "administrative_area_level_1"), ("201301", "postal_code")).GetRawText()));
        var session = Guid.NewGuid();
        var found = await Search(google, s => s.SearchAsync(new("mg road", session), default));
        Assert.Equal(new AddressSuggestion("ChIJabcdefghij", "MG Road", "Noida, Uttar Pradesh"), Assert.Single(found.Data));
        var picked = await Search(google, s => s.PickAsync(new("ChIJabcdefghij", "MG Road", session), default));
        Assert.Equal(new FoundAddress("MG Road", "Noida", "Uttar Pradesh", "201301"), picked.Data);
        Assert.Contains(session.ToString(), google.Asked[0].Body);
        Assert.Contains(session.ToString(), google.Asked[1].Url);

        // Too short, or not an id from the list: Google isn't asked.
        Assert.Empty((await Search(google, s => s.SearchAsync(new("mg", session), default))).Data);
        Assert.False((await Search(google, s => s.PickAsync(new("../../v1/other?x=1", null, session), default))).Succeeded);
        Assert.Equal(2, google.Asked.Count);
    }

    [Fact]
    public async Task APinGivesItsCityAndState()
    {
        var google = new Google((r, _) => (HttpStatusCode.OK, r.Method == HttpMethod.Post
            ? """{"suggestions":[{"placePrediction":{"placeId":"ChIJabcdefghij","structuredFormat":{"mainText":{"text":"212108"},"secondaryText":{"text":"Uttar Pradesh"}}}}]}"""
            : Place(("212108", "postal_code"), ("Prayagraj", "administrative_area_level_3"), ("Uttar Pradesh", "administrative_area_level_1")).GetRawText()));
        Assert.Equal(new FoundAddress("", "Prayagraj", "Uttar Pradesh", "212108"), (await Search(google, s => s.PinAsync(new("212 108"), default))).Data);
        // Google offered another PIN than the one typed: nothing is filled in.
        Assert.Equal(new FoundAddress("", "", "", "212109"), (await Search(google, s => s.PinAsync(new("212109"), default))).Data);
        Assert.False((await Search(google, s => s.PinAsync(new("012345"), default))).Succeeded);
    }

    [Fact]
    public async Task ARefusedKeyHidesTheSearchAndTellsTheAdminWhy()
    {
        var google = new Google((_, _) => (HttpStatusCode.Forbidden, """{"error":{"message":"Billing is off."}}"""));
        Assert.True(await Search(google, s => s.ReadyAsync(default)));
        Assert.Equal(AddressSearch.Down, (await Search(google, s => s.SearchAsync(new("mg road", Guid.NewGuid()), default))).Messages[0]);
        Assert.False(await Search(google, s => s.ReadyAsync(default)));
        await Search(google, s => s.SearchAsync(new("mg road", Guid.NewGuid()), default));
        Assert.Single(google.Asked); // not asked again for a while
        Assert.StartsWith("Google refused: Billing is off. In Google Cloud", await Search(google, s => s.ProblemAsync(default)));

        // One odd request doesn't switch the search off for everyone.
        _health.Clear();
        var odd = new Google((_, _) => (HttpStatusCode.BadRequest, """{"error":{"message":"Bad place."}}"""));
        await Search(odd, s => s.PickAsync(new("ChIJabcdefghij", null, Guid.NewGuid()), default));
        Assert.True(await Search(odd, s => s.ReadyAsync(default)));
    }

    [Fact]
    public async Task KeysAreEncryptedAndNeverShown()
    {
        string App(string project, string package = HelpDeskService.AppPackage) => $$$"""
            {"project_info":{"project_id":"{{{project}}}","project_number":"12345"},"client":[{"client_info":{"mobilesdk_app_id":"1:12345:android:ab",
            "android_client_info":{"package_name":"{{{package}}}"}},"api_key":[{"current_key":"public-key"}]}]}
            """;
        const string account = """{"type":"service_account","project_id":"shagun-1","client_email":"push@shagun-1.test","private_key":"-----BEGIN PRIVATE KEY-----VERYSECRET"}""";

        Assert.False((await Desk(d => d.SaveMapsKeyAsync(new("not a key"), "a", default))).Succeeded);
        Assert.False((await Desk(d => d.SaveFirebaseAsync(new(App("shagun-1", "com.other"), account), "a", default))).Succeeded);
        Assert.False((await Desk(d => d.SaveFirebaseAsync(new(account, account), "a", default))).Succeeded);
        Assert.False((await Desk(d => d.SaveFirebaseAsync(new(App("shagun-1"), "[]"), "a", default))).Succeeded);
        Assert.Contains("two different projects", (await Desk(d => d.SaveFirebaseAsync(new(App("shagun-2"), account), "a", default))).Messages[0]);
        Assert.True((await Desk(d => d.SaveFirebaseAsync(new(App("shagun-1"), account), "a", default))).Succeeded);
        var shown = (await Desk(d => d.SaveMapsKeyAsync(new($" {Key} "), "a", default))).Data;

        Assert.Equal(("T123", false, "shagun-1", "push@shagun-1.test"), (shown.MapsKeyEnd, shown.MapsKeyFromServer, shown.FirebaseProjectId, shown.FirebaseAccountEmail));
        var answer = JsonSerializer.Serialize(shown);
        Assert.DoesNotContain(Key, answer);
        Assert.DoesNotContain("SECRET", answer, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Key, await Desk(d => d.MapsKeyAsync(default)));
        Assert.Equal(("shagun-1", account), await Desk(d => d.FirebaseAsync(default)));
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().HelpDesk.AsNoTracking().SingleAsync();
            Assert.DoesNotContain(Key, row.MapsKeySecret);
            Assert.DoesNotContain("VERYSECRET", row.FirebaseAccountSecret);
        }

        await Desk(d => d.RemoveFirebaseAsync("a", default));
        Assert.Null(await Desk(d => d.FirebaseAsync(default)));
        Assert.True((await Desk(async d => (await d.SaveMapsKeyAsync(new(""), "a", default)).Data, serverKey: true)).MapsKeyFromServer);
    }

    [Fact]
    public async Task TheHelpNumberIsTidied()
    {
        Assert.Equal("9876543210", (await Desk(d => d.SaveContactAsync(new("+91 98765-43210", " 10 am to 7 pm ", null), "a", default))).Data.WhatsAppNumber);
        Assert.Equal(new HelpContact("9876543210", "10 am to 7 pm", null), await Desk(d => d.ContactAsync(default)));
        Assert.False((await Desk(d => d.SaveContactAsync(new("12345", null, null), "a", default))).Succeeded);
        Assert.Null((await Desk(d => d.SaveContactAsync(new("", null, null), "a", default))).Data.WhatsAppNumber);
    }

    [Fact]
    public void AnAddressInPartsOrInOneLine()
    {
        var parts = new PrintDelivery("Asha", "9876543210", null, "201301", " 12-B ", "MG Road , Sector 18", "", "Noida", "uttar pradesh");
        var (tidy, problems) = PrintOrderService.Check(parts);
        Assert.Empty(problems);
        Assert.Equal(("12-B, MG Road, Sector 18, Noida, Uttar Pradesh", "Uttar Pradesh", (string)null), (tidy.Address, tidy.State, tidy.Landmark));
        Assert.Equal(["Enter the house or flat number.", "Choose the state."], PrintOrderService.Check(parts with { House = " ", State = "Texas" }).Problems);
        // An older app.
        Assert.Empty(PrintOrderService.Check(new PrintDelivery("Asha", "9876543210", "12 MG Road, Noida", "201301")).Problems);
        Assert.Equal(["Enter the full delivery address."], PrintOrderService.Check(new PrintDelivery("Asha", "9876543210", "Noida", "201301")).Problems);
    }
}
