using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddShagunBookDesigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InvitationTemplates_IsActive_SortOrder",
                table: "InvitationTemplates");

            migrationBuilder.DropIndex(
                name: "IX_InvitationTemplates_IsDefault",
                table: "InvitationTemplates");

            migrationBuilder.AddColumn<Guid>(
                name: "ShagunBookTemplateId",
                table: "Tenants",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "InvitationTemplates",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Tenants_ShagunBookTemplateId",
                table: "Tenants",
                column: "ShagunBookTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_InvitationTemplates_Kind_IsActive_SortOrder",
                table: "InvitationTemplates",
                columns: new[] { "Kind", "IsActive", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_InvitationTemplates_Kind_IsDefault",
                table: "InvitationTemplates",
                columns: new[] { "Kind", "IsDefault" },
                unique: true,
                filter: "[IsDefault] = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_Tenants_InvitationTemplates_ShagunBookTemplateId",
                table: "Tenants",
                column: "ShagunBookTemplateId",
                principalTable: "InvitationTemplates",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tenants_InvitationTemplates_ShagunBookTemplateId",
                table: "Tenants");

            migrationBuilder.DropIndex(
                name: "IX_Tenants_ShagunBookTemplateId",
                table: "Tenants");

            migrationBuilder.DropIndex(
                name: "IX_InvitationTemplates_Kind_IsActive_SortOrder",
                table: "InvitationTemplates");

            migrationBuilder.DropIndex(
                name: "IX_InvitationTemplates_Kind_IsDefault",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "ShagunBookTemplateId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "InvitationTemplates");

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
        }
    }
}
