using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mango.SagaOrchestrators.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSagaIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "source_event_id",
                table: "checkout_saga_states",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "checkout_saga_states",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            // Existing rows keep a NULL source_event_id, so the filter leaves them out and duplicate
            // sagas the old code created for one cart cannot make this index fail to build.
            migrationBuilder.CreateIndex(
                name: "ix_checkout_saga_states_cart_id",
                table: "checkout_saga_states",
                column: "cart_id",
                unique: true,
                filter: "status_id NOT IN (4, 6, 8) AND source_event_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_checkout_saga_states_source_event_id",
                table: "checkout_saga_states",
                column: "source_event_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_checkout_saga_states_cart_id",
                table: "checkout_saga_states");

            migrationBuilder.DropIndex(
                name: "ix_checkout_saga_states_source_event_id",
                table: "checkout_saga_states");

            migrationBuilder.DropColumn(
                name: "source_event_id",
                table: "checkout_saga_states");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "checkout_saga_states");
        }
    }
}
