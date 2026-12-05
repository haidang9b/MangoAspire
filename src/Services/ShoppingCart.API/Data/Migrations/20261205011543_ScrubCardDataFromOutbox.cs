using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShoppingCart.API.Data.Migrations
{
    /// <summary>
    /// SEC-PCI-001: removes the card number, CVV and expiry from <c>CartCheckedOutEvent</c> rows that
    /// the outbox stored before the payment token existed. Data only; idempotent; one-way.
    /// </summary>
    /// <remarks>
    /// The relay alone does not clear them: a Failed row keeps its payload for 7 days and a Pending
    /// row for an unroutable event is never pruned. A scrubbed Pending row is still published, as a
    /// pre-token event that the saga compensates.
    /// </remarks>
    public partial class ScrubCardDataFromOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // content is OutboxMessage.Create's JsonSerializer.Serialize(@event, eventType) with
            // default options, so the keys have the properties' PascalCase names.
            migrationBuilder.Sql(
                """
                UPDATE outbox_messages
                SET content = (content::jsonb - 'CardNumber' - 'CVV' - 'ExpiryMonthYear')::text
                WHERE content IS NOT NULL
                  AND content::jsonb ?| ARRAY['CardNumber', 'CVV', 'ExpiryMonthYear'];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the scrubbed card data cannot be restored.
        }
    }
}
