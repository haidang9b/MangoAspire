using FluentValidation;
using Mango.Core.Domain;
using Mango.Infrastructure.Behaviors;
using Microsoft.Extensions.Logging;

namespace Mango.Infrastructure.Tests.Behaviors;

/// <summary>
/// REFACTOR-VALIDATION-001: a request that fails its validator gets a failed result back instead of an
/// exception, and the failure is logged here, because no exception handler sees it any more.
/// </summary>
public class ValidationBehaviorTests
{
    private readonly RecordingLogger _logger = new();
    private readonly ValidationBehavior<AddLineCommand, ResultModel<Guid>> _behavior;
    private bool _handlerRan;

    public ValidationBehaviorTests()
    {
        _behavior = new ValidationBehavior<AddLineCommand, ResultModel<Guid>>([new AddLineValidator()], _logger);
    }

    [Fact]
    public async Task HandleAsync_When_RequestIsInvalid_Then_ReturnsTheFirstErrorWithoutRunningTheHandler()
    {
        // Arrange - both rules fail; the client has always been told the first one.
        var command = new AddLineCommand { Name = "", Quantity = 7777 };

        // Act
        var result = await _behavior.HandleAsync(command, RunHandler, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe("Name is required.");
        _handlerRan.ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_RequestIsValid_Then_ReturnsTheHandlersResult()
    {
        // Arrange
        var command = new AddLineCommand { Name = "Mango", Quantity = 2 };

        // Act
        var result = await _behavior.HandleAsync(command, RunHandler, CancellationToken.None);

        // Assert
        _handlerRan.ShouldBeTrue();
        result.IsError.ShouldBeFalse();
        result.ValidationErrors.ShouldBeEmpty();
    }

    [Fact]
    public async Task HandleAsync_When_AFieldBreaksTwoRules_Then_ReturnsEveryErrorInRuleOrder()
    {
        // Arrange
        var command = new AddLineCommand { Name = "<bad name>", Quantity = 7777 };

        // Act
        var result = await _behavior.HandleAsync(command, RunHandler, CancellationToken.None);

        // Assert
        result.ValidationErrors.Select(e => (e.Property, e.Message)).ShouldBe(
        [
            ("Name", "Name is too long."),
            ("Name", "Name must not contain markup."),
            ("Quantity", "'Quantity' must be between 1 and 100. You entered 7777.")
        ]);
    }

    [Fact]
    public async Task HandleAsync_When_RequestIsInvalid_Then_WarnsWithTheCommandAndEveryFailedRule()
    {
        // Arrange
        var command = new AddLineCommand { Name = "", Quantity = 7777 };

        // Act
        await _behavior.HandleAsync(command, RunHandler, CancellationToken.None);

        // Assert - with the enclosing type: a feature's request is a nested class named just "Command".
        var warning = _logger.Entries.Where(e => e.Level == LogLevel.Warning).ShouldHaveSingleItem();
        warning.Message.ShouldContain("ValidationBehaviorTests+AddLineCommand");
        warning.Message.ShouldContain("Name: NotEmptyValidator");
        warning.Message.ShouldContain("Quantity: InclusiveBetweenValidator");
    }

    [Fact]
    public async Task HandleAsync_When_ErrorMessageRepeatsTheSubmittedValue_Then_LogsNoValue()
    {
        // Arrange - InclusiveBetween's own message ends "You entered 7777."
        var command = new AddLineCommand { Name = "Mango", Quantity = 7777 };

        // Act
        var result = await _behavior.HandleAsync(command, RunHandler, CancellationToken.None);

        // Assert
        result.ErrorMessage.ShouldContain("7777");
        _logger.Entries.ShouldNotBeEmpty();
        _logger.Entries.ShouldAllBe(e => !e.Message.Contains("7777"));
    }

    private Task<ResultModel<Guid>> RunHandler()
    {
        _handlerRan = true;
        return Task.FromResult(ResultModel<Guid>.Create(Guid.NewGuid()));
    }

    public sealed class AddLineCommand : ICommand<Guid>
    {
        public required string Name { get; init; }

        public int Quantity { get; init; }
    }

    private sealed class AddLineValidator : AbstractValidator<AddLineCommand>
    {
        public AddLineValidator()
        {
            RuleFor(x => x.Name).NotEmpty().WithMessage("Name is required.")
                .MaximumLength(5).WithMessage("Name is too long.")
                .Must(name => !name.Contains('<')).WithMessage("Name must not contain markup.");
            RuleFor(x => x.Quantity).InclusiveBetween(1, 100);
        }
    }

    private sealed class RecordingLogger : ILogger<ValidationBehavior<AddLineCommand, ResultModel<Guid>>>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
