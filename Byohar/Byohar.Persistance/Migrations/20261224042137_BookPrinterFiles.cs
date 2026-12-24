using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class BookPrinterFiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PrintedPages",
                table: "PrintOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "BindingMm",
                table: "BookShop",
                type: "decimal(18,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "BleedMm",
                table: "BookShop",
                type: "decimal(18,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "PageMultiple",
                table: "BookShop",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "CoverBleedMm",
                table: "BookEditions",
                type: "decimal(18,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.UpdateData(
                table: "BookEditions",
                keyColumn: "Id",
                keyValue: new Guid("7c1d0000-0000-4000-8000-000000000101"),
                column: "CoverBleedMm",
                value: 3m);

            migrationBuilder.UpdateData(
                table: "BookEditions",
                keyColumn: "Id",
                keyValue: new Guid("7c1d0000-0000-4000-8000-000000000102"),
                column: "CoverBleedMm",
                value: 3m);

            migrationBuilder.UpdateData(
                table: "BookEditions",
                keyColumn: "Id",
                keyValue: new Guid("7c1d0000-0000-4000-8000-000000000103"),
                column: "CoverBleedMm",
                value: 3m);

            migrationBuilder.UpdateData(
                table: "BookShop",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "BindingMm", "BleedMm", "PageMultiple" },
                values: new object[] { 10m, 3m, 4 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrintedPages",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "BindingMm",
                table: "BookShop");

            migrationBuilder.DropColumn(
                name: "BleedMm",
                table: "BookShop");

            migrationBuilder.DropColumn(
                name: "PageMultiple",
                table: "BookShop");

            migrationBuilder.DropColumn(
                name: "CoverBleedMm",
                table: "BookEditions");
        }
    }
}
