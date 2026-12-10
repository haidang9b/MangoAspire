using FluentValidation;
using Mango.Core.Domain;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.ProcessedMessages;
using Microsoft.Extensions.Logging;
using ReserveCommand = Mango.Infrastructure.Tests.Behaviors.TxBehaviorTests.ReserveCommand;
using ReserveTestCommand = Mango.Infrastructure.Tests.Behaviors.IdentifiedBehaviorTests.ReserveTestCommand;

namespace Mango.Infrastructure.Tests.Behaviors;

/// <summary>
/// PERF-API-001: the transaction, validation and idempotency behaviours write their per-command lines
/// at Debug, so a service at the default Information level logs none of them. (LoggingBehavior is
/// owned by SEC-LOG-002 and not covered here.)
/// </summary>
public class BehaviorLogLevelTests
{
    [Fact]
    public async Task HandleAsync_When_TxBehaviorRunsACommand_Then_LogsOnlyAtDebug()
    {
        // Arrange
        await using var context = new BehaviorTestDbContext(BehaviorTestDbContext.RetryingOptions(Guid.NewGuid().ToString()));
        var logger = new LevelRecordingLogger<TxBehavior<ReserveCommand, ResultModel<bool>>>();
        var behavior = new TxBehavior<ReserveCommand, ResultModel<bool>>(context, logger);

        // Act
        await behavior.HandleAsync(new ReserveCommand(), Succeed, CancellationToken.None);

        // Assert
        logger.Levels.ShouldNotBeEmpty();
        logger.Levels.ShouldAllBe(level => level == LogLevel.Debug);
    }

    [Fact]
    public async Task HandleAsync_When_ValidationBehaviorValidatesACommand_Then_LogsOnlyAtDebug()
    {
        // Arrange
        var logger = new LevelRecordingLogger<ValidationBehavior<ReserveCommand, ResultModel<bool>>>();
        IValidator<ReserveCommand>[] validators = [new InlineValidator<ReserveCommand>()];
        var behavior = new ValidationBehavior<ReserveCommand, ResultModel<bool>>(validators, logger);

        // Act
        await behavior.HandleAsync(new ReserveCommand(), Succeed, CancellationToken.None);

        // Assert
        logger.Levels.ShouldNotBeEmpty();
        logger.Levels.ShouldAllBe(level => level == LogLevel.Debug);
    }

    [Theory]
    [InlineData(false)] // a new command
    [InlineData(true)]  // a redelivery, acknowledged quietly
    public async Task HandleAsync_When_IdentifiedBehaviorChecksACommand_Then_LogsOnlyAtDebug(bool alreadyProcessed)
    {
        // Arrange
        var command = new ReserveTestCommand { Id = Guid.NewGuid() };
        var repository = new Mock<IProcessedMessageRepository>();
        repository.Setup(r => r.ExistsAsync(command.Id)).ReturnsAsync(alreadyProcessed);
        repository.Setup(r => r.TryCreateAsync(command.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var services = new ServiceCollection();
        services.AddSingleton(repository.Object);
        var logger = new LevelRecordingLogger<IdentifiedBehavior<ReserveTestCommand, ResultModel<bool>>>();
        var behavior = new IdentifiedBehavior<ReserveTestCommand, ResultModel<bool>>(logger, services.BuildServiceProvider());

        // Act
        await behavior.HandleAsync(command, Succeed, CancellationToken.None);

        // Assert
        logger.Levels.ShouldNotBeEmpty();
        logger.Levels.ShouldAllBe(level => level == LogLevel.Debug);
    }

    private static Task<ResultModel<bool>> Succeed() => Task.FromResult(ResultModel<bool>.Create(true));

    private sealed class LevelRecordingLogger<T> : ILogger<T>
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Levels.Add(logLevel);
    }
}
