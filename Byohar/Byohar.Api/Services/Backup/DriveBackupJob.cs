using Byohar.Api.Services.Features;
using Byohar.Application.Features.Notifications;
using Byohar.Domain.Entities.Backup;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Backup;

/// <summary>
/// Runs Google Drive backups: the ones owners asked for (within a minute), and the nightly one for
/// every connected wedding between 1 and 5 am India time. Weddings that are paused, have Drive
/// backup switched off, or need to reconnect are skipped.
/// </summary>
public class DriveBackupJob : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DriveBackupJob> _log;
    private readonly Dictionary<Guid, DateTime> _retryAfter = new();

    public DriveBackupJob(IServiceScopeFactory scopes, ILogger<DriveBackupJob> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Give the app a moment to start (and the database to finish migrating) first.
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken).ContinueWith(_ => { });
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunDueAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Drive backup job failed");
            }
            try
            {
                await Task.Delay(Every, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
        }
    }

    private async Task RunDueAsync(CancellationToken ct)
    {
        List<Guid> due;
        using (var scope = _scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var nightly = WeddingClock.Now.Hour is >= 1 and < 5;
            var now = DateTime.UtcNow;
            var dayAgo = now.AddHours(-20);
            foreach (var id in _retryAfter.Where(x => x.Value <= now).Select(x => x.Key).ToList())
                _retryAfter.Remove(id);
            var coolingDown = _retryAfter.Keys.ToArray();
            var blocked = WeddingFeatureService.BlockedWeddings(db, WeddingFeatures.DriveBackup);
            due = await db.DriveConnections.AsNoTracking()
                .Where(c => !blocked.Contains(c.TenantId)
                            && db.Tenants.Any(t => t.Id == c.TenantId && !t.IsSuspended)
                            && (c.BackupRequested
                                || (nightly && !coolingDown.Contains(c.TenantId) && c.AutoBackup && c.LastBackupStatus != BackupStatus.NeedsReconnect
                                    && (c.LastBackupOn == null || c.LastBackupOn < dayAgo))))
                .OrderByDescending(c => c.BackupRequested)
                .Select(c => c.TenantId)
                .Take(20)
                .ToListAsync(ct);
        }

        // One wedding at a time, each in its own scope, so one failure can't affect another.
        foreach (var tenantId in due)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<DriveBackupService>().RunAsync(tenantId, ct);
                _retryAfter[tenantId] = DateTime.UtcNow.AddMinutes(10);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _retryAfter[tenantId] = DateTime.UtcNow.AddMinutes(10);
                _log.LogError(ex, "Backup failed for wedding {TenantId}", tenantId);
            }
        }
    }
}
