using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddInvitationTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoSendInvitations",
                table: "Tenants",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InvitationTemplateId",
                table: "Tenants",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InvitationAttempts",
                table: "Guests",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "InvitationSentOn",
                table: "Guests",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeliveredOn",
                table: "GuestNotifications",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeliveryAttempts",
                table: "GuestNotifications",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryError",
                table: "GuestNotifications",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InvitationTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Category = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    AccentColor = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: false),
                    CoverImageUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Html = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Css = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Script = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CompiledScript = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MessageTemplate = table.Column<string>(type: "nvarchar(1500)", maxLength: 1500, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvitationTemplates", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tenants_InvitationTemplateId",
                table: "Tenants",
                column: "InvitationTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_InvitationTemplates_IsActive_SortOrder",
                table: "InvitationTemplates",
                columns: new[] { "IsActive", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_InvitationTemplates_IsDefault",
                table: "InvitationTemplates",
                column: "IsDefault",
                unique: true,
                filter: "[IsDefault] = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_Tenants_InvitationTemplates_InvitationTemplateId",
                table: "Tenants",
                column: "InvitationTemplateId",
                principalTable: "InvitationTemplates",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tenants_InvitationTemplates_InvitationTemplateId",
                table: "Tenants");

            migrationBuilder.DropTable(
                name: "InvitationTemplates");

            migrationBuilder.DropIndex(
                name: "IX_Tenants_InvitationTemplateId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "AutoSendInvitations",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "InvitationTemplateId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "InvitationAttempts",
                table: "Guests");

            migrationBuilder.DropColumn(
                name: "InvitationSentOn",
                table: "Guests");

            migrationBuilder.DropColumn(
                name: "DeliveredOn",
                table: "GuestNotifications");

            migrationBuilder.DropColumn(
                name: "DeliveryAttempts",
                table: "GuestNotifications");

            migrationBuilder.DropColumn(
                name: "DeliveryError",
                table: "GuestNotifications");
        }
    }
}
