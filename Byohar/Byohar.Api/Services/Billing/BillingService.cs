using Byohar.Application.Features.Notifications;
using Byohar.Application.Interfaces.Billing;
using Byohar.Domain.Entities.Billing;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Gallery;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.Notifications;
using Byohar.Domain.Entities.Shagun;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;
using TenantEntity = Byohar.Domain.Entities.Tenant.Tenant;

namespace Byohar.Api.Services.Billing;

public enum WeddingStatus { Trial, Paid, Expired, Suspended }

// ───────────── Responses ─────────────

public record PlanDto(Guid Id, string Code, string Name, decimal PriceInr, int DurationDays,
    int? MaxFamilies, int? MaxPhotos, bool IsTrial, bool IsActive, int SortOrder)
{
    public static PlanDto From(Plan p) =>
        new(p.Id, p.Code, p.Name, p.PriceInr, p.DurationDays, p.MaxFamilies, p.MaxPhotos, p.IsTrial, p.IsActive, p.SortOrder);
}

public record PaymentInfo(string? UpiId, string PayeeName, string? SupportPhone);

public record UpgradeRequestDto(Guid Id, Guid PlanId, string PlanName, decimal PlanPriceInr, string? Note,
    UpgradeRequestStatus Status, DateTime CreatedOn, DateTime? HandledOn);

public record MySubscription(
    PlanDto? Plan, DateTime? EndsOn, int? DaysLeft, WeddingStatus Status, bool CanAdd,
    int Families, int Photos, UpgradeRequestDto? PendingRequest, List<PlanDto> Plans, PaymentInfo Payment);

public record SeriesPoint(string Label, decimal Value);

public record ExpiringWedding(Guid Id, string Name, string PlanName, DateTime EndsOn);

public record PlatformOverview(
    int Owners, int Weddings, int NewWeddings30d, int LiveWeddings,
    int Trial, int Paid, int Expired, int Suspended, int PendingRequests,
    decimal RevenueTotal, decimal RevenueThisMonth, int PaymentsCount,
    int Families, int People, int ArrivedFamilies, int ShagunEntries, int Photos, int Messages,
    List<SeriesPoint> SignupsByWeek, List<SeriesPoint> RevenueByMonth, List<ExpiringWedding> ExpiringSoon);

public record WeddingRow(Guid Id, string Name, string? OwnerName, string? OwnerEmail, string? OwnerPhone,
    DateTime CreatedOn, string? PlanName, DateTime? EndsOn, WeddingStatus Status, bool HasPendingRequest,
    int Families, int Photos, DateTime? NextCeremony);

public record WeddingListRequest(string? Search, string? Status, int Page = 1, int PageSize = 30);

public record WeddingList(List<WeddingRow> Items, int Total);

public record CeremonyDto(string Title, DateTime Date, string? Location);

public record PaymentDto(Guid Id, string PlanName, decimal AmountInr, PaymentMethod Method, string? Reference,
    string? Note, DateTime PaidOn, DateTime StartsOn, DateTime EndsOn, string RecordedBy);

/// <summary>What the platform admin sees about one wedding: counts only, never guest names or shagun amounts.</summary>
public record WeddingDetail(WeddingRow Wedding, string? SuspendedReason, int People, int ArrivedFamilies,
    int ShagunEntries, int Messages, DateTime? LastActivityOn, List<CeremonyDto> Ceremonies,
    List<PaymentDto> Payments, List<UpgradeRequestDto> Requests, CardLanguage CardLanguage)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Replayed { get; init; }
}

public record ActivateRequest(Guid PlanId, decimal AmountInr, PaymentMethod Method, string? Reference,
    string? Note, int? Days, Guid OperationId);

public record SuspendRequest(bool Suspended, string? Reason);

public record CardLanguageRequest(CardLanguage Language);

public record UpgradeAsk(Guid PlanId, string? Note);

public record PlanUpdate(Guid Id, string Name, decimal PriceInr, int DurationDays, int? MaxFamilies,
    int? MaxPhotos, bool IsActive);

/// <summary>
/// Plans, limits and the platform admin's view across all weddings. Admin queries read every
/// wedding, so they use the DbContext directly; owner queries always take the caller's own wedding id.
/// </summary>
public class BillingService : ISubscriptionGuard
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _config;
    private readonly IWeddingFeatures _features;

    public BillingService(ApplicationDbContext db, IConfiguration config, IWeddingFeatures features)
    {
        _db = db;
        _config = config;
        _features = features;
    }

    private static DateTime Now => DateTime.UtcNow;

    // ───────────── Limits ─────────────

    private async Task<(TenantEntity? wedding, Plan? plan)> Load(Guid tenantId, CancellationToken ct)
    {
        var wedding = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        var plan = wedding?.PlanId == null
            ? null
            : await _db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == wedding.PlanId, ct);
        return (wedding, plan);
    }

    private static WeddingStatus StatusOf(TenantEntity t, bool isTrial) =>
        t.IsSuspended ? WeddingStatus.Suspended
        : t.PlanEndsOn == null || t.PlanEndsOn <= Now ? WeddingStatus.Expired
        : isTrial ? WeddingStatus.Trial
        : WeddingStatus.Paid;

    /// <summary>Null when the plan is running, else why not.</summary>
    private static string? Blocked(TenantEntity? wedding, Plan? plan, bool byGuest)
    {
        if (wedding == null) return "Wedding not found.";
        if (byGuest && (wedding.IsSuspended || plan == null || wedding.PlanEndsOn <= Now))
            return "This wedding isn't accepting new guests or photos right now. Please contact the family.";
        if (wedding.IsSuspended)
            return "This wedding account is paused. Please contact Shagun support.";
        if (plan == null || wedding.PlanEndsOn == null || wedding.PlanEndsOn <= Now)
            return plan?.IsTrial == true
                ? "Your free trial has ended. Choose a plan to keep adding guests, ceremonies and photos."
                : "Your plan has ended. Renew it to keep adding guests, ceremonies and photos.";
        return null;
    }

    /// <summary>
    /// The admin's switch comes first: Off stops the feature, Always on skips the plan's end date and
    /// limits. Pausing the wedding still stops everything. Null = follow the plan.
    /// </summary>
    private async Task<(bool decided, string? message)> Switch(TenantEntity? wedding, string feature, bool byGuest,
        CancellationToken ct)
    {
        if (wedding == null) return (false, null);
        switch (await _features.AccessAsync(wedding.Id, feature, ct))
        {
            case FeatureAccess.Blocked:
                return (true, byGuest
                    ? "This wedding isn't accepting new guests or photos right now. Please contact the family."
                    : Features.WeddingFeatureService.SwitchedOff);
            case FeatureAccess.Allowed when !wedding.IsSuspended:
                return (true, null);
            default:
                return (false, null);
        }
    }

    public async Task<string?> CanAddFamilyAsync(Guid tenantId, bool byGuest, CancellationToken ct)
    {
        var (wedding, plan) = await Load(tenantId, ct);
        var (decided, message) = await Switch(wedding, byGuest ? WeddingFeatures.QrJoin : WeddingFeatures.AddGuests, byGuest, ct);
        if (decided) return message;
        if (Blocked(wedding, plan, byGuest) is { } why) return why;
        if (plan!.MaxFamilies is not { } max) return null;

        var count = await _db.Set<Guest>().CountAsync(g => g.TenantId == tenantId && !g.IsDeleted, ct);
        if (count < max) return null;
        return byGuest
            ? "This wedding's guest list is full. Please contact the family."
            : $"Your {plan.Name} plan allows {max} {(max == 1 ? "family" : "families")}. Upgrade your plan to add more.";
    }

    public async Task<string?> CanAddPhotoAsync(Guid tenantId, bool byGuest, CancellationToken ct)
    {
        var (wedding, plan) = await Load(tenantId, ct);
        var (decided, message) = await Switch(wedding, WeddingFeatures.Gallery, byGuest, ct);
        if (decided) return message;
        if (Blocked(wedding, plan, byGuest) is { } why) return why;
        if (plan!.MaxPhotos is not { } max) return null;

        var count = await _db.Set<GalleryPhoto>().CountAsync(p => p.TenantId == tenantId && !p.IsDeleted, ct);
        if (count < max) return null;
        return byGuest
            ? "The gallery is full. Please contact the family."
            : $"Your {plan.Name} plan allows {max} {(max == 1 ? "photo" : "photos")}. Upgrade your plan to add more.";
    }

    public async Task<string?> CanAddCeremonyAsync(Guid tenantId, CancellationToken ct)
    {
        var (wedding, plan) = await Load(tenantId, ct);
        var (decided, message) = await Switch(wedding, WeddingFeatures.AddCeremonies, byGuest: false, ct);
        return decided ? message : Blocked(wedding, plan, byGuest: false);
    }

    /// <summary>
    /// Room for <paramref name="adding"/> more families (a guest list upload). Null when they fit,
    /// else the message; the caller has already checked the import switch.
    /// </summary>
    public async Task<string?> CanAddFamiliesAsync(Guid tenantId, int adding, CancellationToken ct)
    {
        var (wedding, plan) = await Load(tenantId, ct);
        var (decided, message) = await Switch(wedding, WeddingFeatures.AddGuests, byGuest: false, ct);
        if (decided) return message;
        if (Blocked(wedding, plan, byGuest: false) is { } why) return why;
        if (plan!.MaxFamilies is not { } max) return null;

        var count = await _db.Set<Guest>().CountAsync(g => g.TenantId == tenantId && !g.IsDeleted, ct);
        if (count + adding <= max) return null;
        var room = Math.Max(0, max - count);
        return $"Your {plan.Name} plan allows {max} families and you have room for {room} more. Upgrade your plan or upload fewer.";
    }

    // ───────────── Owner ─────────────

    private PaymentInfo Payment() => new(
        _config["Platform:UpiId"],
        _config["Platform:PayeeName"] ?? "Shagun",
        _config["Platform:SupportPhone"]);

    private static UpgradeRequestDto ToDto(UpgradeRequest r) =>
        new(r.Id, r.PlanId, r.Plan?.Name ?? "", r.Plan?.PriceInr ?? 0, r.Note, r.Status, r.CreatedOn, r.HandledOn);

    public async Task<Result<MySubscription>> MineAsync(Guid tenantId, CancellationToken ct)
    {
        var (wedding, plan) = await Load(tenantId, ct);
        if (wedding == null) return Result<MySubscription>.Fail("Wedding not found.");

        var families = await _db.Set<Guest>().CountAsync(g => g.TenantId == tenantId && !g.IsDeleted, ct);
        var photos = await _db.Set<GalleryPhoto>().CountAsync(p => p.TenantId == tenantId && !p.IsDeleted, ct);
        var pending = await _db.UpgradeRequests.AsNoTracking().Include(r => r.Plan)
            .Where(r => r.TenantId == tenantId && r.Status == UpgradeRequestStatus.Pending)
            .OrderByDescending(r => r.CreatedOn)
            .FirstOrDefaultAsync(ct);
        var plans = await _db.Plans.AsNoTracking()
            .Where(p => p.IsActive && !p.IsTrial)
            .OrderBy(p => p.SortOrder)
            .ToListAsync(ct);

        int? daysLeft = wedding.PlanEndsOn is { } end
            ? Math.Max(0, (int)Math.Ceiling((end - Now).TotalDays))
            : null;
        var status = StatusOf(wedding, plan?.IsTrial ?? true);

        return Result<MySubscription>.Success(new MySubscription(
            plan == null ? null : PlanDto.From(plan), wedding.PlanEndsOn, daysLeft, status,
            Blocked(wedding, plan, byGuest: false) == null, families, photos,
            pending == null ? null : ToDto(pending), plans.Select(PlanDto.From).ToList(), Payment()));
    }

    public async Task<Result<UpgradeRequestDto>> RequestUpgradeAsync(Guid tenantId, UpgradeAsk ask, CancellationToken ct)
    {
        var plan = await _db.Plans.FirstOrDefaultAsync(p => p.Id == ask.PlanId && p.IsActive && !p.IsTrial, ct);
        if (plan == null) return Result<UpgradeRequestDto>.Fail("Choose a plan.");
        var note = ask.Note?.Trim();
        if (note?.Length > 300) return Result<UpgradeRequestDto>.Fail("Note is too long (300 characters max).");

        // One open request per wedding: asking again updates it.
        var request = await _db.UpgradeRequests
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Status == UpgradeRequestStatus.Pending, ct);
        if (request == null)
        {
            request = new UpgradeRequest { Id = Guid.NewGuid(), TenantId = tenantId };
            _db.UpgradeRequests.Add(request);
        }
        request.PlanId = plan.Id;
        request.Note = string.IsNullOrEmpty(note) ? null : note;
        request.CreatedOn = Now;
        await _db.SaveChangesAsync(ct);

        request.Plan = plan;
        return Result<UpgradeRequestDto>.Success(ToDto(request),
            "Request sent. Your plan will be switched on as soon as we confirm the payment.");
    }

    // ───────────── Platform admin ─────────────

    /// <summary>
    /// Platform admins are listed by email in configuration (Platform:AdminEmails), not by an
    /// Identity role, so no role endpoint can make someone a platform admin.
    /// </summary>
    public async Task<bool> IsPlatformAdminAsync(Guid userId, CancellationToken ct)
    {
        var allowed = _config.GetSection("Platform:AdminEmails").Get<string[]>() ?? [];
        if (allowed.Length == 0) return false;
        var user = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted && u.IsActive)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(ct);
        return user != null && allowed.Any(a => string.Equals(a.Trim(), user, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Query shape EF can filter and sort on (it can't with a record's constructor).</summary>
    private class RowQ
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public string? OwnerName { get; set; }
        public string? OwnerEmail { get; set; }
        public string? OwnerPhone { get; set; }
        public DateTime CreatedOn { get; set; }
        public string? PlanName { get; set; }
        public DateTime? EndsOn { get; set; }
        public WeddingStatus Status { get; set; }
        public bool HasPendingRequest { get; set; }
        public int Families { get; set; }
        public int Photos { get; set; }
        public DateTime? NextCeremony { get; set; }

        public WeddingRow ToRow() => new(Id, Name, OwnerName, OwnerEmail, OwnerPhone, CreatedOn, PlanName, EndsOn,
            Status, HasPendingRequest, Families, Photos, NextCeremony);
    }

    private IQueryable<RowQ> Rows()
    {
        var now = Now;
        var today = WeddingClock.TodayAsStoredDate;
        return _db.Tenants.AsNoTracking().Select(t => new
            {
                t,
                Plan = _db.Plans.Where(p => p.Id == t.PlanId).Select(p => new { p.Name, p.IsTrial }).FirstOrDefault(),
                Owner = _db.Users.Where(u => u.TenantId == t.Id && !u.IsDeleted)
                    .Select(u => new { Name = u.FirstName + " " + u.LastName, u.Email, u.PhoneNumber })
                    .FirstOrDefault(),
            })
            .Select(x => new RowQ
            {
                Id = x.t.Id,
                Name = x.t.Name,
                OwnerName = x.Owner != null ? x.Owner.Name : null,
                OwnerEmail = x.Owner != null ? x.Owner.Email : null,
                OwnerPhone = x.Owner != null ? x.Owner.PhoneNumber : null,
                CreatedOn = x.t.CreatedOn,
                PlanName = x.Plan != null ? x.Plan.Name : null,
                EndsOn = x.t.PlanEndsOn,
                Status = x.t.IsSuspended ? WeddingStatus.Suspended
                    : x.t.PlanEndsOn == null || x.t.PlanEndsOn <= now ? WeddingStatus.Expired
                    : x.Plan != null && x.Plan.IsTrial ? WeddingStatus.Trial
                    : WeddingStatus.Paid,
                HasPendingRequest = _db.UpgradeRequests.Any(r => r.TenantId == x.t.Id && r.Status == UpgradeRequestStatus.Pending),
                Families = _db.Set<Guest>().Count(g => g.TenantId == x.t.Id && !g.IsDeleted),
                Photos = _db.Set<GalleryPhoto>().Count(p => p.TenantId == x.t.Id && !p.IsDeleted),
                NextCeremony = _db.Set<Event>()
                    .Where(e => EF.Property<Guid>(e, "TenantId") == x.t.Id && e.IsActive && e.Date >= today)
                    .OrderBy(e => e.Date)
                    .Select(e => (DateTime?)e.Date)
                    .FirstOrDefault(),
            });
    }

    public async Task<PlatformOverview> OverviewAsync(CancellationToken ct)
    {
        var now = Now;
        var today = WeddingClock.TodayAsStoredDate;
        var rows = Rows();
        var statuses = await (from t in _db.Tenants
                              join p in _db.Plans on t.PlanId equals p.Id into plans
                              from p in plans.DefaultIfEmpty()
                              select t.IsSuspended ? WeddingStatus.Suspended
                                  : t.PlanEndsOn == null || t.PlanEndsOn <= now ? WeddingStatus.Expired
                                  : p != null && p.IsTrial ? WeddingStatus.Trial : WeddingStatus.Paid)
            .GroupBy(status => status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);
        var weeklyStart = now.Date.AddDays(-55);
        var created = await _db.Tenants.Where(t => t.CreatedOn >= weeklyStart)
            .GroupBy(t => t.CreatedOn.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() }).ToListAsync(ct);

        var liveWeddings = await _db.Set<Event>()
            .Where(e => e.IsActive && e.Date >= today.AddDays(-7) && e.Date <= today.AddDays(30))
            .Select(e => EF.Property<Guid>(e, "TenantId"))
            .Distinct()
            .CountAsync(ct);

        var payments = _db.SubscriptionPayments.AsNoTracking();
        var totals = await payments.GroupBy(p => 1)
            .Select(g => new { Revenue = g.Sum(p => p.AmountInr), Paid = g.Count(p => p.AmountInr > 0) })
            .SingleOrDefaultAsync(ct);
        var indiaNow = WeddingClock.Now;
        var guests = _db.Set<Guest>().Where(g => !g.IsDeleted);

        var since = new DateTime(indiaNow.Year, indiaNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5).AddMinutes(-330);
        var monthly = await payments.Where(p => p.PaidOn >= since)
            .GroupBy(p => new { p.PaidOn.AddMinutes(330).Year, p.PaidOn.AddMinutes(330).Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Amount = g.Sum(p => p.AmountInr) }).ToListAsync(ct);

        // Last 8 weeks of sign-ups and 6 months of revenue, oldest first.
        var signups = new List<SeriesPoint>();
        for (var w = 7; w >= 0; w--)
        {
            var from = now.Date.AddDays(-7 * (w + 1) + 1);
            var to = from.AddDays(7);
            signups.Add(new SeriesPoint(from.ToString("d MMM"),
                created.Where(r => r.Day >= from && r.Day < to).Sum(r => r.Count)));
        }
        var revenue = new List<SeriesPoint>();
        for (var m = 5; m >= 0; m--)
        {
            var start = new DateTime(indiaNow.Year, indiaNow.Month, 1).AddMonths(-m);
            revenue.Add(new SeriesPoint(start.ToString("MMM"),
                monthly.Where(p => p.Year == start.Year && p.Month == start.Month).Sum(p => p.Amount)));
        }

        return new PlatformOverview(
            Owners: await _db.Users.CountAsync(u => !u.IsDeleted, ct),
            Weddings: statuses.Values.Sum(),
            NewWeddings30d: await _db.Tenants.CountAsync(t => t.CreatedOn >= now.AddDays(-30), ct),
            LiveWeddings: liveWeddings,
            Trial: statuses.GetValueOrDefault(WeddingStatus.Trial),
            Paid: statuses.GetValueOrDefault(WeddingStatus.Paid),
            Expired: statuses.GetValueOrDefault(WeddingStatus.Expired),
            Suspended: statuses.GetValueOrDefault(WeddingStatus.Suspended),
            PendingRequests: await rows.CountAsync(r => r.HasPendingRequest, ct),
            RevenueTotal: totals?.Revenue ?? 0,
            RevenueThisMonth: revenue.Last().Value,
            PaymentsCount: totals?.Paid ?? 0,
            Families: await guests.CountAsync(ct),
            People: await guests.SumAsync(g => (int?)g.TotalMembers, ct) ?? 0,
            ArrivedFamilies: await guests.CountAsync(g => g.ArrivedOn != null, ct),
            ShagunEntries: await _db.Set<ShagunEntry>().CountAsync(s => !s.IsDeleted, ct),
            Photos: await _db.Set<GalleryPhoto>().CountAsync(p => !p.IsDeleted, ct),
            Messages: await _db.Set<GuestNotification>().CountAsync(n => !n.IsDeleted, ct),
            SignupsByWeek: signups,
            RevenueByMonth: revenue,
            ExpiringSoon: await rows
                .Where(r => (r.Status == WeddingStatus.Trial || r.Status == WeddingStatus.Paid) && r.EndsOn <= now.AddDays(7))
                .OrderBy(r => r.EndsOn)
                .Take(10)
                .Select(r => new ExpiringWedding(r.Id, r.Name, r.PlanName ?? "", r.EndsOn!.Value))
                .ToListAsync(ct));
    }

    public async Task<WeddingList> WeddingsAsync(WeddingListRequest request, CancellationToken ct)
    {
        var query = Rows();
        var search = request.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
            query = query.Where(r => r.Name.Contains(search)
                                     || (r.OwnerName != null && r.OwnerName.Contains(search))
                                     || (r.OwnerEmail != null && r.OwnerEmail.Contains(search))
                                     || (r.OwnerPhone != null && r.OwnerPhone.Contains(search)));
        query = request.Status?.ToLowerInvariant() switch
        {
            "trial" => query.Where(r => r.Status == WeddingStatus.Trial),
            "paid" => query.Where(r => r.Status == WeddingStatus.Paid),
            "expired" => query.Where(r => r.Status == WeddingStatus.Expired),
            "suspended" => query.Where(r => r.Status == WeddingStatus.Suspended),
            "pending" => query.Where(r => r.HasPendingRequest),
            _ => query,
        };

        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(r => r.HasPendingRequest)
            .ThenByDescending(r => r.CreatedOn)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(ct);
        return new WeddingList(items.Select(r => r.ToRow()).ToList(), total);
    }

    public async Task<Result<WeddingDetail>> WeddingAsync(Guid id, CancellationToken ct)
    {
        var row = (await Rows().FirstOrDefaultAsync(r => r.Id == id, ct))?.ToRow();
        if (row == null) return Result<WeddingDetail>.Fail("Wedding not found.");
        var wedding = await _db.Tenants.AsNoTracking().FirstAsync(t => t.Id == id, ct);

        var guests = _db.Set<Guest>().Where(g => g.TenantId == id && !g.IsDeleted);
        var lastGuest = await guests.MaxAsync(g => (DateTime?)g.CreatedOn, ct);
        var lastShagun = await _db.Set<ShagunEntry>().Where(s => s.TenantId == id && !s.IsDeleted)
            .MaxAsync(s => (DateTime?)s.CreatedOn, ct);
        var lastPhoto = await _db.Set<GalleryPhoto>().Where(p => p.TenantId == id && !p.IsDeleted)
            .MaxAsync(p => (DateTime?)p.CreatedOn, ct);
        DateTime? last = new[] { lastGuest, lastShagun, lastPhoto }.Max();

        var ceremonies = await _db.Set<Event>().AsNoTracking()
            .Where(e => EF.Property<Guid>(e, "TenantId") == id && e.IsActive)
            .OrderBy(e => e.Date)
            .Select(e => new CeremonyDto(e.Title, e.Date, e.Location))
            .ToListAsync(ct);
        var payments = await _db.SubscriptionPayments.AsNoTracking().Include(p => p.Plan)
            .Where(p => p.TenantId == id)
            .OrderByDescending(p => p.PaidOn)
            .ToListAsync(ct);
        var requests = await _db.UpgradeRequests.AsNoTracking().Include(r => r.Plan)
            .Where(r => r.TenantId == id)
            .OrderByDescending(r => r.CreatedOn)
            .Take(20)
            .ToListAsync(ct);

        return Result<WeddingDetail>.Success(new WeddingDetail(
            row, wedding.SuspendedReason,
            await guests.SumAsync(g => (int?)g.TotalMembers, ct) ?? 0,
            await guests.CountAsync(g => g.ArrivedOn != null, ct),
            await _db.Set<ShagunEntry>().CountAsync(s => s.TenantId == id && !s.IsDeleted, ct),
            await _db.Set<GuestNotification>().CountAsync(n => n.TenantId == id && !n.IsDeleted, ct),
            last, ceremonies,
            payments.Select(p => new PaymentDto(p.Id, p.Plan?.Name ?? "", p.AmountInr, p.Method, p.Reference,
                p.Note, p.PaidOn, p.StartsOn, p.EndsOn, p.RecordedBy)).ToList(),
            requests.Select(ToDto).ToList(), wedding.CardLanguage));
    }

    /// <summary>Records a payment (or a free extension) and switches the plan on.</summary>
    public async Task<Result<WeddingDetail>> ActivateAsync(Guid id, ActivateRequest request, string adminEmail,
        CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty)
            return Result<WeddingDetail>.Fail("Provide a unique operation ID for this payment.");
        await using var paymentLock = await _db.LockWeddingAsync(id, ct);
        var wedding = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (wedding == null) return Result<WeddingDetail>.Fail("Wedding not found.");
        var plan = await _db.Plans.FirstOrDefaultAsync(p => p.Id == request.PlanId, ct);
        if (plan == null) return Result<WeddingDetail>.Fail("Choose a plan.");

        var errors = new List<string>();
        if (request.AmountInr is < 0 or > 1_000_000) errors.Add("Enter an amount between ₹0 and ₹10,00,000.");
        if (!Enum.IsDefined(request.Method)) errors.Add("Choose how they paid.");
        var days = request.Days ?? plan.DurationDays;
        if (days is < 1 or > 1095) errors.Add("Days must be between 1 and 1095.");
        if (request.Reference?.Trim().Length > 120) errors.Add("Reference is too long.");
        if (request.Note?.Trim().Length > 300) errors.Add("Note is too long.");
        if (request.AmountInr == 0 && request.Method != PaymentMethod.Complimentary)
            errors.Add("For a free extension, choose \"Complimentary\".");
        if (errors.Count > 0) return Result<WeddingDetail>.Fail(errors);

        if (decimal.Round(request.AmountInr, 2) != request.AmountInr)
            return Result<WeddingDetail>.Fail("Use at most two decimal places.");
        var previous = await _db.SubscriptionPayments.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == request.OperationId, ct);
        if (previous != null)
        {
            if (previous.TenantId != id || previous.PlanId != request.PlanId ||
                previous.AmountInr != request.AmountInr || previous.Method != request.Method ||
                (previous.Reference ?? "") != (request.Reference ?? "").Trim() ||
                (previous.Note ?? "") != (request.Note ?? "").Trim() ||
                previous.EndsOn != previous.StartsOn.AddDays(days))
                return Result<WeddingDetail>.Fail("This payment ID was already used with different details.");
            var replay = await WeddingAsync(id, ct);
            if (replay.Succeeded) replay.Data = replay.Data with { Replayed = true };
            replay.Messages = ["Payment already recorded."];
            return replay;
        }

        // Renewing a running paid plan adds on to its end; otherwise it starts today.
        var currentIsPaid = wedding.PlanId != null
                            && await _db.Plans.AnyAsync(p => p.Id == wedding.PlanId && !p.IsTrial, ct);
        var start = currentIsPaid && wedding.PlanEndsOn > Now ? wedding.PlanEndsOn.Value : Now;
        var end = start.AddDays(days);

        _db.SubscriptionPayments.Add(new SubscriptionPayment
        {
            Id = request.OperationId,
            TenantId = id,
            PlanId = plan.Id,
            AmountInr = request.AmountInr,
            Method = request.Method,
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            PaidOn = Now,
            StartsOn = start,
            EndsOn = end,
            RecordedBy = adminEmail,
        });
        wedding.PlanId = plan.Id;
        wedding.PlanEndsOn = end;

        var pending = await _db.UpgradeRequests
            .Where(r => r.TenantId == id && r.Status == UpgradeRequestStatus.Pending)
            .ToListAsync(ct);
        foreach (var r in pending)
        {
            r.Status = UpgradeRequestStatus.Activated;
            r.HandledOn = Now;
        }

        await _db.SaveChangesAsync(ct);
        var detail = await WeddingAsync(id, ct);
        detail.Messages = [$"{plan.Name} is on until {WeddingClockFormat(end)}."];
        return detail;
    }

    private static string WeddingClockFormat(DateTime utc) => utc.AddMinutes(330).ToString("d MMM yyyy");

    public async Task<Result<WeddingDetail>> SuspendAsync(Guid id, SuspendRequest request, CancellationToken ct)
    {
        var wedding = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (wedding == null) return Result<WeddingDetail>.Fail("Wedding not found.");
        var reason = request.Reason?.Trim();
        if (request.Suspended && string.IsNullOrEmpty(reason))
            return Result<WeddingDetail>.Fail("Give a reason for pausing this wedding.");
        if (reason?.Length > 300) return Result<WeddingDetail>.Fail("Reason is too long.");

        wedding.IsSuspended = request.Suspended;
        wedding.SuspendedReason = request.Suspended ? reason : null;
        await _db.SaveChangesAsync(ct);
        var detail = await WeddingAsync(id, ct);
        detail.Messages = [request.Suspended ? "Wedding paused." : "Wedding resumed."];
        return detail;
    }

    /// <summary>The language of all the wedding's cards. The owner can change it too.</summary>
    public async Task<Result<WeddingDetail>> SetCardLanguageAsync(Guid id, CardLanguage language, CancellationToken ct)
    {
        if (!Enum.IsDefined(language)) return Result<WeddingDetail>.Fail("Choose English or Hindi.");
        var wedding = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (wedding == null) return Result<WeddingDetail>.Fail("Wedding not found.");

        wedding.CardLanguage = language;
        await _db.SaveChangesAsync(ct);
        var detail = await WeddingAsync(id, ct);
        detail.Messages = ["Card language saved."];
        return detail;
    }

    public async Task<Result<bool>> DismissRequestAsync(Guid requestId, CancellationToken ct)
    {
        var r = await _db.UpgradeRequests.FirstOrDefaultAsync(x => x.Id == requestId, ct);
        if (r == null) return Result<bool>.Fail("Request not found.");
        if (r.Status == UpgradeRequestStatus.Pending)
        {
            r.Status = UpgradeRequestStatus.Dismissed;
            r.HandledOn = Now;
            await _db.SaveChangesAsync(ct);
        }
        return Result<bool>.Success(true, "Request dismissed.");
    }

    public async Task<List<PlanDto>> PlansAsync(CancellationToken ct) =>
        (await _db.Plans.AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync(ct)).Select(PlanDto.From).ToList();

    public async Task<Result<PlanDto>> UpdatePlanAsync(PlanUpdate update, CancellationToken ct)
    {
        var plan = await _db.Plans.FirstOrDefaultAsync(p => p.Id == update.Id, ct);
        if (plan == null) return Result<PlanDto>.Fail("Plan not found.");

        var errors = new List<string>();
        var name = update.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 80) errors.Add("Enter a plan name.");
        if (update.PriceInr is < 0 or > 1_000_000) errors.Add("Enter a price between ₹0 and ₹10,00,000.");
        if (!plan.IsTrial && update.PriceInr == 0) errors.Add("A paid plan needs a price.");
        if (update.DurationDays is < 1 or > 1095) errors.Add("Duration must be between 1 and 1095 days.");
        if (update.MaxFamilies is < 1) errors.Add("Families limit must be at least 1 (or empty for unlimited).");
        if (update.MaxPhotos is < 0) errors.Add("Photos limit can't be negative.");
        if (plan.IsTrial && !update.IsActive) errors.Add("The free trial can't be switched off.");
        if (errors.Count > 0) return Result<PlanDto>.Fail(errors);

        plan.Name = name;
        plan.PriceInr = update.PriceInr;
        plan.DurationDays = update.DurationDays;
        plan.MaxFamilies = update.MaxFamilies;
        plan.MaxPhotos = update.MaxPhotos;
        plan.IsActive = update.IsActive;
        await _db.SaveChangesAsync(ct);
        return Result<PlanDto>.Success(PlanDto.From(plan), "Plan saved.");
    }
}
