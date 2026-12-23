using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddFeatureSwitchesBackupAndImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "InvitationOnHold",
                table: "Guests",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "DriveConnections",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoogleEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ProtectedRefreshToken = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FolderId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    PhotosFolderId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    AutoBackup = table.Column<bool>(type: "bit", nullable: false),
                    BackupRequested = table.Column<bool>(type: "bit", nullable: false),
                    ConnectedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ConnectedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastBackupOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastBackupStatus = table.Column<int>(type: "int", nullable: false),
                    LastBackupError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    LastBackupFileUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PhotosCopied = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DriveConnections", x => x.TenantId);
                    table.ForeignKey(
                        name: "FK_DriveConnections_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DrivePhotoCopies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PhotoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DriveFileId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CopiedOn = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DrivePhotoCopies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TenantFeatureSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Feature = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Access = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantFeatureSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DrivePhotoCopies_TenantId_PhotoId",
                table: "DrivePhotoCopies",
                columns: new[] { "TenantId", "PhotoId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TenantFeatureSettings_TenantId_Feature",
                table: "TenantFeatureSettings",
                columns: new[] { "TenantId", "Feature" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DriveConnections");

            migrationBuilder.DropTable(
                name: "DrivePhotoCopies");

            migrationBuilder.DropTable(
                name: "TenantFeatureSettings");

            migrationBuilder.DropColumn(
                name: "InvitationOnHold",
                table: "Guests");
        }
    }
}
