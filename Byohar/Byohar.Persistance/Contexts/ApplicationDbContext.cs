using Byohar.Application.Interfaces.Common;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Common;
using Byohar.Domain.Entities.Addresses;
using Byohar.Domain.Entities.Events;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Identity;
using Byohar.Domain.Entities.Tenant;
using Byohar.Domain.Entities.Shagun;
using Byohar.Persistance.Contexts;
using Byohar.Persistence.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Byohar.Persistance.Contexts
{
    public class ApplicationDbContext : AuditableContext
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly IDateTimeService _dateTimeService;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ITenantCache _tenantCache;

        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, ICurrentUserService currentUserService, IDateTimeService dateTimeService, IHttpContextAccessor httpContextAccessor, ITenantCache tenantCache)
            : base(options)
        {
            _currentUserService = currentUserService;
            _dateTimeService = dateTimeService;
            _httpContextAccessor = httpContextAccessor;
            _tenantCache = tenantCache;
        }

        // Keep the same SQL session from the quota check through the durable write.
        // SQL Server coordinates this lock across API instances.
        public async Task<IAsyncDisposable> LockWeddingAsync(Guid id, CancellationToken ct)
        {
            var resource = $"Byohar:wedding:{id:N}";
            await Database.OpenConnectionAsync(ct);
            try
            {
                await Database.ExecuteSqlInterpolatedAsync($"""
                    DECLARE @rc int;
                    EXEC @rc = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive',
                        @LockOwner='Session', @LockTimeout=15000;
                    IF @rc < 0 THROW 51000, 'Wedding is busy. Please retry.', 1;
                    """, ct);
                return new WeddingLock(this, resource);
            }
            catch
            {
                await Database.CloseConnectionAsync();
                throw;
            }
        }

        private sealed class WeddingLock(ApplicationDbContext db, string resource) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                try
                {
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"EXEC sys.sp_releaseapplock @Resource={resource}, @LockOwner='Session'");
                }
                finally
                {
                    await db.Database.CloseConnectionAsync();
                }
            }
        }

        #region Tables

        public DbSet<UserLoginDeviceHistory> UserLoginDeviceHistories { get; set; }
        public DbSet<Permission> Permissions { get; set; }
        public DbSet<RolePermission> RolePermissions { get; set; }
        public DbSet<UserPermission> UserPermissions { get; set; }

        public DbSet<Tenant> Tenants { get; set; }
        public DbSet<Event> Events { get; set; }

        #endregion


        public DbSet<Guest> Guests { get; set; }
        public DbSet<Address> Addresses { get; set; }
        public DbSet<ShagunEntry> ShagunEntries { get; set; }
        public DbSet<ShagunGift> ShagunGifts { get; set; }
        public DbSet<GiftItem> GiftItems { get; set; }
        public DbSet<PlaceName> PlaceNames { get; set; }
        public DbSet<Byohar.Domain.Entities.Invitations.HindiWord> HindiWords { get; set; }
        public DbSet<GuestMember> GuestMembers { get; set; }
        public DbSet<Byohar.Domain.Entities.Gallery.GalleryPhoto> GalleryPhotos { get; set; }
        public DbSet<Byohar.Domain.Entities.Notifications.GuestNotification> GuestNotifications { get; set; }
        public DbSet<Byohar.Domain.Entities.Billing.Plan> Plans { get; set; }
        public DbSet<Byohar.Domain.Entities.Billing.SubscriptionPayment> SubscriptionPayments { get; set; }
        public DbSet<Byohar.Domain.Entities.Billing.UpgradeRequest> UpgradeRequests { get; set; }
        public DbSet<Byohar.Domain.Entities.Admin.AdminAuditLog> AdminAuditLogs { get; set; }
        public DbSet<Byohar.Domain.Entities.Invitations.InvitationTemplate> InvitationTemplates { get; set; }
        public DbSet<Byohar.Domain.Entities.Invitations.DesignVersion> DesignVersions { get; set; }
        public DbSet<Byohar.Domain.Entities.Invitations.DesignFont> DesignFonts { get; set; }
        public DbSet<Byohar.Domain.Entities.Invitations.CardText> CardTexts { get; set; }
        public DbSet<Byohar.Domain.Entities.Invitations.CardSymbol> CardSymbols { get; set; }
        public DbSet<Byohar.Domain.Entities.Tenant.TenantFeatureSetting> TenantFeatureSettings { get; set; }
        public DbSet<Byohar.Domain.Entities.Backup.DriveConnection> DriveConnections { get; set; }
        public DbSet<Byohar.Domain.Entities.Backup.DrivePhotoCopy> DrivePhotoCopies { get; set; }

        public DbSet<Byohar.Domain.Entities.PrintOrders.PrintOrderEvent> PrintOrderEvents { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.OrderProblem> OrderProblems { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.DeliveryPlan> DeliveryPlans { get; set; }
        public DbSet<Byohar.Domain.Entities.HelpDesk.HelpDeskSettings> HelpDesk { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.PrintSettings> PrintSettings { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.PrintPrice> PrintPrices { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.BookShop> BookShop { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.BookEdition> BookEditions { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.PrintOrder> PrintOrders { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.PrintOrderFile> PrintOrderFiles { get; set; }
        public DbSet<Byohar.Domain.Entities.PrintOrders.PrintPayment> PrintPayments { get; set; }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            foreach (var entry in ChangeTracker.Entries().Where(e =>
                (e.Entity is Event or Guest or Address or ShagunEntry or ShagunGift or GiftItem or GuestMember or Byohar.Domain.Entities.Gallery.GalleryPhoto or Byohar.Domain.Entities.Notifications.GuestNotification) &&
                (e.State == EntityState.Added || e.State == EntityState.Modified)))
            {
                var tenantId = GetTenantId()
                    ?? throw new InvalidOperationException("An authenticated wedding owner is required.");
                var audit = (IAuditableEntity)entry.Entity;
                if (entry.State == EntityState.Added)
                {
                    audit.TenantId = tenantId;
                    entry.Property("TenantId").CurrentValue = tenantId;
                    audit.CreatedOn = _dateTimeService.NowUtc;
                    audit.CreatedBy = _currentUserService.UserId ?? string.Empty;
                }
                else
                {
                    if (!Equals(entry.Property("TenantId").OriginalValue, tenantId))
                        throw new InvalidOperationException("This record belongs to another owner.");
                    entry.Property("TenantId").CurrentValue = tenantId;
                    audit.LastModifiedOn = _dateTimeService.NowUtc;
                    audit.LastModifiedBy = _currentUserService.UserId;
                }
            }
            return SaveAndInvalidateCacheAsync(cancellationToken);
        }

        /// <summary>
        /// Saves, then clears the cache of every wedding whose data changed in this save,
        /// so cached reports and lists never show stale data after a write.
        /// </summary>
        private async Task<int> SaveAndInvalidateCacheAsync(CancellationToken cancellationToken)
        {
            var changedTenants = new HashSet<Guid>();
            foreach (var entry in ChangeTracker.Entries())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                    continue;

                if (entry.Entity is Tenant tenant)
                {
                    changedTenants.Add(tenant.Id);
                }
                else if (entry.Entity is Event or Guest or Address or ShagunEntry or ShagunGift or GiftItem or GuestMember
                         or Byohar.Domain.Entities.Gallery.GalleryPhoto
                         or Byohar.Domain.Entities.Notifications.GuestNotification)
                {
                    var tenantId = entry.State == EntityState.Deleted
                        ? entry.Property("TenantId").OriginalValue
                        : entry.Property("TenantId").CurrentValue;
                    if (tenantId is Guid id && id != Guid.Empty) changedTenants.Add(id);
                }
            }

            var saved = await base.SaveChangesAsync(cancellationToken);

            foreach (var tenantId in changedTenants)
                await _tenantCache.InvalidateAsync(tenantId, CancellationToken.None);

            return saved;
        }



        //public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = new())
        //{
        //    var tenantId = GetTenantId();

        //    if (tenantId.HasValue)
        //    {
        //        foreach (var entry in ChangeTracker.Entries().Where(e => e.State == EntityState.Added))
        //        {
        //            var tenantIdProperty = entry.Entity.GetType().GetProperty("TenantId");
        //            if (tenantIdProperty != null && tenantIdProperty.CanWrite)
        //                tenantIdProperty.SetValue(entry.Entity, tenantId.Value);
        //        }
        //    }

        //    //var changedEntities = ChangeTracker.Entries<IAuditableEntity>().ToList();

        //    //foreach (var entry in changedEntities)
        //    //{
        //    //    foreach (var property in entry.Properties)
        //    //    {
        //    //        if (property.Metadata.ClrType == typeof(DateTime) || property.Metadata.ClrType == typeof(DateTime?))
        //    //        {
        //    //            if (property.CurrentValue is DateTime dateTimeValue)
        //    //            {
        //    //                var offset = GetTimezoneOffset();
        //    //                property.CurrentValue = SafeConvertToUtc(dateTimeValue, offset);
        //    //            }
        //    //        }
        //    //    }

        //    //    if (entry.Entity is IFullAuditableEntity fullAuditableEntity && fullAuditableEntity.IsDeleted && entry.State != EntityState.Deleted)
        //    //    {
        //    //        fullAuditableEntity.DeletedOn = _dateTimeService.NowUtc;
        //    //        fullAuditableEntity.DeletedBy = _currentUserService.UserId;

        //    //        continue;
        //    //    }

        //    //    switch (entry.State)
        //    //    {
        //    //        case EntityState.Added:
        //    //            entry.Entity.CreatedOn = _dateTimeService.NowUtc;
        //    //            entry.Entity.CreatedBy = _currentUserService.UserId ?? string.Empty;
        //    //            break;

        //    //        case EntityState.Modified:
        //    //            entry.Entity.LastModifiedOn = _dateTimeService.NowUtc;
        //    //            entry.Entity.LastModifiedBy = _currentUserService.UserId;
        //    //            break;
        //    //    }
        //    //}

        //    if (_currentUserService.UserId == null)
        //    {
        //        return await base.SaveChangesAsync(cancellationToken);
        //    }

        //}

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.ConfigureByohar();
        }

        private TimeSpan GetTimezoneOffset()
        {
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext != null && httpContext.Items.ContainsKey("TimezoneOffset"))
            {
                var offsetValue = httpContext.Items["TimezoneOffset"]?.ToString();
                if (double.TryParse(offsetValue, out var offset))
                    return TimeSpan.FromHours(offset);
            }
            return TimeSpan.Zero;
        }

        private static DateTime SafeConvertToUtc(DateTime dateTime, TimeSpan offset)
        {
            DateTime result;
            try
            {
                if (dateTime.Kind == DateTimeKind.Utc)
                {
                    return dateTime;
                }

                result = DateTime.SpecifyKind(dateTime - offset, DateTimeKind.Utc);
            }
            catch (ArgumentOutOfRangeException)
            {
                result = dateTime.Kind == DateTimeKind.Utc ? dateTime : dateTime.ToUniversalTime();
            }
            return result;
        }

        private Guid? GetTenantId()
        {
            if (_httpContextAccessor.HttpContext?.Items?.TryGetValue("TenantId", out object tenantIdValue) ?? false)
            {
                if (Guid.TryParse(tenantIdValue?.ToString(), out Guid guidValue))
                {
                    return guidValue;
                }
            }

            return null;
        }
    }
}
