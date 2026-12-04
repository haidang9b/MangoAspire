using Mango.Core.Domain;
using Mango.Core.Exceptions;

namespace Products.API.Tests.Features.Settings;

public class UpdateSettingTests
{
    private const string Key = "test.setting";

    private readonly ProductDbContext _dbContext;

    public UpdateSettingTests()
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ProductDbContext(options);
    }

    public static TheoryData<string> TextValues => new()
    {
        "  Hello, world  ",
        new string('a', 500)
    };

    [Fact]
    public async Task HandleAsync_When_IntegerHasWhitespaceAndLeadingZeros_Then_StoresNormalizedValue()
    {
        // Arrange
        await SeedAsync(Key, "1", SettingValueType.Integer);

        // Act
        var result = await UpdateAsync(Key, " 007 ");

        // Assert
        result.Data.ShouldNotBeNull();
        result.Data.Value.ShouldBe("7");
        result.Data.ValueType.ShouldBe("Integer");
        (await StoredValueAsync(Key)).ShouldBe("7");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("")] // a cleared number input sends an empty string
    public async Task HandleAsync_When_IntegerIsInvalid_Then_ThrowsAndKeepsValue(string value)
    {
        // Arrange
        await SeedAsync(Key, "1", SettingValueType.Integer);

        // Act
        var act = () => UpdateAsync(Key, value);

        // Assert
        await Should.ThrowAsync<DataVerificationException>(act);
        (await StoredValueAsync(Key)).ShouldBe("1");
    }

    [Fact]
    public async Task HandleAsync_When_DecimalIsValid_Then_StoresInvariantValue()
    {
        // Arrange
        await SeedAsync(Key, "1.0", SettingValueType.Decimal);

        // Act
        var result = await UpdateAsync(Key, "2.50");

        // Assert
        result.Data!.Value.ShouldBe("2.50");
        (await StoredValueAsync(Key)).ShouldBe("2.50");
    }

    [Fact]
    public async Task HandleAsync_When_DecimalIsInvalid_Then_Throws()
    {
        // Arrange
        await SeedAsync(Key, "1.0", SettingValueType.Decimal);

        // Act
        var act = () => UpdateAsync(Key, "two");

        // Assert
        await Should.ThrowAsync<DataVerificationException>(act);
        (await StoredValueAsync(Key)).ShouldBe("1.0");
    }

    [Fact]
    public async Task HandleAsync_When_DecimalUsesCommaSeparator_Then_Throws()
    {
        // Arrange: "2,5" is 2.5 to a Vietnamese reader; it must not be stored as 25
        await SeedAsync(Key, "1.0", SettingValueType.Decimal);

        // Act
        var act = () => UpdateAsync(Key, "2,5");

        // Assert
        await Should.ThrowAsync<DataVerificationException>(act);
        (await StoredValueAsync(Key)).ShouldBe("1.0");
    }

    [Fact]
    public async Task HandleAsync_When_BooleanIsUpperCase_Then_StoresLowerCase()
    {
        // Arrange
        await SeedAsync(Key, "false", SettingValueType.Boolean);

        // Act
        var result = await UpdateAsync(Key, "TRUE");

        // Assert
        result.Data!.Value.ShouldBe("true");
        (await StoredValueAsync(Key)).ShouldBe("true");
    }

    [Fact]
    public async Task HandleAsync_When_BooleanIsInvalid_Then_Throws()
    {
        // Arrange
        await SeedAsync(Key, "false", SettingValueType.Boolean);

        // Act
        var act = () => UpdateAsync(Key, "yes");

        // Assert
        await Should.ThrowAsync<DataVerificationException>(act);
        (await StoredValueAsync(Key)).ShouldBe("false");
    }

    [Fact]
    public async Task HandleAsync_When_CharIsSingleCharacter_Then_Stores()
    {
        // Arrange
        await SeedAsync(Key, "a", SettingValueType.Char);

        // Act
        var result = await UpdateAsync(Key, "x");

        // Assert
        result.Data!.Value.ShouldBe("x");
        (await StoredValueAsync(Key)).ShouldBe("x");
    }

    [Theory]
    [InlineData("")]
    [InlineData("xy")]
    public async Task HandleAsync_When_CharIsNotSingleCharacter_Then_Throws(string value)
    {
        // Arrange
        await SeedAsync(Key, "a", SettingValueType.Char);

        // Act
        var act = () => UpdateAsync(Key, value);

        // Assert
        await Should.ThrowAsync<DataVerificationException>(act);
        (await StoredValueAsync(Key)).ShouldBe("a");
    }

    [Theory]
    [MemberData(nameof(TextValues))]
    public async Task HandleAsync_When_TextIsGiven_Then_StoresAsGiven(string value)
    {
        // Arrange
        await SeedAsync(Key, "old", SettingValueType.Text);

        // Act
        var result = await UpdateAsync(Key, value);

        // Assert
        result.Data!.Value.ShouldBe(value);
        (await StoredValueAsync(Key)).ShouldBe(value);
    }

    [Fact]
    public async Task HandleAsync_When_KeyDoesNotExist_Then_Throws()
    {
        // Arrange
        await SeedAsync(Key, "1", SettingValueType.Integer);

        // Act
        var act = () => UpdateAsync("missing.key", "2");

        // Assert
        await Should.ThrowAsync<DataVerificationException>(act);
    }

    [Fact]
    public async Task HandleAsync_When_ReorderThresholdIsNegative_Then_Throws()
    {
        // Arrange
        await SeedAsync(SettingKeys.ReorderThreshold, "10", SettingValueType.Integer);

        // Act
        var act = () => UpdateAsync(SettingKeys.ReorderThreshold, "-1");

        // Assert
        await Should.ThrowAsync<DataVerificationException>(act);
        (await StoredValueAsync(SettingKeys.ReorderThreshold)).ShouldBe("10");
    }

    [Fact]
    public async Task HandleAsync_When_ReorderThresholdIsZero_Then_Stores()
    {
        // Arrange
        await SeedAsync(SettingKeys.ReorderThreshold, "10", SettingValueType.Integer);

        // Act
        var result = await UpdateAsync(SettingKeys.ReorderThreshold, "0");

        // Assert
        result.Data!.Value.ShouldBe("0");
        (await StoredValueAsync(SettingKeys.ReorderThreshold)).ShouldBe("0");
    }

    private async Task SeedAsync(string key, string value, SettingValueType valueType)
    {
        _dbContext.Settings.Add(new Setting { Key = key, Value = value, ValueType = valueType });
        await _dbContext.SaveChangesAsync();
    }

    private Task<ResultModel<SettingDto>> UpdateAsync(string key, string value)
    {
        var handler = new UpdateSetting.Command.Handler(_dbContext);
        return handler.HandleAsync(new UpdateSetting.Command { Key = key, Value = value }, CancellationToken.None);
    }

    // Reads the store, not the change tracker, so an unsaved mutation cannot pass for a saved one.
    private async Task<string> StoredValueAsync(string key) =>
        (await _dbContext.Settings.AsNoTracking().SingleAsync(s => s.Key == key)).Value;
}
