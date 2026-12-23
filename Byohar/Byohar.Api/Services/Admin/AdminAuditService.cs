using System.Security.Claims;
using Byohar.Domain.Entities.Admin;
using Byohar.Persistance.Contexts;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Admin;

public record AuditListRequest(string? Search, string? TargetType, Guid? TargetId, DateTime? From, DateTime? To,
    int Page = 1, int PageSize = 30);

public record AuditRow(Guid Id, DateTime OccurredOn, Guid AdminUserId, string AdminEmail, string Action,
    string TargetType, Guid? TargetId, string? TargetName, string? Detail, string? IpAddress);

public record AuditList(List<AuditRow> Items, int Total, int Today, int Last7Days, int Admins);

/// <summary>
/// Records what platform admins do in the admin panel and lists it back.
/// Call <see cref="RecordAsync"/> only after the action succeeded.
/// </summary>
public class AdminAuditService
{
    private readonly ApplicationDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger<AdminAuditService> _log;

    public AdminAuditService(ApplicationDbContext db, IHttpContextAccessor http, ILogger<AdminAuditService> log)
    {
        _db = db;
        _http = http;
        _log = log;
    }

    /// <summary>
    /// Saves one entry. The target's name is looked up here, so callers only pass the id.
    /// A failure to write the log never undoes or fails the admin's action; it is logged instead.
    /// </summary>
    public async Task RecordAsync(string action, string targetType, Guid? targetId, string? detail = null,
        CancellationToken ct = default)
    {
        try
        {
            var user = _http.HttpContext?.User;
            Guid.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId);
            var email = user?.FindFirstValue(ClaimTypes.Email) ?? "unknown";

            _db.AdminAuditLogs.Add(new AdminAuditLog
            {
                Id = Guid.NewGuid(),
                OccurredOn = DateTime.UtcNow,
                AdminUserId = adminId,
                AdminEmail = Trim(email, 256)!,
                Action = Trim(action, 64)!,
                TargetType = Trim(targetType, 32)!,
                TargetId = targetId,
                TargetName = Trim(await NameOfAsync(targetType, targetId, ct), 200),
                Detail = Trim(detail, 500),
                IpAddress = Trim(_http.HttpContext?.Connection.RemoteIpAddress?.ToString(), 64),
            });
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not write admin audit entry {Action} for {TargetType} {TargetId}", action, targetType, targetId);
        }
    }

    private async Task<string?> NameOfAsync(string type, Guid? id, CancellationToken ct)
    {
        if (id is not Guid key) return null;
        return type switch
        {
            "wedding" => await _db.Tenants.AsNoTracking().Where(t => t.Id == key).Select(t => t.Name).FirstOrDefaultAsync(ct),
            "user" => await _db.Users.AsNoTracking().Where(u => u.Id == key)
                .Select(u => (u.FirstName + " " + u.LastName).Trim()).FirstOrDefaultAsync(ct),
            "plan" => await _db.Plans.AsNoTracking().Where(p => p.Id == key).Select(p => p.Name).FirstOrDefaultAsync(ct),
            "design" => await _db.InvitationTemplates.AsNoTracking().Where(t => t.Id == key).Select(t => t.Name).FirstOrDefaultAsync(ct),
            "symbol" => await _db.CardSymbols.AsNoTracking().Where(s => s.Id == key).Select(s => s.NameEn).FirstOrDefaultAsync(ct),
            "request" => await _db.UpgradeRequests.AsNoTracking().Where(r => r.Id == key)
                .Join(_db.Tenants.AsNoTracking(), r => r.TenantId, t => t.Id, (r, t) => t.Name).FirstOrDefaultAsync(ct),
            "print" => await _db.PrintOrders.AsNoTracking().Where(o => o.Id == key).Select(o => o.WeddingName).FirstOrDefaultAsync(ct),
            _ => null,
        };
    }

    private static string? Trim(string? v, int max) =>
        string.IsNullOrWhiteSpace(v) ? null : v.Length <= max ? v.Trim() : v[..max].Trim();

    public async Task<AuditList> ListAsync(AuditListRequest request, CancellationToken ct)
    {
        var q = _db.AdminAuditLogs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.TargetType) && request.TargetType != "all")
            q = q.Where(x => x.TargetType == request.TargetType);
        if (request.TargetId is Guid tid)
            q = q.Where(x => x.TargetId == tid);
        if (request.From is DateTime from)
            q = q.Where(x => x.OccurredOn >= from);
        if (request.To is DateTime to)
            q = q.Where(x => x.OccurredOn < to.Date.AddDays(1));
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim();
            q = q.Where(x => x.AdminEmail.Contains(s) || x.Action.Contains(s)
                             || (x.TargetName != null && x.TargetName.Contains(s))
                             || (x.Detail != null && x.Detail.Contains(s)));
        }

        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 100);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.OccurredOn)
            .Skip((page - 1) * size).Take(size)
            .Select(x => new AuditRow(x.Id, x.OccurredOn, x.AdminUserId, x.AdminEmail, x.Action, x.TargetType,
                x.TargetId, x.TargetName, x.Detail, x.IpAddress))
            .ToListAsync(ct);

        // Counters for the page header, over the whole log (not the filter).
        var now = DateTime.UtcNow;
        var todayStartUtc = now.AddMinutes(330).Date.AddMinutes(-330); // midnight in India
        var all = _db.AdminAuditLogs.AsNoTracking();
        var today = await all.CountAsync(x => x.OccurredOn >= todayStartUtc, ct);
        var week = await all.CountAsync(x => x.OccurredOn >= now.AddDays(-7), ct);
        var admins = await all.Select(x => x.AdminUserId).Distinct().CountAsync(ct);

        return new AuditList(items, total, today, week, admins);
    }
}
