using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orders.API.Data.Migrations
{
    /// <summary>
    /// SEC-PCI-001: keeps only the card's last four digits and purges the card number, CVV and
    /// expiry from existing orders. One-way: <see cref="Down"/> restores the columns empty.
    /// </summary>
    public partial class ReplaceCardDataWithLast4 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "card_last4",
                table: "order_headers",
                type: "character varying(4)",
                maxLength: 4,
                nullable: true);

            // Backfill the last four digits (separators ignored, as at checkout), then overwrite
            // the card columns before dropping them: PostgreSQL's DROP COLUMN only hides a column,
            // and the old values would stay in every existing row until it was next rewritten.
            migrationBuilder.Sql(
                """
                UPDATE order_headers
                SET card_last4 = CASE
                        WHEN length(regexp_replace(card_number, '[^0-9]', '', 'g')) >= 4
                            THEN right(regexp_replace(card_number, '[^0-9]', '', 'g'), 4)
                    END,
                    card_number = '',
                    cvv = NULL,
                    expiry_month_year = NULL;
                """);

            migrationBuilder.DropColumn(
                name: "card_number",
                table: "order_headers");

            migrationBuilder.DropColumn(
                name: "cvv",
                table: "order_headers");

            migrationBuilder.DropColumn(
                name: "expiry_month_year",
                table: "order_headers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The purged card data cannot be restored; the columns come back empty.
            migrationBuilder.DropColumn(
                name: "card_last4",
                table: "order_headers");

            migrationBuilder.AddColumn<string>(
                name: "card_number",
                table: "order_headers",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "cvv",
                table: "order_headers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "expiry_month_year",
                table: "order_headers",
                type: "text",
                nullable: true);
        }
    }
}
