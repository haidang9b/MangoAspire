using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Orders.API.Data.Migrations;

namespace Orders.API.Tests.Data;

public class AddOrderHeaderCartIdMigrationTests
{
    [Fact]
    public void Up_When_Inspected_Then_AddsOneNullableColumnOnly()
    {
        // Arrange - every worktree shares one dev database; master's Orders.API must keep inserting
        // orders without knowing the column.
        var operations = new AddOrderHeaderCartId().UpOperations;

        // Act
        var column = operations.ShouldHaveSingleItem().ShouldBeOfType<AddColumnOperation>();

        // Assert
        column.Table.ShouldBe("order_headers");
        column.Name.ShouldBe("cart_id");
        column.IsNullable.ShouldBeTrue();
    }
}
