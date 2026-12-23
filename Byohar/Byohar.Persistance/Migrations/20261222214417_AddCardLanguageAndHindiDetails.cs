using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddCardLanguageAndHindiDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CardLanguage",
                table: "Tenants",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "HostFamilyHi",
                table: "Tenants",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameHi",
                table: "Tenants",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameHi",
                table: "Guests",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionHi",
                table: "Events",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LocationHi",
                table: "Events",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TitleHi",
                table: "Events",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CardLanguage",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "HostFamilyHi",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "NameHi",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "NameHi",
                table: "Guests");

            migrationBuilder.DropColumn(
                name: "DescriptionHi",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "LocationHi",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "TitleHi",
                table: "Events");
        }
    }
}
