using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mango.Orchestrators.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSagaTimeout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_checkout_saga_states_cart_id",
                table: "checkout_saga_states");

            migrationBuilder.CreateIndex(
                name: "ix_checkout_saga_states_cart_id",
                table: "checkout_saga_states",
                column: "cart_id",
                unique: true,
                filter: "status_id NOT IN (4, 6, 8, 10) AND source_event_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_checkout_saga_states_cart_id",
                table: "checkout_saga_states");

            migrationBuilder.CreateIndex(
                name: "ix_checkout_saga_states_cart_id",
                table: "checkout_saga_states",
                column: "cart_id",
                unique: true,
                filter: "status_id NOT IN (4, 6, 8) AND source_event_id IS NOT NULL");
        }
    }
}
