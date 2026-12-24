using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class HelpDeskAndAddressParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliveryArea",
                table: "PrintOrders",
                type: "nvarchar(180)",
                maxLength: 180,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryCity",
                table: "PrintOrders",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryHouse",
                table: "PrintOrders",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryLandmark",
                table: "PrintOrders",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryState",
                table: "PrintOrders",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HelpDesk",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    WhatsAppNumber = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    HoursEn = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    HoursHi = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    MapsKeySecret = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FirebaseProjectId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FirebaseAppId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FirebaseApiKey = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FirebaseSenderId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FirebaseAccountSecret = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FirebaseAccountEmail = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HelpDesk", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "HelpDesk",
                columns: new[] { "Id", "FirebaseAccountEmail", "FirebaseAccountSecret", "FirebaseApiKey", "FirebaseAppId", "FirebaseProjectId", "FirebaseSenderId", "HoursEn", "HoursHi", "MapsKeySecret", "UpdatedBy", "UpdatedOn", "WhatsAppNumber" },
                values: new object[] { 1, null, null, null, null, null, null, null, null, null, null, null, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HelpDesk");

            migrationBuilder.DropColumn(
                name: "DeliveryArea",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryCity",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryHouse",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryLandmark",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryState",
                table: "PrintOrders");
        }
    }
}
