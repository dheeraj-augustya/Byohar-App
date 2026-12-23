using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddDesignSymbols : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AllowedSymbolIds",
                table: "InvitationTemplates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DefaultSymbolId",
                table: "InvitationTemplates",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefaultTop",
                table: "InvitationTemplates",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_InvitationTemplates_DefaultSymbolId",
                table: "InvitationTemplates",
                column: "DefaultSymbolId");

            migrationBuilder.AddForeignKey(
                name: "FK_InvitationTemplates_CardSymbols_DefaultSymbolId",
                table: "InvitationTemplates",
                column: "DefaultSymbolId",
                principalTable: "CardSymbols",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InvitationTemplates_CardSymbols_DefaultSymbolId",
                table: "InvitationTemplates");

            migrationBuilder.DropIndex(
                name: "IX_InvitationTemplates_DefaultSymbolId",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "AllowedSymbolIds",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "DefaultSymbolId",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "DefaultTop",
                table: "InvitationTemplates");
        }
    }
}
