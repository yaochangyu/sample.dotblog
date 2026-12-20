using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lab.Signature.WebApi.Migrations
{
    /// <inheritdoc />
    public partial class AddClientScopes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "Scopes",
                table: "ApiKeyClients",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.UpdateData(
                table: "ApiKeyClients",
                keyColumn: "ApiKey",
                keyValue: "demo-api-key-001",
                column: "Scopes",
                value: new[] { "orders:read", "orders:write", "orders:cancel", "orders:refund" });

            migrationBuilder.UpdateData(
                table: "ApiKeyClients",
                keyColumn: "ApiKey",
                keyValue: "demo-api-key-002",
                column: "Scopes",
                value: new[] { "orders:read" });

            migrationBuilder.UpdateData(
                table: "ApiKeyClients",
                keyColumn: "ApiKey",
                keyValue: "demo-api-key-003",
                column: "Scopes",
                value: new[] { "orders:read", "orders:write" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Scopes",
                table: "ApiKeyClients");
        }
    }
}
