using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Products.API.Data.Migrations
{
    /// <summary>
    /// Maps <c>Product.Version</c> to PostgreSQL's <c>xmin</c> system column as an optimistic
    /// concurrency token (DATA-CONC-001).
    /// </summary>
    /// <remarks>
    /// Model-only: the Npgsql migrations SQL generator skips system columns, so <c>Up</c> and
    /// <c>Down</c> emit no DDL (the generated script holds only the history row). The table, and
    /// so the Debezium CDC payload, is unchanged.
    /// </remarks>
    public partial class AddProductRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "products",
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
                table: "products");
        }
    }
}
