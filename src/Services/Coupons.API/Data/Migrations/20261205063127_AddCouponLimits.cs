using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coupons.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCouponLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Only nullable columns and new tables: every worktree shares one dev database, and a
            // coupon with all four limits null behaves exactly as before.
            migrationBuilder.AddColumn<DateTime>(
                name: "expires_at",
                table: "coupons",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_uses",
                table: "coupons",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_uses_per_user",
                table: "coupons",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "min_order_amount",
                table: "coupons",
                type: "numeric",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "coupon_redemptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    coupon_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    cart_id = table.Column<Guid>(type: "uuid", nullable: false),
                    redeemed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    released_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_coupon_redemptions", x => x.id);
                    table.ForeignKey(
                        name: "fk_coupon_redemptions_coupons_coupon_id",
                        column: x => x.coupon_id,
                        principalTable: "coupons",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "processed_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    processed_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processed_messages", x => x.id);
                });

            // The seeded demo codes (10OFF to 40OFF) are guessable: one use per shopper (OQ-6). Their
            // discount and active flag are left as they are.
            migrationBuilder.UpdateData(
                table: "coupons",
                keyColumn: "id",
                keyValue: new Guid("50aa664d-2984-4159-a0ae-4e3eeaf416c1"),
                columns: new[] { "expires_at", "max_uses", "max_uses_per_user", "min_order_amount" },
                values: new object[] { null, null, 1, null });

            migrationBuilder.UpdateData(
                table: "coupons",
                keyColumn: "id",
                keyValue: new Guid("9bb19343-3ba8-492c-8786-469ec240d266"),
                columns: new[] { "expires_at", "max_uses", "max_uses_per_user", "min_order_amount" },
                values: new object[] { null, null, 1, null });

            migrationBuilder.UpdateData(
                table: "coupons",
                keyColumn: "id",
                keyValue: new Guid("b5a6b6d6-8c2f-4b2e-8f3e-2f5d3e4f5d3e"),
                columns: new[] { "expires_at", "max_uses", "max_uses_per_user", "min_order_amount" },
                values: new object[] { null, null, 1, null });

            migrationBuilder.UpdateData(
                table: "coupons",
                keyColumn: "id",
                keyValue: new Guid("fcc1596e-7dd5-486f-a498-8eacad314302"),
                columns: new[] { "expires_at", "max_uses", "max_uses_per_user", "min_order_amount" },
                values: new object[] { null, null, 1, null });

            migrationBuilder.CreateIndex(
                name: "ix_coupon_redemptions_coupon_id_cart_id",
                table: "coupon_redemptions",
                columns: new[] { "coupon_id", "cart_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_coupon_redemptions_coupon_id_user_id",
                table: "coupon_redemptions",
                columns: new[] { "coupon_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_processed_messages_id_name",
                table: "processed_messages",
                columns: new[] { "id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "coupon_redemptions");

            migrationBuilder.DropTable(
                name: "processed_messages");

            migrationBuilder.DropColumn(
                name: "expires_at",
                table: "coupons");

            migrationBuilder.DropColumn(
                name: "max_uses",
                table: "coupons");

            migrationBuilder.DropColumn(
                name: "max_uses_per_user",
                table: "coupons");

            migrationBuilder.DropColumn(
                name: "min_order_amount",
                table: "coupons");
        }
    }
}
