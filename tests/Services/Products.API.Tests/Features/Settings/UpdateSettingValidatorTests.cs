namespace Products.API.Tests.Features.Settings;

public class UpdateSettingValidatorTests
{
    private readonly UpdateSetting.Command.Validator _validator = new();

    [Fact]
    public void Validate_When_KeyIsEmpty_Then_HasError()
    {
        // Arrange
        var command = new UpdateSetting.Command { Key = "", Value = "1" };

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(UpdateSetting.Command.Key));
    }

    [Fact]
    public void Validate_When_KeyExceeds100Characters_Then_HasError()
    {
        // Arrange
        var command = new UpdateSetting.Command { Key = new string('k', 101), Value = "1" };

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(UpdateSetting.Command.Key));
    }

    [Fact]
    public void Validate_When_ValueIsNull_Then_HasError()
    {
        // Arrange
        var command = new UpdateSetting.Command { Key = "a.key", Value = null };

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(UpdateSetting.Command.Value));
    }

    [Fact]
    public void Validate_When_ValueExceeds500Characters_Then_HasError()
    {
        // Arrange
        var command = new UpdateSetting.Command { Key = "a.key", Value = new string('v', 501) };

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(UpdateSetting.Command.Value));
    }

    [Fact]
    public void Validate_When_KeyAndValueAreValid_Then_IsValid()
    {
        // Arrange: the limits themselves are allowed, and an empty value is the handler's call
        var command = new UpdateSetting.Command { Key = new string('k', 100), Value = "" };

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeTrue();
    }
}
