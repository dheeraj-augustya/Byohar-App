using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddBookOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "BookPriceInr",
                table: "PrintOrders",
                type: "decimal(18,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "EditionName",
                table: "PrintOrders",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EditionNameHi",
                table: "PrintOrders",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExtraPageInr",
                table: "PrintOrders",
                type: "decimal(18,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "IncludedPages",
                table: "PrintOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "PrintOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Pages",
                table: "PrintOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "BookEditions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    NameHi = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    DescriptionEn = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    DescriptionHi = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    PriceInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    IncludedPages = table.Column<int>(type: "int", nullable: false),
                    ExtraPageInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    DeliveryInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    DeliveryDays = table.Column<int>(type: "int", nullable: false),
                    GstPercent = table.Column<decimal>(type: "decimal(18,2)", precision: 5, scale: 2, nullable: false),
                    PricesIncludeGst = table.Column<bool>(type: "bit", nullable: false),
                    MyCostInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: true),
                    CommissionInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    SelectedFirst = table.Column<bool>(type: "bit", nullable: false),
                    MostPopular = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookEditions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BookShop",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    SellingOn = table.Column<bool>(type: "bit", nullable: false),
                    PaymentFeePercent = table.Column<decimal>(type: "decimal(18,2)", precision: 5, scale: 2, nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookShop", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "BookEditions",
                columns: new[] { "Id", "CommissionInr", "DeliveryDays", "DeliveryInr", "DescriptionEn", "DescriptionHi", "ExtraPageInr", "GstPercent", "IncludedPages", "IsActive", "MostPopular", "MyCostInr", "NameEn", "NameHi", "PriceInr", "PricesIncludeGst", "SelectedFirst", "SortOrder" },
                values: new object[,]
                {
                    { new Guid("7c1d0000-0000-4000-8000-000000000101"), 150m, 10, 0m, "Soft cover\nA4 colour pages", "सॉफ़्ट कवर\nA4 रंगीन पन्ने", 15m, 18m, 40, true, false, null, "Basic softcover", "बेसिक सॉफ़्ट कवर", 1299m, true, false, 1 },
                    { new Guid("7c1d0000-0000-4000-8000-000000000102"), 250m, 10, 0m, "Strong hard cover\nA4 colour pages", "मज़बूत हार्ड कवर\nA4 रंगीन पन्ने", 15m, 18m, 40, true, false, null, "Premium hardcover", "प्रीमियम हार्ड कवर", 1999m, true, true, 2 },
                    { new Guid("7c1d0000-0000-4000-8000-000000000103"), 400m, 10, 0m, "Hard cover with gold foil\nA4 colour pages\nGift box", "गोल्ड फ़ॉइल वाला हार्ड कवर\nA4 रंगीन पन्ने\nगिफ़्ट बॉक्स", 15m, 18m, 40, true, false, null, "Royal gold foil and box", "रॉयल गोल्ड फ़ॉइल और बॉक्स", 3499m, true, false, 3 }
                });

            migrationBuilder.InsertData(
                table: "BookShop",
                columns: new[] { "Id", "PaymentFeePercent", "SellingOn", "UpdatedBy", "UpdatedOn" },
                values: new object[] { 1, 2m, true, null, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BookEditions");

            migrationBuilder.DropTable(
                name: "BookShop");

            migrationBuilder.DropColumn(
                name: "BookPriceInr",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "EditionName",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "EditionNameHi",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "ExtraPageInr",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "IncludedPages",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "Pages",
                table: "PrintOrders");
        }
    }
}
