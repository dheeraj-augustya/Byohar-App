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

                b.Property(x => x.InvitationClaimId).IsConcurrencyToken();
                b.Property(x => x.InvitationSentOn).IsConcurrencyToken();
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

            #region Invitations

            builder.Entity<Byohar.Domain.Entities.Events.Event>(b =>
            {
                b.Property(x => x.StartTime).HasColumnType("time(0)");
                b.Property(x => x.MapUrl).HasMaxLength(1000);
                b.Property(x => x.TitleHi).HasMaxLength(120);
                b.Property(x => x.LocationHi).HasMaxLength(200);
                b.Property(x => x.DescriptionHi).HasMaxLength(1000);
            });

            builder.Entity<Byohar.Domain.Entities.Guests.Guest>(b =>
            {
                b.Property(x => x.NameHi).HasMaxLength(200);
            });

            builder.Entity<Byohar.Domain.Entities.Invitations.CardText>(b =>
            {
                b.ToTable("CardTexts");
                b.HasKey(x => x.Key);
                b.Property(x => x.Key).HasMaxLength(40);
                b.Property(x => x.English).HasMaxLength(500).IsRequired();
                b.Property(x => x.Hindi).HasMaxLength(500).IsRequired();
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
            });

            builder.Entity<Byohar.Domain.Entities.Invitations.HindiWord>(b =>
            {
                b.ToTable("HindiWords");
                b.HasKey(x => x.English);
                b.Property(x => x.English).HasMaxLength(60);
                b.Property(x => x.Hindi).HasMaxLength(100).IsRequired();
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
            });

            builder.Entity<Byohar.Domain.Entities.Invitations.CardSymbol>(b =>
            {
                b.ToTable("CardSymbols");
                b.HasKey(x => x.Id);
                b.Property(x => x.NameEn).HasMaxLength(60).IsRequired();
                b.Property(x => x.NameHi).HasMaxLength(60).IsRequired();
                b.Property(x => x.BlessingHi).HasMaxLength(60);
                b.Property(x => x.BlessingEn).HasMaxLength(60);
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
            });

            builder.Entity<Byohar.Domain.Entities.Invitations.InvitationTemplate>(b =>
            {
                b.ToTable("InvitationTemplates");
                b.HasOne<Byohar.Domain.Entities.Invitations.CardSymbol>().WithMany().HasForeignKey(x => x.DefaultSymbolId).OnDelete(DeleteBehavior.Restrict);
                b.HasKey(x => x.Id);
                b.Property(x => x.Name).HasMaxLength(80).IsRequired();
                b.Property(x => x.Description).HasMaxLength(300);
                b.Property(x => x.Category).HasMaxLength(40);
                b.Property(x => x.AccentColor).HasMaxLength(7).IsRequired();
                b.Property(x => x.CoverImageUrl).HasMaxLength(500);
                b.Property(x => x.MessageTemplate).HasMaxLength(1500).IsRequired();
                b.Property(x => x.MessageTemplateHi).HasMaxLength(1500);
                b.Property(x => x.Kind).HasDefaultValue(Byohar.Domain.Entities.Invitations.DesignKind.Invitation);
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
                // nvarchar(max): designs can be large.
                b.Property(x => x.Html).IsRequired();
                b.Property(x => x.Css).IsRequired();
                b.Property(x => x.Script).IsRequired();
                b.Property(x => x.CompiledScript).IsRequired();
                // One default per kind (an invitation card and a Shagun book).
                b.HasIndex(x => new { x.Kind, x.IsDefault }).IsUnique().HasFilter("[IsDefault] = 1");
                b.HasIndex(x => new { x.Kind, x.IsActive, x.SortOrder });
            });

            builder.Entity<Byohar.Domain.Entities.Invitations.InvitationTemplate>().Property(x => x.DraftBy).HasMaxLength(256);

            builder.Entity<Byohar.Domain.Entities.Invitations.DesignVersion>(b =>
            {
                b.ToTable("DesignVersions");
                b.HasKey(x => x.Id);
                b.Property(x => x.ContentJson).IsRequired();
                b.Property(x => x.PublishedBy).HasMaxLength(256);
                b.HasIndex(x => new { x.DesignId, x.Number }).IsUnique();
                // No foreign key: a version somebody ordered stays when its design is deleted.
            });

            builder.Entity<Byohar.Domain.Entities.Invitations.DesignFont>(b =>
            {
                b.ToTable("DesignFonts");
                b.HasKey(x => x.Id);
                b.Property(x => x.Family).HasMaxLength(60).IsRequired();
                b.Property(x => x.FileName).HasMaxLength(60).IsRequired();
                b.Property(x => x.License).HasMaxLength(300).IsRequired();
                b.Property(x => x.AddedBy).HasMaxLength(256);
                b.HasIndex(x => new { x.Family, x.WeightFrom, x.Italic }).IsUnique();
            });

            builder.Entity<Byohar.Domain.Entities.Tenant.Tenant>(b =>
            {
                b.Property(x => x.AutoSendInvitations).HasDefaultValue(true);
                b.Property(x => x.NameHi).HasMaxLength(200);
                b.Property(x => x.HostFamily).HasMaxLength(80);
                b.Property(x => x.HostFamilyHi).HasMaxLength(80);
                b.Property(x => x.CardLineEn).HasMaxLength(60);
                b.Property(x => x.CardLineHi).HasMaxLength(60);
                b.Property(x => x.SealText).HasMaxLength(24);
                b.HasOne<Byohar.Domain.Entities.Invitations.CardSymbol>().WithMany().HasForeignKey(x => x.CardSymbolId).OnDelete(DeleteBehavior.Restrict);
                b.Property(x => x.Contact).HasMaxLength(80);
                // Deleting a design moves its weddings back to the default design (done in code).
                b.HasOne<Byohar.Domain.Entities.Invitations.InvitationTemplate>()
                    .WithMany()
                    .HasForeignKey(x => x.InvitationTemplateId)
                    .OnDelete(DeleteBehavior.SetNull);
                b.HasOne<Byohar.Domain.Entities.Invitations.InvitationTemplate>()
                    .WithMany()
                    .HasForeignKey(x => x.ShagunBookTemplateId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            builder.Entity<Byohar.Domain.Entities.Notifications.GuestNotification>(b =>
            {
                b.Property(x => x.DeliveryClaimId).IsConcurrencyToken();
                b.Property(x => x.DeliveredOn).IsConcurrencyToken();
                b.Property(x => x.DeliveryError).HasMaxLength(300);
            });

            builder.Entity<Byohar.Domain.Entities.Tenant.TenantFeatureSetting>(b =>
            {
                b.ToTable("TenantFeatureSettings");
                b.HasKey(x => x.Id);
                b.Property(x => x.Feature).HasMaxLength(40).IsRequired();
                b.Property(x => x.Reason).HasMaxLength(300);
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
                b.HasIndex(x => new { x.TenantId, x.Feature }).IsUnique();
            });

            builder.Entity<Byohar.Domain.Entities.Backup.DriveConnection>(b =>
            {
                b.ToTable("DriveConnections");
                b.HasKey(x => x.TenantId);
                b.Property(x => x.GoogleEmail).HasMaxLength(256).IsRequired();
                b.Property(x => x.ProtectedRefreshToken).IsRequired();
                b.Property(x => x.FolderId).HasMaxLength(128);
                b.Property(x => x.PhotosFolderId).HasMaxLength(128);
                b.Property(x => x.LastBackupError).HasMaxLength(500);
                b.Property(x => x.LastBackupFileUrl).HasMaxLength(500);
                b.HasOne<Byohar.Domain.Entities.Tenant.Tenant>().WithOne().HasForeignKey<Byohar.Domain.Entities.Backup.DriveConnection>(x => x.TenantId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<Byohar.Domain.Entities.Backup.DrivePhotoCopy>(b =>
            {
                b.ToTable("DrivePhotoCopies");
                b.HasKey(x => x.Id);
                b.Property(x => x.DriveFileId).HasMaxLength(128).IsRequired();
                b.HasIndex(x => new { x.TenantId, x.PhotoId }).IsUnique();
            });

            #endregion

            #region Help Desk

            builder.Entity<Byohar.Domain.Entities.HelpDesk.HelpDeskSettings>(b =>
            {
                b.ToTable("HelpDesk");
                b.HasKey(x => x.Id);
                b.Property(x => x.Id).ValueGeneratedNever();
                b.Property(x => x.WhatsAppNumber).HasMaxLength(10);
                b.Property(x => x.HoursEn).HasMaxLength(80);
                b.Property(x => x.HoursHi).HasMaxLength(80);
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
                b.HasData(new Byohar.Domain.Entities.HelpDesk.HelpDeskSettings { Id = Byohar.Domain.Entities.HelpDesk.HelpDeskSettings.OnlyId });
            });

            #endregion

            #region Printed cards

            builder.Entity<Byohar.Domain.Entities.PrintOrders.PrintSettings>(b =>
            {
                b.ToTable("PrintSettings");
                b.HasKey(x => x.Id);
                b.Property(x => x.Id).ValueGeneratedNever();
                b.Property(x => x.DeliveryChargeInr).HasPrecision(12, 2);
                b.Property(x => x.GstPercent).HasPrecision(5, 2);
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
                // Starting values, with selling off. The admin changes them on "Print prices".
                b.HasData(new Byohar.Domain.Entities.PrintOrders.PrintSettings
                {
                    Id = Byohar.Domain.Entities.PrintOrders.PrintSettings.OnlyId, SellingOn = false, MinQuantity = 100, QuantityStep = 50,
                    DeliveryChargeInr = 0, DeliveryDays = 10, PricesIncludeGst = true, GstPercent = 18,
                });
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.PrintPrice>(b =>
            {
                b.ToTable("PrintPrices");
                b.HasKey(x => x.Id);
                b.Property(x => x.PricePerCardInr).HasPrecision(12, 2);
                b.HasIndex(x => new { x.Finish, x.QuantityFrom }).IsUnique();
                b.HasData(
                    new Byohar.Domain.Entities.PrintOrders.PrintPrice { Id = new Guid("7c1d0000-0000-4000-8000-000000000001"), Finish = Byohar.Domain.Entities.PrintOrders.PrintFinish.Standard, QuantityFrom = 100, PricePerCardInr = 80, IsActive = true },
                    new Byohar.Domain.Entities.PrintOrders.PrintPrice { Id = new Guid("7c1d0000-0000-4000-8000-000000000002"), Finish = Byohar.Domain.Entities.PrintOrders.PrintFinish.Standard, QuantityFrom = 200, PricePerCardInr = 75, IsActive = true },
                    new Byohar.Domain.Entities.PrintOrders.PrintPrice { Id = new Guid("7c1d0000-0000-4000-8000-000000000003"), Finish = Byohar.Domain.Entities.PrintOrders.PrintFinish.Standard, QuantityFrom = 300, PricePerCardInr = 70, IsActive = true },
                    new Byohar.Domain.Entities.PrintOrders.PrintPrice { Id = new Guid("7c1d0000-0000-4000-8000-000000000004"), Finish = Byohar.Domain.Entities.PrintOrders.PrintFinish.GoldFoil, QuantityFrom = 100, PricePerCardInr = 180, IsActive = true },
                    new Byohar.Domain.Entities.PrintOrders.PrintPrice { Id = new Guid("7c1d0000-0000-4000-8000-000000000005"), Finish = Byohar.Domain.Entities.PrintOrders.PrintFinish.GoldFoil, QuantityFrom = 200, PricePerCardInr = 170, IsActive = true },
                    new Byohar.Domain.Entities.PrintOrders.PrintPrice { Id = new Guid("7c1d0000-0000-4000-8000-000000000006"), Finish = Byohar.Domain.Entities.PrintOrders.PrintFinish.GoldFoil, QuantityFrom = 300, PricePerCardInr = 150, IsActive = true });
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.BookShop>(b =>
            {
                b.ToTable("BookShop");
                b.HasKey(x => x.Id);
                b.Property(x => x.Id).ValueGeneratedNever();
                b.Property(x => x.PaymentFeePercent).HasPrecision(5, 2);
                b.Property(x => x.BleedMm).HasPrecision(5, 2);
                b.Property(x => x.BindingMm).HasPrecision(5, 2);
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
                // Nothing can be bought until the payment keys are on the server, whatever this says.
                b.HasData(new Byohar.Domain.Entities.PrintOrders.BookShop { Id = Byohar.Domain.Entities.PrintOrders.BookShop.OnlyId, SellingOn = true, PaymentFeePercent = 2 });
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.BookEdition>(b =>
            {
                b.ToTable("BookEditions");
                b.HasKey(x => x.Id);
                b.Property(x => x.NameEn).HasMaxLength(80).IsRequired();
                b.Property(x => x.NameHi).HasMaxLength(80).IsRequired();
                b.Property(x => x.DescriptionEn).HasMaxLength(500).IsRequired();
                b.Property(x => x.DescriptionHi).HasMaxLength(500).IsRequired();
                b.Property(x => x.GstPercent).HasPrecision(5, 2);
                b.Property(x => x.PriceInr).HasPrecision(12, 2);
                b.Property(x => x.ExtraPageInr).HasPrecision(12, 2);
                b.Property(x => x.CoverBleedMm).HasPrecision(5, 2);
                b.Property(x => x.DeliveryInr).HasPrecision(12, 2);
                b.Property(x => x.MyCostInr).HasPrecision(12, 2);
                b.Property(x => x.CommissionInr).HasPrecision(12, 2);
                // Starting values. The admin changes them on "Book prices"; a new version of the app never overwrites them.
                b.HasData(
                    new Byohar.Domain.Entities.PrintOrders.BookEdition
                    {
                        Id = new Guid("7c1d0000-0000-4000-8000-000000000101"), SortOrder = 1, NameEn = "Basic softcover", NameHi = "बेसिक सॉफ़्ट कवर",
                        DescriptionEn = "Soft cover\nA4 colour pages", DescriptionHi = "सॉफ़्ट कवर\nA4 रंगीन पन्ने",
                        PriceInr = 1299, IncludedPages = 40, ExtraPageInr = 15, CommissionInr = 150, DeliveryInr = 0, DeliveryDays = 10,
                        GstPercent = 18, PricesIncludeGst = true, IsActive = true, SelectedFirst = false,
                    },
                    new Byohar.Domain.Entities.PrintOrders.BookEdition
                    {
                        Id = new Guid("7c1d0000-0000-4000-8000-000000000102"), SortOrder = 2, NameEn = "Premium hardcover", NameHi = "प्रीमियम हार्ड कवर",
                        DescriptionEn = "Strong hard cover\nA4 colour pages", DescriptionHi = "मज़बूत हार्ड कवर\nA4 रंगीन पन्ने",
                        PriceInr = 1999, IncludedPages = 40, ExtraPageInr = 15, CommissionInr = 250, DeliveryInr = 0, DeliveryDays = 10,
                        GstPercent = 18, PricesIncludeGst = true, IsActive = true, SelectedFirst = true,
                    },
                    new Byohar.Domain.Entities.PrintOrders.BookEdition
                    {
                        Id = new Guid("7c1d0000-0000-4000-8000-000000000103"), SortOrder = 3, NameEn = "Royal gold foil and box", NameHi = "रॉयल गोल्ड फ़ॉइल और बॉक्स",
                        DescriptionEn = "Hard cover with gold foil\nA4 colour pages\nGift box", DescriptionHi = "गोल्ड फ़ॉइल वाला हार्ड कवर\nA4 रंगीन पन्ने\nगिफ़्ट बॉक्स",
                        PriceInr = 3499, IncludedPages = 40, ExtraPageInr = 15, CommissionInr = 400, DeliveryInr = 0, DeliveryDays = 10,
                        GstPercent = 18, PricesIncludeGst = true, IsActive = true, SelectedFirst = false,
                    });
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.PrintOrder>(b =>
            {
                b.ToTable("PrintOrders");
                b.HasKey(x => x.Id);
                b.Property(x => x.Sequence).UseIdentityColumn();
                b.HasIndex(x => x.Sequence).IsUnique();
                b.Property(x => x.WeddingName).HasMaxLength(200).IsRequired();
                b.Property(x => x.DesignName).HasMaxLength(80).IsRequired();
                b.Property(x => x.EditionName).HasMaxLength(80);
                b.Property(x => x.EditionNameHi).HasMaxLength(80);
                foreach (var money in new[] { nameof(Byohar.Domain.Entities.PrintOrders.PrintOrder.BookPriceInr), nameof(Byohar.Domain.Entities.PrintOrders.PrintOrder.ExtraPageInr), nameof(Byohar.Domain.Entities.PrintOrders.PrintOrder.SubtotalInr), nameof(Byohar.Domain.Entities.PrintOrders.PrintOrder.DeliveryInr), nameof(Byohar.Domain.Entities.PrintOrders.PrintOrder.GstInr), nameof(Byohar.Domain.Entities.PrintOrders.PrintOrder.TotalInr) })
                    b.Property(money).HasPrecision(12, 2);
                b.Property(x => x.GstPercent).HasPrecision(5, 2);
                b.Property(x => x.DeliveryName).HasMaxLength(100).IsRequired();
                b.Property(x => x.DeliveryMobile).HasMaxLength(10).IsRequired();
                b.Property(x => x.DeliveryAddress).HasMaxLength(500).IsRequired();
                b.Property(x => x.DeliveryPin).HasMaxLength(6).IsRequired();
                b.Property(x => x.DeliveryHouse).HasMaxLength(100);
                b.Property(x => x.DeliveryArea).HasMaxLength(180);
                b.Property(x => x.DeliveryLandmark).HasMaxLength(80);
                b.Property(x => x.DeliveryCity).HasMaxLength(80);
                b.Property(x => x.DeliveryState).HasMaxLength(50);
                b.Property(x => x.TrackingNumber).HasMaxLength(100);
                b.Property(x => x.StatusUpdatedBy).HasMaxLength(256);
                b.Property(x => x.StepDays).HasMaxLength(40);
                b.Property(x => x.CourierName).HasMaxLength(60);
                b.Property(x => x.TrackingUrl).HasMaxLength(500);
                b.HasMany(x => x.Problems).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
                b.HasMany(x => x.Events).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
                // No foreign key to the wedding: a paid order is kept for the accounts when an owner deletes theirs.
                b.HasIndex(x => new { x.TenantId, x.RequestId }).IsUnique();
                b.HasIndex(x => new { x.Status, x.PaidOn });
                b.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
                b.HasMany(x => x.Payments).WithOne(x => x.Order).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.PrintOrderEvent>(b =>
            {
                b.ToTable("PrintOrderEvents");
                b.HasKey(x => x.Id);
                b.Property(x => x.By).HasMaxLength(256).IsRequired();
                b.Property(x => x.Note).HasMaxLength(200);
                b.Property(x => x.NoteHi).HasMaxLength(200);
                b.HasIndex(x => new { x.OrderId, x.OccurredOn });
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.OrderProblem>(b =>
            {
                b.ToTable("OrderProblems");
                b.HasKey(x => x.Id);
                b.Property(x => x.Text).HasMaxLength(1000).IsRequired();
                b.Property(x => x.Photos).HasMaxLength(200).IsRequired();
                b.Property(x => x.SolvedBy).HasMaxLength(256);
                b.HasIndex(x => new { x.OrderId, x.RequestId }).IsUnique();
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.DeliveryPlan>(b =>
            {
                b.ToTable("DeliveryPlan");
                b.HasKey(x => x.Id);
                b.Property(x => x.Id).ValueGeneratedNever();
                b.Property(x => x.StepDays).HasMaxLength(40).IsRequired();
                b.Property(x => x.UpdatedBy).HasMaxLength(256);
                // Starting values. The admin changes them on "Delivery".
                b.HasData(new Byohar.Domain.Entities.PrintOrders.DeliveryPlan { Id = Byohar.Domain.Entities.PrintOrders.DeliveryPlan.OnlyId, StepDays = "0,1,2,5,6,9,10" });
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.PrintOrderItem>(b =>
            {
                b.ToTable("PrintOrderItems");
                b.HasKey(x => x.Id);
                b.Property(x => x.PricePerCardInr).HasPrecision(12, 2);
                b.Property(x => x.AmountInr).HasPrecision(12, 2);
                b.HasIndex(x => new { x.OrderId, x.Language }).IsUnique();
                b.HasMany(x => x.Files).WithOne().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.PrintOrderFile>(b =>
            {
                b.ToTable("PrintOrderFiles");
                b.HasKey(x => x.Id);
                b.HasIndex(x => new { x.ItemId, x.Kind }).IsUnique();
            });

            builder.Entity<Byohar.Domain.Entities.PrintOrders.PrintPayment>(b =>
            {
                b.ToTable("PrintPayments");
                b.HasKey(x => x.Id);
                b.Property(x => x.LinkId).HasMaxLength(64).IsRequired();
                b.HasIndex(x => x.LinkId).IsUnique();
                b.Property(x => x.Url).HasMaxLength(500).IsRequired();
                b.Property(x => x.PaymentId).HasMaxLength(64);
            });

            #endregion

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
                b.Property(x => x.GiftsHi).HasMaxLength(500);
                b.Property(x => x.NotesHi).HasMaxLength(500);
                b.HasIndex(x => x.GuestId);
                b.HasIndex(x => x.TenantId);
                b.HasOne(x => x.Guest)
                    .WithMany()
                    .HasForeignKey(x => x.GuestId)
                    .OnDelete(DeleteBehavior.Restrict);
                b.HasOne(x => x.GuestMember)
                    .WithMany()
                    .HasForeignKey(x => x.GuestMemberId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<GuestMember>(b =>
            {
                b.ToTable("GuestMembers");
                b.Property(x => x.Name).HasMaxLength(80);
                b.Property(x => x.NameHi).HasMaxLength(80);
                b.HasIndex(x => x.TenantId);
                b.HasOne(x => x.Guest).WithMany().HasForeignKey(x => x.GuestId).OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<GiftItem>(b =>
            {
                b.ToTable("GiftItems");
                b.Property(x => x.Name).HasMaxLength(80);
                b.Property(x => x.NameHi).HasMaxLength(80);
                b.Property(x => x.Ceremonies).HasMaxLength(200);
                b.HasIndex(x => x.TenantId);
            });

            builder.Entity<PlaceName>(b =>
            {
                b.ToTable("PlaceNames");
                b.HasKey(x => new { x.TenantId, x.Name });
                b.Property(x => x.Name).HasMaxLength(200);
                b.Property(x => x.NameHi).HasMaxLength(200).IsRequired();
            });

            builder.Entity<ShagunGift>(b =>
            {
                b.ToTable("ShagunGifts");
                b.Property(x => x.Name).HasMaxLength(80);
                b.Property(x => x.NameHi).HasMaxLength(80);
                b.HasIndex(x => x.TenantId);
                b.HasIndex(x => x.GiftItemId);
                b.HasOne(x => x.ShagunEntry).WithMany(x => x.GiftItems).HasForeignKey(x => x.ShagunEntryId).OnDelete(DeleteBehavior.Cascade);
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