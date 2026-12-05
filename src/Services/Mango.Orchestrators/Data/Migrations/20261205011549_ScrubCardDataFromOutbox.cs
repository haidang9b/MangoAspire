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
            //
            // jsonb rejects the \u0000 escape that System.Text.Json writes for a NUL character, and
            // a NUL typed into a checkout field reaches the commands, so a plain content::jsonb would
            // fail on such a row and stop the service at startup. Therefore:
            // - only rows whose text holds a card key are parsed (the LIKE filter: a property name is
            //   written with real quotes, which never occur unescaped inside a JSON string);
            // - before the cast, escaped backslashes are set aside as chr(1) (a raw control character
            //   never occurs in JSON text), each \u0000 escape becomes U+FFFD, and the backslashes
            //   are put back, so a typed backslash-u0000 (written \\u0000) is left alone;
            // - E'' strings and chr() keep the SQL independent of standard_conforming_strings.
            migrationBuilder.Sql(
                """
                UPDATE outbox_messages AS m
                SET content = (s.doc
                    - 'CardNumber' - 'CVV' - 'ExpiryMonthYear'
                    #- '{Event,CardNumber}' #- '{Event,CVV}' #- '{Event,ExpiryMonthYear}')::text
                FROM (
                    SELECT id,
                           replace(replace(replace(content, E'\\\\', chr(1)), E'\\u0000', chr(65533)), chr(1), E'\\\\')::jsonb AS doc
                    FROM outbox_messages
                    WHERE content LIKE '%"CardNumber"%' OR content LIKE '%"CVV"%' OR content LIKE '%"ExpiryMonthYear"%'
                ) AS s
                WHERE m.id = s.id
                  AND (s.doc ?| ARRAY['CardNumber', 'CVV', 'ExpiryMonthYear']
                       OR s.doc -> 'Event' ?| ARRAY['CardNumber', 'CVV', 'ExpiryMonthYear']);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the scrubbed card data cannot be restored.
        }
    }
}
