using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddQrInviteAndGuestCard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InviteCode",
                table: "Tenants",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CardCode",
                table: "Guests",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InvitedByGuestId",
                table: "Guests",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SelfRegistered",
                table: "Guests",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Tenants_InviteCode",
                table: "Tenants",
                column: "InviteCode",
                unique: true,
                filter: "[InviteCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Guests_CardCode",
                table: "Guests",
                column: "CardCode",
                unique: true,
                filter: "[CardCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Guests_InvitedByGuestId",
                table: "Guests",
                column: "InvitedByGuestId");

            migrationBuilder.AddForeignKey(
                name: "FK_Guests_Guests_InvitedByGuestId",
                table: "Guests",
                column: "InvitedByGuestId",
                principalTable: "Guests",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Guests_Guests_InvitedByGuestId",
                table: "Guests");

            migrationBuilder.DropIndex(
                name: "IX_Tenants_InviteCode",
                table: "Tenants");

            migrationBuilder.DropIndex(
                name: "IX_Guests_CardCode",
                table: "Guests");

            migrationBuilder.DropIndex(
                name: "IX_Guests_InvitedByGuestId",
                table: "Guests");

            migrationBuilder.DropColumn(
                name: "InviteCode",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CardCode",
                table: "Guests");

            migrationBuilder.DropColumn(
                name: "InvitedByGuestId",
                table: "Guests");

            migrationBuilder.DropColumn(
                name: "SelfRegistered",
                table: "Guests");
        }
    }
}
