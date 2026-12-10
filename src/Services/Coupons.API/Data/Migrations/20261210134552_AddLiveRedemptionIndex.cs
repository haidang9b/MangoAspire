using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coupons.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLiveRedemptionIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_coupon_redemptions_coupon_id",
                table: "coupon_redemptions",
                column: "coupon_id",
                filter: "released_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_coupon_redemptions_coupon_id",
                table: "coupon_redemptions");
        }
    }
}
