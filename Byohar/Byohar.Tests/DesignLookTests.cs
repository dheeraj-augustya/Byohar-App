using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.ShagunBook;
using Byohar.Domain.Entities.Invitations;
using Xunit;

namespace Byohar.Tests;

/// <summary>
/// Writes every starter design as pages to look at or to compare before and after a change to the design files:
/// set BYOHAR_LOOKS to a folder. Print pages read their fonts from a local API.
/// </summary>
public class DesignLookTests
{
    private const string Symbol = "<svg class=\"symbol foil\" viewBox=\"0 0 100 100\"><circle cx=\"50\" cy=\"50\" r=\"40\"/><path d=\"M50 10V90M10 50H90\"/></svg>";

    [Fact]
    public void WriteEveryLook()
    {
        if (Environment.GetEnvironmentVariable("BYOHAR_LOOKS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        foreach (var language in new[] { CardLanguage.English, CardLanguage.Hindi })
        {
            var tag = language == CardLanguage.Hindi ? "hi" : "en";
            foreach (var key in new[] { "royal", "blush", "midnight" })
            {
                var design = new InvitationDesign(PrintCardTests.Starter(key + "/card.html"), PrintCardTests.Starter(key + "/style.css"),
                    PrintCardTests.Starter(key + "/script.js"), "", null);
                var print = PrintCardTests.Starter("print/print.css") + (key == "royal" ? "" : "\n" + PrintCardTests.Starter(key + "/print-theme.css"));
                foreach (var head in new[] { null, new CardHead(Symbol, language == CardLanguage.Hindi ? "॥ श्री गणेशाय नमः ॥" : "With the blessings of Lord Ganesha", Symbol.Replace(" foil", "")) })
                {
                    var model = InvitationModels.Sample(language: language, head: head);
                    var name = $"{key}-{tag}{(head == null ? "" : "-top")}";
                    File.WriteAllText(Path.Combine(folder, $"web-{name}.html"), InvitationDocument.Page(design, model));
                    File.WriteAllText(Path.Combine(folder, $"print-{name}.html"),
                        PrintCardDocument.Page(PrintCardTests.Starter("print/print.html"), print, model, "http://localhost:5012/print-fonts", preview: false));
                }
            }
            foreach (var key in new[] { "book-royal", "book-ivory" })
            {
                var design = new InvitationDesign(PrintCardTests.Starter(key + "/book.html"), PrintCardTests.Starter(key + "/style.css"),
                    PrintCardTests.Starter(key + "/script.js"), "", null);
                File.WriteAllText(Path.Combine(folder, $"{key}-{tag}.html"), ShagunBookDocument.Page(design, ShagunBookBuilder.Sample(language: language)));
            }
        }
    }
}
