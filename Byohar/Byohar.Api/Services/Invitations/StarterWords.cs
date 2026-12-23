using Byohar.Application.Features.Invitations;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Invitations;

/// <summary>Gives the Hindi converter the admin's word list at start-up.</summary>
public static class StarterWords
{
    public static async Task LoadAsync(IServiceProvider services, ILogger log)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (!await db.Database.CanConnectAsync() || (await db.Database.GetPendingMigrationsAsync()).Any()) return;
            await WordListHandler.RefreshAsync(db.HindiWords, CancellationToken.None);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "The Hindi word list could not be loaded; the built-in words are used");
        }
    }
}
