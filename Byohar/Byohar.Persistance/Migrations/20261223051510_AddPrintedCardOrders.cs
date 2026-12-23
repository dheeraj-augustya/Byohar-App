using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddPrintedCardOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PrintOrders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WeddingName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    DesignId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DesignName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Finish = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SubtotalInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    DeliveryInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    GstPercent = table.Column<decimal>(type: "decimal(18,2)", precision: 5, scale: 2, nullable: false),
                    PricesIncludeGst = table.Column<bool>(type: "bit", nullable: false),
                    GstInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    TotalInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    DeliveryDays = table.Column<int>(type: "int", nullable: false),
                    DeliveryName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DeliveryMobile = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    DeliveryAddress = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    DeliveryPin = table.Column<string>(type: "nvarchar(6)", maxLength: 6, nullable: false),
                    WeddingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PaidOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ExpectedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TrackingNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StatusUpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    StatusUpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrintPrices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Finish = table.Column<int>(type: "int", nullable: false),
                    QuantityFrom = table.Column<int>(type: "int", nullable: false),
                    PricePerCardInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintPrices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrintSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    SellingOn = table.Column<bool>(type: "bit", nullable: false),
                    MinQuantity = table.Column<int>(type: "int", nullable: false),
                    QuantityStep = table.Column<int>(type: "int", nullable: false),
                    DeliveryChargeInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    DeliveryDays = table.Column<int>(type: "int", nullable: false),
                    PricesIncludeGst = table.Column<bool>(type: "bit", nullable: false),
                    GstPercent = table.Column<decimal>(type: "decimal(18,2)", precision: 5, scale: 2, nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrintOrderItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Language = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    PricePerCardInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    AmountInr = table.Column<decimal>(type: "decimal(18,2)", precision: 12, scale: 2, nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintOrderItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintOrderItems_PrintOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "PrintOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PrintPayments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LinkId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    AmountPaise = table.Column<long>(type: "bigint", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PaymentId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    PaidOn = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintPayments_PrintOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "PrintOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PrintOrderFiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintOrderFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintOrderFiles_PrintOrderItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "PrintOrderItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "PrintPrices",
                columns: new[] { "Id", "Finish", "IsActive", "PricePerCardInr", "QuantityFrom" },
                values: new object[,]
                {
                    { new Guid("7c1d0000-0000-4000-8000-000000000001"), 0, true, 80m, 100 },
                    { new Guid("7c1d0000-0000-4000-8000-000000000002"), 0, true, 75m, 200 },
                    { new Guid("7c1d0000-0000-4000-8000-000000000003"), 0, true, 70m, 300 },
                    { new Guid("7c1d0000-0000-4000-8000-000000000004"), 1, true, 180m, 100 },
                    { new Guid("7c1d0000-0000-4000-8000-000000000005"), 1, true, 170m, 200 },
                    { new Guid("7c1d0000-0000-4000-8000-000000000006"), 1, true, 150m, 300 }
                });

            migrationBuilder.InsertData(
                table: "PrintSettings",
                columns: new[] { "Id", "DeliveryChargeInr", "DeliveryDays", "GstPercent", "MinQuantity", "PricesIncludeGst", "QuantityStep", "SellingOn", "UpdatedBy", "UpdatedOn" },
                values: new object[] { 1, 0m, 10, 18m, 100, true, 50, false, null, null });

            migrationBuilder.CreateIndex(
                name: "IX_PrintOrderFiles_ItemId_Kind",
                table: "PrintOrderFiles",
                columns: new[] { "ItemId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrintOrderItems_OrderId_Language",
                table: "PrintOrderItems",
                columns: new[] { "OrderId", "Language" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrintOrders_Sequence",
                table: "PrintOrders",
                column: "Sequence",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrintOrders_Status_PaidOn",
                table: "PrintOrders",
                columns: new[] { "Status", "PaidOn" });

            migrationBuilder.CreateIndex(
                name: "IX_PrintOrders_TenantId_RequestId",
                table: "PrintOrders",
                columns: new[] { "TenantId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrintPayments_LinkId",
                table: "PrintPayments",
                column: "LinkId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrintPayments_OrderId",
                table: "PrintPayments",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintPrices_Finish_QuantityFrom",
                table: "PrintPrices",
                columns: new[] { "Finish", "QuantityFrom" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrintOrderFiles");

            migrationBuilder.DropTable(
                name: "PrintPayments");

            migrationBuilder.DropTable(
                name: "PrintPrices");

            migrationBuilder.DropTable(
                name: "PrintSettings");

            migrationBuilder.DropTable(
                name: "PrintOrderItems");

            migrationBuilder.DropTable(
                name: "PrintOrders");
        }
    }
}
