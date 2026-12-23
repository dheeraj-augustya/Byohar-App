using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddThemesAndVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DesignVersion",
                table: "PrintOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DraftBy",
                table: "InvitationTemplates",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DraftJson",
                table: "InvitationTemplates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DraftOn",
                table: "InvitationTemplates",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Theme",
                table: "InvitationTemplates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "InvitationTemplates",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "DesignFonts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Family = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    WeightFrom = table.Column<int>(type: "int", nullable: false),
                    WeightTo = table.Column<int>(type: "int", nullable: false),
                    Italic = table.Column<bool>(type: "bit", nullable: false),
                    HasHindi = table.Column<bool>(type: "bit", nullable: false),
                    License = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    AddedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AddedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DesignFonts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DesignVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DesignId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    ContentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PublishedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PublishedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DesignVersions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DesignFonts_Family_WeightFrom_Italic",
                table: "DesignFonts",
                columns: new[] { "Family", "WeightFrom", "Italic" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DesignVersions_DesignId_Number",
                table: "DesignVersions",
                columns: new[] { "DesignId", "Number" },
                unique: true);

            // Designs customers already see are version 1.
            migrationBuilder.Sql("UPDATE InvitationTemplates SET Version = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DesignFonts");

            migrationBuilder.DropTable(
                name: "DesignVersions");

            migrationBuilder.DropColumn(
                name: "DesignVersion",
                table: "PrintOrders");

            migrationBuilder.DropColumn(
                name: "DraftBy",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "DraftJson",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "DraftOn",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "Theme",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "InvitationTemplates");
        }
    }
}
