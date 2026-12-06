using Coupons.API.Data.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Coupons.API.Tests.Data;

/// <summary>
/// Every worktree shares one dev database, and master's code keeps running against a database this
/// migration has touched, so it may only add what older code can ignore.
/// </summary>
public class AddCouponLimitsMigrationTests
{
    private static readonly string[] NewCouponColumns = ["expires_at", "max_uses", "max_uses_per_user", "min_order_amount"];

    private readonly IReadOnlyList<MigrationOperation> _operations = new AddCouponLimits().UpOperations;

    [Fact]
    public void Up_When_Inspected_Then_AddsOnlyNullableColumnsAndNewTables()
    {
        // Arrange
        var addedColumns = _operations.OfType<AddColumnOperation>().ToList();

        // Act
        var otherSchemaChanges = _operations.Where(o => o is not (AddColumnOperation or CreateTableOperation
            or CreateIndexOperation or UpdateDataOperation));

        // Assert
        addedColumns.Select(c => c.Name).ShouldBe(NewCouponColumns, ignoreOrder: true);
        addedColumns.ShouldAllBe(c => c.IsNullable && c.Table == "coupons");
        otherSchemaChanges.ShouldBeEmpty();
        _operations.OfType<CreateTableOperation>().Select(t => t.Name)
            .ShouldBe(["coupon_redemptions", "processed_messages"], ignoreOrder: true);
    }

    [Fact]
    public void Up_When_Inspected_Then_LimitsTheFourSeededCodesToOneUsePerShopperOnly()
    {
        // Arrange
        var updates = _operations.OfType<UpdateDataOperation>().ToList();

        // Act
        var touchedColumns = updates.SelectMany(u => u.Columns).Distinct();

        // Assert - their discount and active flag are left alone; the other new columns stay null.
        updates.Count.ShouldBe(4);
        touchedColumns.ShouldBe(NewCouponColumns, ignoreOrder: true);
        foreach (var update in updates)
        {
            for (var i = 0; i < update.Columns.Length; i++)
            {
                update.Values[0, i].ShouldBe(update.Columns[i] == "max_uses_per_user" ? 1 : null);
            }
        }
    }
}
