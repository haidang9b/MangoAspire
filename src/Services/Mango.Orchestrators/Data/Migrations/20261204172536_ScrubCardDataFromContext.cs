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
            //
            // jsonb rejects the \u0000 escape that System.Text.Json writes for a NUL character, and
            // saga rows are never pruned, so a plain context_data::jsonb would fail on such a row and
            // stop the service at startup. Only rows whose text holds a card key are parsed, and each
            // \u0000 escape becomes U+FFFD first (escaped backslashes are set aside as chr(1) and put
            // back, so a typed backslash-u0000 stays as it was); see ScrubCardDataFromOutbox.
            migrationBuilder.Sql(
                """
                UPDATE checkout_saga_states AS c
                SET context_data = (s.doc - 'CardNumber' - 'CVV' - 'ExpiryMonthYear')::text
                FROM (
                    SELECT id,
                           replace(replace(replace(context_data, E'\\\\', chr(1)), E'\\u0000', chr(65533)), chr(1), E'\\\\')::jsonb AS doc
                    FROM checkout_saga_states
                    WHERE context_data LIKE '%"CardNumber"%' OR context_data LIKE '%"CVV"%' OR context_data LIKE '%"ExpiryMonthYear"%'
                ) AS s
                WHERE c.id = s.id
                  AND s.doc ?| ARRAY['CardNumber', 'CVV', 'ExpiryMonthYear'];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the scrubbed card data cannot be restored.
        }
    }
}
