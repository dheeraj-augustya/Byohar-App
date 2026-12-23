using System.Text;
using System.Text.Json;
using Byohar.Api.Services.Guests;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Shagun;
using Byohar.Application.Features.ShagunBook;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Byohar.Tests;

public class RegressionTests
{
    [Theory]
    [InlineData("09876543210", "919876543210")]
    [InlineData("+91 98765 43210", "919876543210")]
    [InlineData("+6581234567", "6581234567")]
    [InlineData("+3545551234", "3545551234")]
    [InlineData("+14155552671", "14155552671")]
    [InlineData("123", null)]
    public void ImportedNumbersKeepTheirCountry(string input, string? expected)
    {
        var mobile = GuestImportService.NormalizeMobile(input);
        Assert.Equal(expected, WhatsAppNumber.Normalize(mobile));
        Assert.Equal(expected == null ? null : $"https://wa.me/{expected}?text=Hi", WhatsAppNumber.ChatLink(mobile, "Hi"));
    }

    [Theory]
    [InlineData("2", 2)]
    [InlineData("2.0", 2)]
    [InlineData("2.9", 0)]
    [InlineData("50.9", 0)]
    [InlineData("", 1)]
    public void ImportPreservesWholeFamilySizes(string value, int expected)
    {
        var result = GuestImportService.ToRows(["Name", "People"], [new[] { "Ada", value }]);
        Assert.Equal(expected, Assert.Single(result.Data.rows).People);
    }

    [Theory]
    [InlineData("Name,People\n\"A,2\nBob,3", false)]
    [InlineData("Name,People\n\"A,B\",2", true)]
    [InlineData("", false)]
    [InlineData("Name,People", false)]
    [InlineData("Name;People\nBob;2", true)]
    public void CsvValidation(string csv, bool accepted)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        Assert.Equal(accepted, GuestImportService.Read(stream, "test.csv").Succeeded);
    }

    [Fact]
    public void BlankRowsPreserveSourceNumbers()
    {
        using var stream = new MemoryStream("Name,People\nAda,2\n\nBob,3"u8.ToArray());
        var csv = GuestImportService.Read(stream, "test.csv").Data;
        var rows = GuestImportService.ToRows(csv.headers, csv.rows).Data.rows;
        Assert.Equal(2, rows.Count);
        Assert.Equal(4, rows[1].Line);
        Assert.False(GuestImportService.ToRows(["City"], [new[] { "Delhi" }]).Succeeded);
    }

    [Theory]
    [InlineData("-1", false)]
    [InlineData("0", false)]
    [InlineData("0.004", false)]
    [InlineData("0.005", false)]
    [InlineData("0.01", true)]
    [InlineData("100000001", false)]
    public void CashRequiresPositiveStorableValueOrGift(string amount, bool valid)
    {
        var request = new ShagunRequest
        {
            GuestId = Guid.NewGuid(),
            CashAmount = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)
        };
        Assert.Equal(valid, ShagunRules.Validate(request) == null);
        request.CashAmount = 0;
        request.Gifts = "Flowers";
        Assert.Null(ShagunRules.Validate(request));
    }

    [Theory]
    [InlineData("{{#events}}{{/other}}")]
    [InlineData("{{missing}}")]
    [InlineData("{{name}")]
    [InlineData("{{#events}}")]
    [InlineData("{{#events}}{{typo}}{{/events}}")]
    [InlineData("{{first name}}")]
    public void InvalidTemplatesAreRejected(string template)
    {
        var model = JsonSerializer.SerializeToElement(new { name = "Ada", events = Array.Empty<string>() });
        Assert.NotEmpty(Placeholders.Validate(template, model));
    }

    [Fact]
    public void ValidTemplatesAndCurrencyStillRender()
    {
        var model = JsonSerializer.SerializeToElement(new { name = "A&B", events = new[] { "A", "B" } });
        Assert.Equal("AB", Placeholders.Render("{{#events}}{{.}}{{/events}}", model, false));
        Assert.Equal("A&amp;B", Placeholders.Render("{{name}}", model, true));
        Assert.Equal("₹1,01,000.50", ShagunBookBuilder.Rupees(101000.50m));
        Assert.Equal("One Lakh Rupees Only", ShagunBookBuilder.RupeesInWords(100000m));
    }

    [Fact]
    public void SqlServerModelMatchesMigrations()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=ModelOnly;Integrated Security=true").Options;
        using var db = new ApplicationDbContext(options, null!, null!, null!, null!);
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
