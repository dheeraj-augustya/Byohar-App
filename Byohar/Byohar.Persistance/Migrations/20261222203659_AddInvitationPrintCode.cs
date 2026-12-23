using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Byohar.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddInvitationPrintCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PrintCss",
                table: "InvitationTemplates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrintHtml",
                table: "InvitationTemplates",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrintCss",
                table: "InvitationTemplates");

            migrationBuilder.DropColumn(
                name: "PrintHtml",
                table: "InvitationTemplates");
        }
    }
}
