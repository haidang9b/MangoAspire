using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Products.API.Data.Migrations
{
    /// <summary>
    /// Maps <c>Setting.Version</c> to PostgreSQL's <c>xmin</c> system column as an optimistic
    /// concurrency token. Model-only: the Npgsql SQL generator skips system columns, so no DDL is emitted.
    /// </summary>
    public partial class AddSettingRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "settings",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "xmin",
                table: "settings");
        }
    }
}
