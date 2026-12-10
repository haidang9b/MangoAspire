using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mango.Orchestrators.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSagaLookupIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_checkout_saga_states_cart_id_lookup",
                table: "checkout_saga_states",
                column: "cart_id");

            migrationBuilder.CreateIndex(
                name: "ix_checkout_saga_states_status_id_updated_date",
                table: "checkout_saga_states",
                columns: new[] { "status_id", "updated_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_checkout_saga_states_cart_id_lookup",
                table: "checkout_saga_states");

            migrationBuilder.DropIndex(
                name: "ix_checkout_saga_states_status_id_updated_date",
                table: "checkout_saga_states");
        }
    }
}
