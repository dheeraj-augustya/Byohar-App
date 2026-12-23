using System.Globalization;
using System.Text;
using Byohar.Api.Services.Billing;
using Byohar.Domain.Entities.Billing;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Gallery;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Notifications;
using Byohar.Domain.Entities.Shagun;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Api.Services.Admin;

// ───────────── Requests / responses ─────────────

public record UserListRequest(string? Search, string? Status, string? Sort, int Page = 1, int PageSize = 25);

public record UserRow(Guid Id, string FullName, string? Email, string? Phone, bool IsActive, bool EmailConfirmed,
    bool LockedOut, bool TwoFactorEnabled, Guid TenantId, string? WeddingName, DateTime? JoinedOn,
    DateTime? LastLoginOn, int Devices, string? PlanName, WeddingStatus? WeddingStatus, bool IsPlatformAdmin);

public record UserList(List<UserRow> Items, int Total, int Active, int Inactive, int Locked);

public record LoginDto(Guid Id, string? DeviceName, string? DeviceType, string? Browser, string? Address, DateTime On);

public record UserDetail(UserRow User, string? UserName, string? Description, string? TimeZone,
    string? ProfilePicture, int AccessFailedCount, DateTimeOffset? LockoutEnd, List<string> Roles,
    WeddingRow? Wedding, List<LoginDto> Logins, List<PaymentDto> Payments);

public record UserStatusRequest(bool Active);

public record PaymentListRequest(string? Search, int? Method, DateTime? From, DateTime? To, int Page = 1, int PageSize = 25);

public record PaymentRow(Guid Id, Guid WeddingId, string WeddingName, string? OwnerName, string? OwnerEmail,
    string PlanName, decimal AmountInr, PaymentMethod Method, string? Reference, string? Note, DateTime PaidOn,
    DateTime StartsOn, DateTime EndsOn, string RecordedBy);

public record PaymentList(List<PaymentRow> Items, int Total, decimal TotalAmount, decimal AverageAmount,
    List<SeriesPoint> ByMethod);

public record RequestRow(Guid Id, Guid WeddingId, string WeddingName, string? OwnerName, string? OwnerEmail,
    string? OwnerPhone, Guid PlanId, string PlanName, decimal PlanPriceInr, string? Note,
    UpgradeRequestStatus Status, DateTime CreatedOn, DateTime? HandledOn);

public record ActivityItem(string Kind, string Title, string? Detail, DateTime On, Guid? WeddingId, Guid? UserId);

public record TableCount(string Name, int Rows);

public record SystemInfo(string Environment, string Database, string Server, DateTime ServerTimeUtc,
    DateTime IndiaTime, string Version, int AdminEmails, bool CanConnect, double DbLatencyMs,
    List<TableCount> Tables, List<PlanDto> Plans, Byohar.Application.Interfaces.Common.CacheHealth Cache);

/// <summary>
/// The platform admin's view of accounts, payments and activity across every wedding.
/// Like <see cref="BillingService"/>, it reads the DbContext directly (no tenant filter) and is
/// only reachable through [PlatformAdmin] endpoints. Owner account data is shown in full; guest
/// names, shagun amounts and photos stay out, as on the existing platform dashboard.
/// </summary>
public class AdminService
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly Byohar.Application.Interfaces.Common.ITenantCache _cache;

    public AdminService(ApplicationDbContext db, IConfiguration config, IWebHostEnvironment env,
        Byohar.Application.Interfaces.Common.ITenantCache cache)
    {
        _db = db;
        _config = config;
        _env = env;
        _cache = cache;
    }

    private static DateTime Now => DateTime.UtcNow;

    private string[] AdminEmails =>
        (_config.GetSection("Platform:AdminEmails").Get<string[]>() ?? [])
        .Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 0).ToArray();

    // ───────────── Users ─────────────

    private class UserQ
    {
        public Guid Id { get; set; }
        public string FullName { get; set; } = "";
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public bool IsActive { get; set; }
        public bool EmailConfirmed { get; set; }
        public DateTimeOffset? LockoutEnd { get; set; }
        public bool TwoFactorEnabled { get; set; }
        public Guid TenantId { get; set; }
        public string? WeddingName { get; set; }
        public DateTime? JoinedOn { get; set; }
        public DateTime? LastLoginOn { get; set; }
        public int Devices { get; set; }
        public string? PlanName { get; set; }
        public bool? PlanIsTrial { get; set; }
        public DateTime? PlanEndsOn { get; set; }
        public bool? Suspended { get; set; }
    }

    private IQueryable<UserQ> UserQuery() =>
        _db.Users.AsNoTracking().Where(u => !u.IsDeleted).Select(u => new
            {
                u,
                Tenant = _db.Tenants.Where(t => t.Id == u.TenantId)
                    .Select(t => new { t.Name, t.CreatedOn, t.PlanId, t.PlanEndsOn, t.IsSuspended })
                    .FirstOrDefault(),
            })
            .Select(x => new UserQ
            {
                Id = x.u.Id,
                FullName = (x.u.FirstName + " " + x.u.LastName).Trim(),
                Email = x.u.Email,
                Phone = x.u.PhoneNumber,
                IsActive = x.u.IsActive,
                EmailConfirmed = x.u.EmailConfirmed,
                LockoutEnd = x.u.LockoutEnd,
                TwoFactorEnabled = x.u.TwoFactorEnabled,
                TenantId = x.u.TenantId,
                WeddingName = x.Tenant != null ? x.Tenant.Name : null,
                JoinedOn = x.Tenant != null ? x.Tenant.CreatedOn : null,
                LastLoginOn = _db.UserLoginDeviceHistories.Where(l => l.UserId == x.u.Id)
                    .Max(l => (DateTime?)l.DateTime),
                Devices = _db.UserLoginDeviceHistories.Count(l => l.UserId == x.u.Id),
                PlanName = x.Tenant != null
                    ? _db.Plans.Where(p => p.Id == x.Tenant.PlanId).Select(p => p.Name).FirstOrDefault()
                    : null,
                PlanIsTrial = x.Tenant != null
                    ? _db.Plans.Where(p => p.Id == x.Tenant.PlanId).Select(p => (bool?)p.IsTrial).FirstOrDefault()
                    : null,
                PlanEndsOn = x.Tenant != null ? x.Tenant.PlanEndsOn : null,
                Suspended = x.Tenant != null ? x.Tenant.IsSuspended : null,
            });

    private UserRow ToRow(UserQ q, string[] admins) => new(
        q.Id, string.IsNullOrWhiteSpace(q.FullName) ? q.Email ?? "—" : q.FullName, q.Email, q.Phone, q.IsActive,
        q.EmailConfirmed, q.LockoutEnd > DateTimeOffset.UtcNow, q.TwoFactorEnabled, q.TenantId, q.WeddingName,
        q.JoinedOn, q.LastLoginOn, q.Devices, q.PlanName,
        q.Suspended == null ? null
        : q.Suspended == true ? WeddingStatus.Suspended
        : q.PlanEndsOn == null || q.PlanEndsOn <= Now ? WeddingStatus.Expired
        : q.PlanIsTrial == true ? WeddingStatus.Trial
        : WeddingStatus.Paid,
        q.Email != null && admins.Contains(q.Email.ToLower()));

    public async Task<UserList> UsersAsync(UserListRequest request, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var all = UserQuery();
        var query = all;
        var search = request.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
            query = query.Where(u => u.FullName.Contains(search)
                                     || (u.Email != null && u.Email.Contains(search))
                                     || (u.Phone != null && u.Phone.Contains(search))
                                     || (u.WeddingName != null && u.WeddingName.Contains(search)));
        query = request.Status?.ToLowerInvariant() switch
        {
            "active" => query.Where(u => u.IsActive),
            "inactive" => query.Where(u => !u.IsActive),
            "locked" => query.Where(u => u.LockoutEnd > now),
            "unverified" => query.Where(u => !u.EmailConfirmed),
            _ => query,
        };
        query = request.Sort?.ToLowerInvariant() switch
        {
            "name" => query.OrderBy(u => u.FullName),
            "lastlogin" => query.OrderByDescending(u => u.LastLoginOn),
            "oldest" => query.OrderBy(u => u.JoinedOn),
            _ => query.OrderByDescending(u => u.JoinedOn),
        };

        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var admins = AdminEmails;

        return new UserList(items.Select(q => ToRow(q, admins)).ToList(), total,
            await all.CountAsync(u => u.IsActive, ct),
            await all.CountAsync(u => !u.IsActive, ct),
            await all.CountAsync(u => u.LockoutEnd > now, ct));
    }

    public async Task<Result<UserDetail>> UserAsync(Guid id, BillingService billing, CancellationToken ct)
    {
        var q = await UserQuery().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (q == null) return Result<UserDetail>.Fail("User not found.");
        var user = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == id, ct);

        var roles = await _db.UserRoles.AsNoTracking().Where(r => r.UserId == id)
            .Join(_db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name!)
            .ToListAsync(ct);
        var logins = await _db.UserLoginDeviceHistories.AsNoTracking()
            .Where(l => l.UserId == id)
            .OrderByDescending(l => l.DateTime)
            .Take(50)
            .Select(l => new LoginDto(l.Id, l.DeviceName, l.DeviceType, l.Browser, l.Address, l.DateTime))
            .ToListAsync(ct);
        var wedding = await billing.WeddingAsync(q.TenantId, ct);
        var payments = wedding.Succeeded ? wedding.Data.Payments : [];

        return Result<UserDetail>.Success(new UserDetail(
            ToRow(q, AdminEmails), user.UserName, user.Description, user.TimeZone, user.ProfilePictureDataUrl,
            user.AccessFailedCount, user.LockoutEnd, roles,
            wedding.Succeeded ? wedding.Data.Wedding : null, logins, payments));
    }

    public async Task<Result<bool>> SetUserActiveAsync(Guid id, bool active, Guid adminId, CancellationToken ct)
    {
        if (id == adminId && !active) return Result<bool>.Fail("You can't deactivate your own account.");
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, ct);
        if (user == null) return Result<bool>.Fail("User not found.");
        if (!active && user.Email != null && AdminEmails.Contains(user.Email.ToLower()))
            return Result<bool>.Fail("Remove this email from Platform:AdminEmails before deactivating it.");

        user.IsActive = active;
        if (!active)
        {
            // Ends their sessions: the refresh token stops working, so the app signs out within the hour.
            user.RefreshToken = null;
            user.RefreshTokenExpiryTime = Now;
        }
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(active, active ? "Account activated." : "Account deactivated and signed out.");
    }

    public async Task<Result<bool>> UnlockAsync(Guid id, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, ct);
        if (user == null) return Result<bool>.Fail("User not found.");
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true, "Account unlocked.");
    }

    public async Task<Result<bool>> SignOutEverywhereAsync(Guid id, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, ct);
        if (user == null) return Result<bool>.Fail("User not found.");
        user.RefreshToken = null;
        user.RefreshTokenExpiryTime = Now;
        await _db.SaveChangesAsync(ct);
        return Result<bool>.Success(true, "Signed out on every device. Their current session ends within the hour.");
    }

    /// <summary>
    /// Emails the user a 6-digit code they can use on the sign-in screen to set a new password.
    /// The admin never sees or sets the password.
    /// </summary>
    public async Task<Result<string>> SendResetCodeAsync(Guid id, Byohar.Api.Services.Account.PasswordResetService reset,
        CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, ct);
        if (user == null) return Result<string>.Fail("User not found.");
        if (!user.IsActive) return Result<string>.Fail("Activate this account first; deactivated accounts can't reset their password.");
        if (string.IsNullOrWhiteSpace(user.Email)) return Result<string>.Fail("This account has no email address.");

        var sent = await reset.SendCodeAsync(new Byohar.Api.Services.Account.ForgotPasswordCodeRequest(user.Email));
        if (!sent.Succeeded) return Result<string>.Fail(string.Join(" ", sent.Messages));
        return Result<string>.Success(user.Email,
            $"Sent a 6-digit reset code to {user.Email}. It works for about 10 minutes.");
    }

    // ───────────── Payments ─────────────

    private class PaymentQ
    {
        public Guid Id { get; set; }
        public Guid WeddingId { get; set; }
        public string WeddingName { get; set; } = "";
        public string? OwnerName { get; set; }
        public string? OwnerEmail { get; set; }
        public string PlanName { get; set; } = "";
        public decimal AmountInr { get; set; }
        public PaymentMethod Method { get; set; }
        public string? Reference { get; set; }
        public string? Note { get; set; }
        public DateTime PaidOn { get; set; }
        public DateTime StartsOn { get; set; }
        public DateTime EndsOn { get; set; }
        public string RecordedBy { get; set; } = "";

        public PaymentRow ToRow() => new(Id, WeddingId, WeddingName, OwnerName, OwnerEmail, PlanName, AmountInr,
            Method, Reference, Note, PaidOn, StartsOn, EndsOn, RecordedBy);
    }

    private IQueryable<PaymentQ> PaymentQuery() =>
        _db.SubscriptionPayments.AsNoTracking().Select(p => new PaymentQ
        {
            Id = p.Id,
            WeddingId = p.TenantId,
            WeddingName = _db.Tenants.Where(t => t.Id == p.TenantId).Select(t => t.Name).FirstOrDefault() ?? "",
            OwnerName = _db.Users.Where(u => u.TenantId == p.TenantId && !u.IsDeleted)
                .Select(u => u.FirstName + " " + u.LastName).FirstOrDefault(),
            OwnerEmail = _db.Users.Where(u => u.TenantId == p.TenantId && !u.IsDeleted)
                .Select(u => u.Email).FirstOrDefault(),
            PlanName = p.Plan != null ? p.Plan.Name : "",
            AmountInr = p.AmountInr,
            Method = p.Method,
            Reference = p.Reference,
            Note = p.Note,
            PaidOn = p.PaidOn,
            StartsOn = p.StartsOn,
            EndsOn = p.EndsOn,
            RecordedBy = p.RecordedBy,
        });

    public async Task<PaymentList> PaymentsAsync(PaymentListRequest request, CancellationToken ct)
    {
        var query = PaymentQuery();
        var search = request.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
            query = query.Where(p => p.WeddingName.Contains(search)
                                     || (p.OwnerName != null && p.OwnerName.Contains(search))
                                     || (p.OwnerEmail != null && p.OwnerEmail.Contains(search))
                                     || (p.Reference != null && p.Reference.Contains(search)));
        if (request.Method is { } m && Enum.IsDefined(typeof(PaymentMethod), m))
            query = query.Where(p => p.Method == (PaymentMethod)m);
        if (request.From is { } from) query = query.Where(p => p.PaidOn >= from);
        if (request.To is { } to) query = query.Where(p => p.PaidOn < to.Date.AddDays(1));

        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);
        var total = await query.CountAsync(ct);
        var sum = await query.SumAsync(p => (decimal?)p.AmountInr, ct) ?? 0;
        var paidCount = await query.CountAsync(p => p.AmountInr > 0, ct);
        var byMethod = await query.GroupBy(p => p.Method)
            .Select(g => new { g.Key, Sum = g.Sum(p => p.AmountInr) })
            .ToListAsync(ct);
        var items = await query.OrderByDescending(p => p.PaidOn).Skip((page - 1) * size).Take(size).ToListAsync(ct);

        return new PaymentList(items.Select(p => p.ToRow()).ToList(), total, sum,
            paidCount == 0 ? 0 : Math.Round(sum / paidCount, 2),
            byMethod.OrderByDescending(x => x.Sum).Select(x => new SeriesPoint(x.Key.ToString(), x.Sum)).ToList());
    }

    // ───────────── Upgrade requests ─────────────

    public async Task<List<RequestRow>> RequestsAsync(string? status, CancellationToken ct)
    {
        var query = _db.UpgradeRequests.AsNoTracking().AsQueryable();
        query = status?.ToLowerInvariant() switch
        {
            "activated" => query.Where(r => r.Status == UpgradeRequestStatus.Activated),
            "dismissed" => query.Where(r => r.Status == UpgradeRequestStatus.Dismissed),
            "all" => query,
            _ => query.Where(r => r.Status == UpgradeRequestStatus.Pending),
        };
        return await query.OrderByDescending(r => r.CreatedOn).Take(200)
            .Select(r => new RequestRow(
                r.Id, r.TenantId,
                _db.Tenants.Where(t => t.Id == r.TenantId).Select(t => t.Name).FirstOrDefault() ?? "",
                _db.Users.Where(u => u.TenantId == r.TenantId && !u.IsDeleted)
                    .Select(u => u.FirstName + " " + u.LastName).FirstOrDefault(),
                _db.Users.Where(u => u.TenantId == r.TenantId && !u.IsDeleted).Select(u => u.Email).FirstOrDefault(),
                _db.Users.Where(u => u.TenantId == r.TenantId && !u.IsDeleted)
                    .Select(u => u.PhoneNumber).FirstOrDefault(),
                r.PlanId, r.Plan != null ? r.Plan.Name : "", r.Plan != null ? r.Plan.PriceInr : 0,
                r.Note, r.Status, r.CreatedOn, r.HandledOn))
            .ToListAsync(ct);
    }

    // ───────────── Activity feed ─────────────

    public async Task<List<ActivityItem>> ActivityAsync(int take, CancellationToken ct)
    {
        take = Math.Clamp(take, 10, 200);
        var feed = new List<ActivityItem>();

        var weddings = await _db.Tenants.AsNoTracking().OrderByDescending(t => t.CreatedOn).Take(take)
            .Select(t => new
            {
                t.Id, t.Name, t.CreatedOn,
                Owner = _db.Users.Where(u => u.TenantId == t.Id && !u.IsDeleted)
                    .Select(u => u.FirstName + " " + u.LastName).FirstOrDefault(),
            })
            .ToListAsync(ct);
        feed.AddRange(weddings.Select(w => new ActivityItem("signup", $"{w.Owner ?? "Someone"} created {w.Name}",
            null, w.CreatedOn, w.Id, null)));

        var payments = await PaymentQuery().OrderByDescending(p => p.PaidOn).Take(take).ToListAsync(ct);
        feed.AddRange(payments.Select(p => new ActivityItem("payment",
            p.AmountInr > 0
                ? $"₹{p.AmountInr.ToString("N0", CultureInfo.GetCultureInfo("en-IN"))} for {p.PlanName}"
                : $"Complimentary {p.PlanName}",
            $"{p.WeddingName} · {p.Method} · by {p.RecordedBy}", p.PaidOn, p.WeddingId, null)));

        var requests = await RequestsAsync("all", ct);
        feed.AddRange(requests.Take(take).Select(r => new ActivityItem("request",
            $"{r.OwnerName ?? r.WeddingName} asked for {r.PlanName}",
            r.Note, r.CreatedOn, r.WeddingId, null)));

        var logins = await _db.UserLoginDeviceHistories.AsNoTracking().OrderByDescending(l => l.DateTime).Take(take)
            .Select(l => new
            {
                l.UserId, l.DateTime, l.DeviceName, l.Browser,
                Name = _db.Users.Where(u => u.Id == l.UserId).Select(u => u.FirstName + " " + u.LastName)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);
        feed.AddRange(logins.Select(l => new ActivityItem("login", $"{l.Name ?? "A user"} signed in",
            string.Join(" · ", new[] { l.DeviceName, l.Browser }.Where(s => !string.IsNullOrWhiteSpace(s))),
            l.DateTime, null, l.UserId)));

        return feed.OrderByDescending(f => f.On).Take(take).ToList();
    }

    // ───────────── CSV exports ─────────────

    private static string Csv(IEnumerable<string?[]> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
            sb.AppendLine(string.Join(",", row.Select(Cell)));
        return sb.ToString();

        static string Cell(string? v)
        {
            v ??= "";
            // Stop spreadsheet formula injection, then quote.
            if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
            return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }
    }

    private static string D(DateTime? d) => d?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

    public async Task<string> UsersCsvAsync(CancellationToken ct)
    {
        var admins = AdminEmails;
        var rows = (await UserQuery().OrderByDescending(u => u.JoinedOn).ToListAsync(ct)).Select(q => ToRow(q, admins));
        return Csv(new[] { new[] { "Name", "Email", "Phone", "Wedding", "Plan", "Status", "Active", "Email confirmed", "Joined (UTC)", "Last login (UTC)" } }
            .Concat(rows.Select(r => new[]
            {
                r.FullName, r.Email, r.Phone, r.WeddingName, r.PlanName, r.WeddingStatus?.ToString(),
                r.IsActive ? "Yes" : "No", r.EmailConfirmed ? "Yes" : "No", D(r.JoinedOn), D(r.LastLoginOn),
            })));
    }

    public async Task<string> WeddingsCsvAsync(BillingService billing, CancellationToken ct)
    {
        var list = await billing.WeddingsAsync(new WeddingListRequest(null, null, 1, 100), ct);
        var all = new List<WeddingRow>(list.Items);
        for (var page = 2; all.Count < list.Total; page++)
        {
            var more = await billing.WeddingsAsync(new WeddingListRequest(null, null, page, 100), ct);
            if (more.Items.Count == 0) break;
            all.AddRange(more.Items);
        }
        return Csv(new[] { new[] { "Wedding", "Owner", "Email", "Phone", "Plan", "Status", "Ends (UTC)", "Families", "Photos", "Next ceremony", "Created (UTC)" } }
            .Concat(all.Select(w => new[]
            {
                w.Name, w.OwnerName, w.OwnerEmail, w.OwnerPhone, w.PlanName, w.Status.ToString(), D(w.EndsOn),
                w.Families.ToString(), w.Photos.ToString(), D(w.NextCeremony), D(w.CreatedOn),
            })));
    }

    public async Task<string> PaymentsCsvAsync(CancellationToken ct)
    {
        var rows = await PaymentQuery().OrderByDescending(p => p.PaidOn).ToListAsync(ct);
        return Csv(new[] { new[] { "Paid on (UTC)", "Wedding", "Owner", "Email", "Plan", "Amount (INR)", "Method", "Reference", "Starts", "Ends", "Recorded by", "Note" } }
            .Concat(rows.Select(p => new[]
            {
                D(p.PaidOn), p.WeddingName, p.OwnerName, p.OwnerEmail, p.PlanName,
                p.AmountInr.ToString("0.00", CultureInfo.InvariantCulture), p.Method.ToString(), p.Reference,
                D(p.StartsOn), D(p.EndsOn), p.RecordedBy, p.Note,
            })));
    }

    // ───────────── System ─────────────

    public async Task<SystemInfo> SystemAsync(BillingService billing, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var canConnect = await _db.Database.CanConnectAsync(ct);
        var latency = sw.Elapsed.TotalMilliseconds;
        var conn = _db.Database.GetDbConnection();

        var tables = new List<TableCount>
        {
            new("Users", await _db.Users.CountAsync(ct)),
            new("Weddings", await _db.Tenants.CountAsync(ct)),
            new("Ceremonies", await _db.Set<Event>().CountAsync(ct)),
            new("Guest families", await _db.Set<Guest>().CountAsync(ct)),
            new("Shagun entries", await _db.Set<ShagunEntry>().CountAsync(ct)),
            new("Photos", await _db.Set<GalleryPhoto>().CountAsync(ct)),
            new("Guest messages", await _db.Set<GuestNotification>().CountAsync(ct)),
            new("Payments", await _db.SubscriptionPayments.CountAsync(ct)),
            new("Upgrade requests", await _db.UpgradeRequests.CountAsync(ct)),
            new("Login history", await _db.UserLoginDeviceHistories.CountAsync(ct)),
            new("Admin audit log", await _db.AdminAuditLogs.CountAsync(ct)),
        };

        return new SystemInfo(_env.EnvironmentName, conn.Database, conn.DataSource, Now,
            DateTime.SpecifyKind(Now.AddMinutes(330), DateTimeKind.Unspecified),
            typeof(AdminService).Assembly.GetName().Version?.ToString() ?? "1.0",
            AdminEmails.Length, canConnect, Math.Round(latency, 1), tables, await billing.PlansAsync(ct),
            await _cache.CheckAsync(ct));
    }
}
