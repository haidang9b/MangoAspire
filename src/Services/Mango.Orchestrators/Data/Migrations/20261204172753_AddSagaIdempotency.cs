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

            // Older unfinished duplicates for the same cart would block the partial unique index:
            // keep the newest one running and close the rest as legacy Failed (6). Not undone by Down.
            migrationBuilder.Sql(
                """
                UPDATE checkout_saga_states AS older
                SET status_id = 6
                WHERE older.status_id NOT IN (4, 6, 7, 8)
                  AND EXISTS (
                      SELECT 1
                      FROM checkout_saga_states AS newer
                      WHERE newer.cart_id = older.cart_id
                        AND newer.status_id NOT IN (4, 6, 7, 8)
                        AND (newer.updated_date, newer.id) > (older.updated_date, older.id));
                """);

            migrationBuilder.CreateIndex(
                name: "ix_checkout_saga_states_cart_id",
                table: "checkout_saga_states",
                column: "cart_id",
                unique: true,
                filter: "status_id NOT IN (4, 6, 7, 8)");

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
