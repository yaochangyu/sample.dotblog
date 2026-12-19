using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lab.Creds.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSystemToScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Scopes_Name",
                table: "Scopes");

            migrationBuilder.AddColumn<Guid>(
                name: "SystemId",
                table: "Scopes",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_Scopes_SystemId_Name",
                table: "Scopes",
                columns: new[] { "SystemId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Scopes_Systems_SystemId",
                table: "Scopes",
                column: "SystemId",
                principalTable: "Systems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Scopes_Systems_SystemId",
                table: "Scopes");

            migrationBuilder.DropIndex(
                name: "IX_Scopes_SystemId_Name",
                table: "Scopes");

            migrationBuilder.DropColumn(
                name: "SystemId",
                table: "Scopes");

            migrationBuilder.CreateIndex(
                name: "IX_Scopes_Name",
                table: "Scopes",
                column: "Name",
                unique: true);
        }
    }
}
