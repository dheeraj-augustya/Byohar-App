using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class BookOrderTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CourierName",
                table: "PrintOrders",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "State",
                table: "PrintOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Step",
                table: "PrintOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "StepDays",
                table: "PrintOrders",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrackingUrl",
                table: "PrintOrders",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeliveryPlan",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    StepDays = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryPlan", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrintOrderEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Step = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    OccurredOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    By = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    NoteHi = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    NewDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Reason = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintOrderEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintOrderEvents_PrintOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "PrintOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "DeliveryPlan",
                columns: new[] { "Id", "StepDays", "UpdatedBy", "UpdatedOn" },
                values: new object[] { 1, "0,1,2,5,6,9,10", null, null });

            migrationBuilder.CreateIndex(
                name: "IX_PrintOrderEvents_OrderId_OccurredOn",
                table: "PrintOrderEvents",
                columns: new[] { "OrderId", "OccurredOn" });

            // Paid books get the step their status says (Kind 1: book; status 2 paid, 3 printing, 4 shipped, 5 delivered).
            // Only the payment has a recorded time, so only that step gets one.
            migrationBuilder.Sql("""
                UPDATE PrintOrders SET Step = CASE Status WHEN 2 THEN 1 WHEN 3 THEN 3 WHEN 4 THEN 5 ELSE 7 END
                WHERE Kind = 1 AND Status >= 2;
                """);
            migrationBuilder.Sql("""
                INSERT INTO PrintOrderEvents (Id, OrderId, Kind, Step, State, OccurredOn, [By])
                SELECT NEWID(), Id, 0, 1, 0, PaidOn, 'payment' FROM PrintOrders WHERE Kind = 1 AND Status >= 2 AND PaidOn IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeliveryPlan");

            migrationBuilder.DropTable(
                name: "PrintOrderEvents");

            migrationBuilder.DropColumn(
                name: "CourierName",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "State",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "Step",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "StepDays",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "TrackingUrl",
                table: "PrintOrders");
        }
    }
}
