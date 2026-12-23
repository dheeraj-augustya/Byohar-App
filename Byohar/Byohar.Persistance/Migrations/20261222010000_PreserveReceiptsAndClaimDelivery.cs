using Microsoft.EntityFrameworkCore.Migrations;

namespace Byohar.Persistance.Migrations;

public partial class PreserveReceiptsAndClaimDelivery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("InvitationClaimId", "Guests", nullable: true);
        migrationBuilder.AddColumn<Guid>("DeliveryClaimId", "GuestNotifications", nullable: true);
        migrationBuilder.AddColumn<Guid>("ReceiptEventId", "ShagunEntries", nullable: true);
        // Existing records only have the current ceremony available.
        migrationBuilder.Sql("""
            EXEC(N'UPDATE s SET ReceiptEventId = g.EventId
            FROM ShagunEntries AS s JOIN Guests AS g ON s.GuestId = g.Id AND s.TenantId = g.TenantId;
            IF EXISTS (SELECT 1 FROM ShagunEntries WHERE ReceiptEventId IS NULL)
                THROW 51001, ''Resolve orphan Shagun entries before migrating.'', 1;');
            """);
        migrationBuilder.AlterColumn<Guid>("ReceiptEventId", "ShagunEntries", nullable: false,
            oldClrType: typeof(Guid), oldNullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("ReceiptEventId", "ShagunEntries");
        migrationBuilder.DropColumn("DeliveryClaimId", "GuestNotifications");
        migrationBuilder.DropColumn("InvitationClaimId", "Guests");
    }
}
