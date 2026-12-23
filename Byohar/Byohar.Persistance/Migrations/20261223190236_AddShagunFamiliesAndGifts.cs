using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddShagunFamiliesAndGifts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ShagunBookLanguage",
                table: "Tenants",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GiftsHi",
                table: "ShagunEntries",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GuestMemberId",
                table: "ShagunEntries",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NotesHi",
                table: "ShagunEntries",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GiftItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    NameHi = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Ceremonies = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 450, nullable: true),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 450, nullable: true),
                    LastModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(128)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GiftItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GuestMembers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GuestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    NameHi = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Relation = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 450, nullable: true),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 450, nullable: true),
                    LastModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(128)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuestMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuestMembers_Guests_GuestId",
                        column: x => x.GuestId,
                        principalTable: "Guests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShagunGifts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShagunEntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GiftItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    NameHi = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 450, nullable: true),
                    CreatedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 450, nullable: true),
                    LastModifiedOn = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShagunGifts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShagunGifts_ShagunEntries_ShagunEntryId",
                        column: x => x.ShagunEntryId,
                        principalTable: "ShagunEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShagunEntries_GuestMemberId",
                table: "ShagunEntries",
                column: "GuestMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_GiftItems_TenantId",
                table: "GiftItems",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_GuestMembers_GuestId",
                table: "GuestMembers",
                column: "GuestId");

            migrationBuilder.CreateIndex(
                name: "IX_GuestMembers_TenantId",
                table: "GuestMembers",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ShagunGifts_GiftItemId",
                table: "ShagunGifts",
                column: "GiftItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ShagunGifts_ShagunEntryId",
                table: "ShagunGifts",
                column: "ShagunEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_ShagunGifts_TenantId",
                table: "ShagunGifts",
                column: "TenantId");

            migrationBuilder.AddForeignKey(
                name: "FK_ShagunEntries_GuestMembers_GuestMemberId",
                table: "ShagunEntries",
                column: "GuestMemberId",
                principalTable: "GuestMembers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ShagunEntries_GuestMembers_GuestMemberId",
                table: "ShagunEntries");

            migrationBuilder.DropTable(
                name: "GiftItems");

            migrationBuilder.DropTable(
                name: "GuestMembers");

            migrationBuilder.DropTable(
                name: "ShagunGifts");

            migrationBuilder.DropIndex(
                name: "IX_ShagunEntries_GuestMemberId",
                table: "ShagunEntries");

            migrationBuilder.DropColumn(
                name: "ShagunBookLanguage",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "GiftsHi",
                table: "ShagunEntries");

            migrationBuilder.DropColumn(
                name: "GuestMemberId",
                table: "ShagunEntries");

            migrationBuilder.DropColumn(
                name: "NotesHi",
                table: "ShagunEntries");
        }
    }
}
