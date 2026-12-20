using Byohar.Domain.Entities.Shagun;
using Byohar.Domain.Entities.Addresses;
using Byohar.Domain.Entities.Guests;
using Byohar.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Byohar.Persistence.Extensions
{
    public static class DbContextModelCreatingExtension
    {
        public static void ConfigureByohar(this ModelBuilder builder)
        {
            foreach (var property in builder.Model.GetEntityTypes()

            .SelectMany(t => t.GetProperties())
            .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
            {
                property.SetColumnType("decimal(18,2)");
            }

            foreach (var property in builder.Model.GetEntityTypes()
                .SelectMany(t => t.GetProperties())
                .Where(p => p.Name is "LastModifiedBy" or "CreatedBy" or "DeletedBy"))
            {
                property.SetColumnType("nvarchar(128)");
            }

            #region UserAndRoles

            builder.Entity<RolePermission>(b =>
            {
                b.ToTable("RolePermissions");

                b.HasOne(x => x.Role).WithMany(x => x.RolePermissions).HasForeignKey(x => x.RoleId);
            });

            builder.Entity<UserPermission>().ToTable("UserPermissions");

            builder.Entity<UserRole>(b =>
            {
                b.ToTable("UserRoles");

                b.HasOne(x => x.Role).WithMany(x => x.UserRoles).HasForeignKey(x => x.RoleId);
                b.HasOne(x => x.User).WithMany(x => x.UserRoles).HasForeignKey(x => x.UserId);
            });

            builder.Entity<Permission>(b =>
            {
                b.ToTable("Permissions");

                b.HasIndex(c => c.Group);
            });

            builder.Entity<UserLoginDeviceHistory>(b =>
            {
                b.ToTable("UserLoginDeviceHistories");

                b.HasIndex(c => c.UserId);

                b.HasOne(x => x.User).WithMany(x => x.LoginDeviceHistories).HasForeignKey(x => x.UserId);
            });

            #endregion

         
            #region Address


            builder.Entity<Address>(b =>
            {
                b.ToTable("Addresses");

                b.HasKey(x => x.Id);

                b.Property(x => x.AddressLine1)
                    .HasMaxLength(250);

                b.Property(x => x.AddressLine2)
                    .HasMaxLength(250);

                b.Property(x => x.City)
                    .HasMaxLength(100);

                b.Property(x => x.State)
                    .HasMaxLength(100);

                b.Property(x => x.PinCode)
                    .HasMaxLength(20);

                b.Property(x => x.Country)
                    .HasMaxLength(100)
                    .HasDefaultValue("India");
            });

            #endregion

            #region Guest

            builder.Entity<Guest>(b =>
            {









                b.ToTable("Guests");

                b.Property(x => x.CardCode).HasMaxLength(32);
                b.HasIndex(x => x.CardCode).IsUnique().HasFilter("[CardCode] IS NOT NULL");
                b.HasOne(x => x.InvitedBy)
                    .WithMany()
                    .HasForeignKey(x => x.InvitedByGuestId)
                    .OnDelete(DeleteBehavior.NoAction);

                b.HasKey(x => x.Id);

                b.Property(x => x.FirstName)
                    .HasMaxLength(150)
                    .IsRequired();

                b.Property(x => x.LastName)
                    .HasMaxLength(150);

                b.Property(x => x.MobileNumber)
                    .HasMaxLength(20);

                b.Property(x => x.Relation)
                    .HasMaxLength(100);

                b.Property(x => x.TotalMembers)
                    .HasDefaultValue(1);

                b.Property(x => x.IsActive)
                    .HasDefaultValue(true);

                b.HasIndex(x => x.EventId);

                b.HasIndex(x => x.MobileNumber);

                b.HasOne(x => x.Address)
                    .WithMany()
                    .HasForeignKey(x => x.AddressId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

#endregion

            builder.Entity<Byohar.Domain.Entities.Tenant.Tenant>(b =>
            {
                b.Property(x => x.InviteCode).HasMaxLength(32);
                b.HasIndex(x => x.InviteCode).IsUnique().HasFilter("[InviteCode] IS NOT NULL");
            });

            builder.Entity<Byohar.Domain.Entities.Notifications.GuestNotification>(b =>
            {
                b.ToTable("GuestNotifications");
                b.HasKey(x => x.Id);
                b.Property(x => x.Title).HasMaxLength(200).IsRequired();
                b.Property(x => x.Body).HasMaxLength(1000).IsRequired();
                b.Property(x => x.DedupeKey).HasMaxLength(120).IsRequired();
                b.HasIndex(x => new { x.TenantId, x.DedupeKey }).IsUnique();
                b.HasIndex(x => x.GuestId);
                b.HasOne(x => x.Guest)
                    .WithMany()
                    .HasForeignKey(x => x.GuestId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<Byohar.Domain.Entities.Tenant.Tenant>(b =>
            {
                b.Property(x => x.ThankYouTemplate).HasMaxLength(600);
                b.Property(x => x.SuspendedReason).HasMaxLength(300);
                b.HasOne<Byohar.Domain.Entities.Billing.Plan>()
                    .WithMany()
                    .HasForeignKey(x => x.PlanId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<Byohar.Domain.Entities.Billing.Plan>(b =>
            {
                b.ToTable("Plans");
                b.HasKey(x => x.Id);
                b.Property(x => x.Code).HasMaxLength(40).IsRequired();
                b.HasIndex(x => x.Code).IsUnique();
                b.Property(x => x.Name).HasMaxLength(80).IsRequired();
                b.Property(x => x.PriceInr).HasPrecision(12, 2);
                // Starting plans. Prices are placeholders: the platform admin changes them in the app.
                b.HasData(
                    new Byohar.Domain.Entities.Billing.Plan
                    {
                        Id = Byohar.Domain.Entities.Billing.PlanIds.Trial, Code = "trial", Name = "Free trial",
                        PriceInr = 0, DurationDays = 14, MaxFamilies = 25, MaxPhotos = 50,
                        IsTrial = true, IsActive = true, SortOrder = 0,
                    },
                    new Byohar.Domain.Entities.Billing.Plan
                    {
                        Id = Byohar.Domain.Entities.Billing.PlanIds.Silver, Code = "silver", Name = "Silver",
                        PriceInr = 2999, DurationDays = 180, MaxFamilies = 300, MaxPhotos = 2000,
                        IsActive = true, SortOrder = 1,
                    },
                    new Byohar.Domain.Entities.Billing.Plan
                    {
                        Id = Byohar.Domain.Entities.Billing.PlanIds.Gold, Code = "gold", Name = "Gold",
                        PriceInr = 5999, DurationDays = 365, MaxFamilies = null, MaxPhotos = null,
                        IsActive = true, SortOrder = 2,
                    });
            });

            builder.Entity<Byohar.Domain.Entities.Billing.SubscriptionPayment>(b =>
            {
                b.ToTable("SubscriptionPayments");
                b.HasKey(x => x.Id);
                b.Property(x => x.AmountInr).HasPrecision(12, 2);
                b.Property(x => x.Reference).HasMaxLength(120);
                b.Property(x => x.Note).HasMaxLength(300);
                b.Property(x => x.RecordedBy).HasMaxLength(256);
                b.HasIndex(x => x.TenantId);
                b.HasIndex(x => x.PaidOn);
                b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<Byohar.Domain.Entities.Billing.UpgradeRequest>(b =>
            {
                b.ToTable("UpgradeRequests");
                b.HasKey(x => x.Id);
                b.Property(x => x.Note).HasMaxLength(300);
                b.HasIndex(x => new { x.Status, x.CreatedOn });
                b.HasIndex(x => x.TenantId);
                b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<Byohar.Domain.Entities.Admin.AdminAuditLog>(b =>
            {
                b.ToTable("AdminAuditLogs");
                b.HasKey(x => x.Id);
                b.Property(x => x.AdminEmail).HasMaxLength(256).IsRequired();
                b.Property(x => x.Action).HasMaxLength(64).IsRequired();
                b.Property(x => x.TargetType).HasMaxLength(32).IsRequired();
                b.Property(x => x.TargetName).HasMaxLength(200);
                b.Property(x => x.Detail).HasMaxLength(500);
                b.Property(x => x.IpAddress).HasMaxLength(64);
                b.HasIndex(x => x.OccurredOn);
                b.HasIndex(x => new { x.TargetType, x.TargetId });
            });

            builder.Entity<Byohar.Domain.Entities.Gallery.GalleryPhoto>(b =>
            {
                b.ToTable("GalleryPhotos");
                b.HasKey(x => x.Id);
                b.Property(x => x.Caption).HasMaxLength(300);
                b.Property(x => x.FileName).HasMaxLength(64).IsRequired();
                b.Property(x => x.ThumbFileName).HasMaxLength(64).IsRequired();
                b.Property(x => x.UploaderName).HasMaxLength(200);
                b.HasIndex(x => new { x.TenantId, x.Album });
                b.HasOne(x => x.UploadedByGuest)
                    .WithMany()
                    .HasForeignKey(x => x.UploadedByGuestId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            #region Shagun

            builder.Entity<ShagunEntry>(b =>
            {
                b.ToTable("ShagunEntries");
                b.HasKey(x => x.Id);
                b.Property(x => x.CashAmount).HasPrecision(18, 2);
                b.Property(x => x.Gifts).HasMaxLength(500);
                b.Property(x => x.Notes).HasMaxLength(500);
                b.HasIndex(x => x.GuestId);
                b.HasIndex(x => x.TenantId);
                b.HasOne(x => x.Guest)
                    .WithMany()
                    .HasForeignKey(x => x.GuestId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            #endregion



          

            foreach (var entityType in builder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
                    {
                        var converter = new ValueConverter<DateTime, DateTime>(
                            v => v,
                            v => DateTime.SpecifyKind(v, DateTimeKind.Utc)
                        );
                        property.SetValueConverter(converter);
                    }
                }
            }
        }
    }
}