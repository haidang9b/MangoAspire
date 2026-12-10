using Coupons.API.Data.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Coupons.API.Tests.Data;

/// <summary>
/// PERF-API-001: RedeemCoupon counts a coupon's live uses while it holds the coupon's row lock; a
/// partial index of the live uses keeps that count small however many uses were ever counted.
/// </summary>
public class AddLiveRedemptionIndexMigrationTests
{
    [Fact]
    public void Up_When_Inspected_Then_OnlyAddsAPartialIndexOfTheLiveUsesPerCoupon()
    {
        // Arrange
        var operations = new AddLiveRedemptionIndex().UpOperations;

        // Act
        var index = operations.ShouldHaveSingleItem().ShouldBeOfType<CreateIndexOperation>();

        // Assert
        index.Table.ShouldBe("coupon_redemptions");
        index.Columns.ShouldBe(["coupon_id"]);
        index.Filter.ShouldBe("released_at IS NULL");
        index.IsUnique.ShouldBeFalse();
    }

    [Fact]
    public void HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse()
    {
        // Arrange - the design-time factory the migrations use; no connection is opened.
        using var dbContext = new CouponDbContextFactory().CreateDbContext([]);

        // Act
        var hasPendingChanges = dbContext.Database.HasPendingModelChanges();

        // Assert
        hasPendingChanges.ShouldBeFalse();
    }
}
