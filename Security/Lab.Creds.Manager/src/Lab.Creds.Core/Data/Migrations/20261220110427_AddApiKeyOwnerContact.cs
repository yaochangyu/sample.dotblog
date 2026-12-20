using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lab.Creds.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddApiKeyOwnerContact : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Contact",
                table: "ApiKeys",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Owner",
                table: "ApiKeys",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Contact",
                table: "ApiKeys");

            migrationBuilder.DropColumn(
                name: "Owner",
                table: "ApiKeys");
        }
    }
}
