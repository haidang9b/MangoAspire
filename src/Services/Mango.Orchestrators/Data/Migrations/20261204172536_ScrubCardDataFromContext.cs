using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mango.Orchestrators.Data.Migrations
{
    /// <summary>
    /// SEC-PCI-001: removes the card number, CVV and expiry from the stored
    /// <c>CartCheckedOutEvent</c> of existing sagas. Data only; one-way.
    /// </summary>
    public partial class ScrubCardDataFromContext : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // context_data is the event serialised with default (PascalCase) property names.
            migrationBuilder.Sql(
                """
                UPDATE checkout_saga_states
                SET context_data = (context_data::jsonb - 'CardNumber' - 'CVV' - 'ExpiryMonthYear')::text
                WHERE context_data::jsonb ?| ARRAY['CardNumber', 'CVV', 'ExpiryMonthYear'];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the scrubbed card data cannot be restored.
        }
    }
}
