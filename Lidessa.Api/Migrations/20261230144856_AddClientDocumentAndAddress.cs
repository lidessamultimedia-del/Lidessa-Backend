using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lidessa.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClientDocumentAndAddress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Address",
                schema: "dbo",
                table: "AppUser",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DocumentNumber",
                schema: "dbo",
                table: "AppUser",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Address",
                schema: "dbo",
                table: "AppUser");

            migrationBuilder.DropColumn(
                name: "DocumentNumber",
                schema: "dbo",
                table: "AppUser");
        }
    }
}
