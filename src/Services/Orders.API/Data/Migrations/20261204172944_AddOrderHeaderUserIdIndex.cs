using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orders.API.Data.Migrations
{
    /// <summary>
    /// Non-unique index on <c>order_headers.user_id</c> for the by-user order queries
    /// (DATA-CONC-001). Index only; no data is changed.
    /// </summary>
    public partial class AddOrderHeaderUserIdIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_order_headers_user_id",
                table: "order_headers",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_order_headers_user_id",
                table: "order_headers");
        }
    }
}
