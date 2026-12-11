using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Products.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddChatEnabledSetting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_deleted",
                table: "settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "revision",
                table: "settings",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            // EF scaffolded an empty UpdateData for the seeded inventory.reorder_threshold row (invalid SQL); removed by hand.

            migrationBuilder.InsertData(
                table: "settings",
                columns: new[] { "key", "value", "value_type" },
                values: new object[] { "chat.enabled", "true", "Boolean" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "settings",
                keyColumn: "key",
                keyValue: "chat.enabled");

            migrationBuilder.DropColumn(
                name: "is_deleted",
                table: "settings");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "settings");
        }
    }
}
