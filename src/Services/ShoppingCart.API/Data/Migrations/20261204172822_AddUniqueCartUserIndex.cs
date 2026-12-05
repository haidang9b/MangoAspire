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
    /// requests could create are merged into one cart per user, so no cart line is lost:
    /// </para>
    /// <list type="number">
    /// <item>Per user one header is kept: the one holding a coupon, then the one with the most
    /// lines, then the lowest id (deterministic; it does not rely on <c>xmin</c>, which wraps and
    /// means nothing after a restore).</item>
    /// <item>The other carts' lines move to the kept cart.</item>
    /// <item>Lines for the same product in the kept cart collapse into one, counts summed and capped
    /// at 100 (<c>UpsertCart.MaxLineQuantity</c>).</item>
    /// <item>The now empty duplicate headers are deleted.</item>
    /// </list>
    /// <para>
    /// Only a coupon on a non-kept header is lost, when two duplicates hold different coupons.
    /// <c>Down</c> only drops the index; the merge is not reversed.
    /// </para>
    /// </remarks>
    public partial class AddUniqueCartUserIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Blocks writers (not readers) until this migration commits, so no duplicate cart or
            // line can appear between the merge below and the index build.
            migrationBuilder.Sql("LOCK TABLE cart_headers, cart_details IN SHARE ROW EXCLUSIVE MODE;");

            // Every duplicate header with the header of the same user that is kept.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE duplicate_cart_headers ON COMMIT DROP AS
                SELECT id, keep_id
                FROM (
                    SELECT c.id,
                           FIRST_VALUE(c.id) OVER w AS keep_id,
                           ROW_NUMBER() OVER w AS rn
                    FROM (
                        SELECT h.id,
                               h.user_id,
                               COALESCE(h.coupon_code, '') <> '' AS has_coupon,
                               (SELECT COUNT(*) FROM cart_details d WHERE d.cart_header_id = h.id) AS line_count
                        FROM cart_headers h
                    ) c
                    WINDOW w AS (PARTITION BY c.user_id ORDER BY c.has_coupon DESC, c.line_count DESC, c.id)
                ) ranked
                WHERE rn > 1;
                """);

            migrationBuilder.Sql("""
                UPDATE cart_details d
                SET cart_header_id = dch.keep_id
                FROM duplicate_cart_headers dch
                WHERE d.cart_header_id = dch.id;
                """);

            // One line per product in each kept cart: the lowest-id line takes the summed count.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE merged_cart_lines ON COMMIT DROP AS
                SELECT DISTINCT ON (d.cart_header_id, d.product_id)
                       d.id AS keep_line_id,
                       d.cart_header_id,
                       d.product_id,
                       SUM(d.count) OVER (PARTITION BY d.cart_header_id, d.product_id) AS total
                FROM cart_details d
                WHERE d.cart_header_id IN (SELECT keep_id FROM duplicate_cart_headers)
                ORDER BY d.cart_header_id, d.product_id, d.id;
                """);

            migrationBuilder.Sql("""
                UPDATE cart_details d
                SET count = LEAST(m.total, 100)
                FROM merged_cart_lines m
                WHERE d.id = m.keep_line_id;
                """);

            migrationBuilder.Sql("""
                DELETE FROM cart_details d
                USING merged_cart_lines m
                WHERE d.cart_header_id = m.cart_header_id
                  AND d.product_id = m.product_id
                  AND d.id <> m.keep_line_id;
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
