using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShoppingCart.API.Data.Migrations
{
    /// <summary>
    /// Enforces one cart per user with a unique index on <c>cart_headers.user_id</c>, which also
    /// serves every by-user cart query (DATA-CONC-001).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Before the index can be built, the duplicate carts that concurrent first add-to-cart
    /// requests could create are deleted. Per user the most recently written cart is kept; the
    /// others lose their lines first, then their headers. <c>cart_headers</c> has no timestamp, so
    /// "most recently written" is the cart whose header or lines were last touched by the newest
    /// transaction (smallest <c>age(xmin)</c>), with the id as a tie-break.
    /// </para>
    /// <para>
    /// The deletion is not reversible: <c>Down</c> only drops the index.
    /// </para>
    /// </remarks>
    public partial class AddUniqueCartUserIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Blocks writers (not readers) until this migration commits, so no new duplicate can
            // appear between the clean-up below and the index build.
            migrationBuilder.Sql("LOCK TABLE cart_headers IN SHARE ROW EXCLUSIVE MODE;");

            migrationBuilder.Sql("""
                CREATE TEMP TABLE duplicate_cart_headers ON COMMIT DROP AS
                SELECT id
                FROM (
                    SELECT h.id,
                           ROW_NUMBER() OVER (
                               PARTITION BY h.user_id
                               ORDER BY LEAST(
                                            age(h.xmin),
                                            (SELECT MIN(age(d.xmin))
                                             FROM cart_details d
                                             WHERE d.cart_header_id = h.id)),
                                        h.id) AS rn
                    FROM cart_headers h
                ) ranked
                WHERE rn > 1;
                """);

            migrationBuilder.Sql("""
                DELETE FROM cart_details
                WHERE cart_header_id IN (SELECT id FROM duplicate_cart_headers);
                """);

            migrationBuilder.Sql("""
                DELETE FROM cart_headers
                WHERE id IN (SELECT id FROM duplicate_cart_headers);
                """);

            migrationBuilder.CreateIndex(
                name: "ix_cart_headers_user_id",
                table: "cart_headers",
                column: "user_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_cart_headers_user_id",
                table: "cart_headers");
        }
    }
}
