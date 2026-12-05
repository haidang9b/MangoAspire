using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mango.Orchestrators.Data.Migrations
{
    /// <summary>
    /// SEC-PCI-001: removes the card number, CVV and expiry from commands that the outbox stored
    /// before the payment token existed: <c>CreatePaymentCommand</c> holds them at the top level,
    /// <c>CreateOrderCommand</c> inside its nested <c>Event</c>. Data only; idempotent; one-way.
    /// </summary>
    /// <remarks>
    /// The relay alone does not clear them: a Failed row keeps its payload for 7 days and a Pending
    /// row for an unroutable command is never pruned. A scrubbed Pending row is still published, as
    /// a pre-token command that Orders accepts and Payments declines.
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
                SET content = (content::jsonb
                    - 'CardNumber' - 'CVV' - 'ExpiryMonthYear'
                    #- '{Event,CardNumber}' #- '{Event,CVV}' #- '{Event,ExpiryMonthYear}')::text
                WHERE content IS NOT NULL
                  AND (content::jsonb ?| ARRAY['CardNumber', 'CVV', 'ExpiryMonthYear']
                       OR content::jsonb -> 'Event' ?| ARRAY['CardNumber', 'CVV', 'ExpiryMonthYear']);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the scrubbed card data cannot be restored.
        }
    }
}
