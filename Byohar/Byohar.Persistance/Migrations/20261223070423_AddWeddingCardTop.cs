using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddWeddingCardTop : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CardLineEn",
                table: "Tenants",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CardLineHi",
                table: "Tenants",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CardSymbolId",
                table: "Tenants",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CardTop",
                table: "Tenants",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CardTopByFamily",
                table: "Tenants",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SealText",
                table: "Tenants",
                type: "nvarchar(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SymbolId",
                table: "PrintOrderItems",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tenants_CardSymbolId",
                table: "Tenants",
                column: "CardSymbolId");

            migrationBuilder.AddForeignKey(
                name: "FK_Tenants_CardSymbols_CardSymbolId",
                table: "Tenants",
                column: "CardSymbolId",
                principalTable: "CardSymbols",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tenants_CardSymbols_CardSymbolId",
                table: "Tenants");

            migrationBuilder.DropIndex(
                name: "IX_Tenants_CardSymbolId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CardLineEn",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CardLineHi",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CardSymbolId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CardTop",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CardTopByFamily",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "SealText",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "SymbolId",
                table: "PrintOrderItems");
        }
    }
}
