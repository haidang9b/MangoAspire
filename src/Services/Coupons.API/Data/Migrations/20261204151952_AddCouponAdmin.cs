using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coupons.API.Data.Migrations;

/// <inheritdoc />
public partial class AddCouponAdmin : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Defaults to true, not the scaffolded false: every coupon that exists today is live, and
        // this column must not switch off ones that were added outside the seed data.
        migrationBuilder.AddColumn<bool>(
            name: "is_active",
            table: "coupons",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.UpdateData(
            table: "coupons",
            keyColumn: "id",
            keyValue: new Guid("50aa664d-2984-4159-a0ae-4e3eeaf416c1"),
            column: "is_active",
            value: true);

        migrationBuilder.UpdateData(
            table: "coupons",
            keyColumn: "id",
            keyValue: new Guid("9bb19343-3ba8-492c-8786-469ec240d266"),
            column: "is_active",
            value: true);

        migrationBuilder.UpdateData(
            table: "coupons",
            keyColumn: "id",
            keyValue: new Guid("b5a6b6d6-8c2f-4b2e-8f3e-2f5d3e4f5d3e"),
            column: "is_active",
            value: true);

        migrationBuilder.UpdateData(
            table: "coupons",
            keyColumn: "id",
            keyValue: new Guid("fcc1596e-7dd5-486f-a498-8eacad314302"),
            column: "is_active",
            value: true);

        migrationBuilder.CreateIndex(
            name: "ix_coupons_code",
            table: "coupons",
            column: "code",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_coupons_code",
            table: "coupons");

        migrationBuilder.DropColumn(
            name: "is_active",
            table: "coupons");
    }
}
