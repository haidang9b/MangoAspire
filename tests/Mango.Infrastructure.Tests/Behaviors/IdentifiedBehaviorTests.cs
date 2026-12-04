using Mango.Core.Domain;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.ProcessedMessages;

namespace Mango.Infrastructure.Tests.Behaviors;

public class IdentifiedBehaviorTests
{
    private readonly Mock<IProcessedMessageRepository> _repository = new();
    private readonly IdentifiedBehavior<ReserveTestCommand, ResultModel<bool>> _behavior;
    private readonly ReserveTestCommand _command = new() { Id = Guid.NewGuid() };
    private int _handlerRuns;

    public IdentifiedBehaviorTests()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_repository.Object);
        _behavior = new IdentifiedBehavior<ReserveTestCommand, ResultModel<bool>>(
            NullLogger<IdentifiedBehavior<ReserveTestCommand, ResultModel<bool>>>.Instance,
            services.BuildServiceProvider());
    }

    [Fact]
    public async Task HandleAsync_When_CommandAlreadyProcessed_Then_ReturnsTypedDefaultWithoutRunningHandler()
    {
        // Arrange - a redelivered command. This path used to cast ResultModel<object> to
        // ResultModel<bool> and throw, so the duplicate was dead-lettered as an error.
        _repository.Setup(r => r.ExistsAsync(_command.Id, typeof(ReserveTestCommand).FullName!)).ReturnsAsync(true);

        // Act
        var result = await _behavior.HandleAsync(_command, Handler, CancellationToken.None);

        // Assert
        result.ShouldBe(ResultModel<bool>.Create(false));
        _handlerRuns.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_ConcurrentCopyRecordedFirst_Then_ReturnsDefaultQuietly()
    {
        // Arrange - both copies passed ExistsAsync; the other copy's transaction inserted the
        // processed row first, so this insert finds a conflict instead of throwing.
        _repository.Setup(r => r.ExistsAsync(_command.Id, It.IsAny<string>())).ReturnsAsync(false);
        _repository.Setup(r => r.TryCreateAsync(_command.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        // Act
        var result = await _behavior.HandleAsync(_command, Handler, CancellationToken.None);

        // Assert
        result.ShouldBe(ResultModel<bool>.Create(false));
        _handlerRuns.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_NewCommand_Then_RecordsItBeforeRunningTheHandler()
    {
        // Arrange - recording first is what makes a concurrent copy wait instead of running too.
        var calls = new List<string>();
        _repository.Setup(r => r.ExistsAsync(_command.Id, It.IsAny<string>())).ReturnsAsync(false);
        _repository.Setup(r => r.TryCreateAsync(_command.Id, typeof(ReserveTestCommand).FullName!, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("record"))
            .ReturnsAsync(true);

        // Act
        var result = await _behavior.HandleAsync(_command, () =>
        {
            calls.Add("handle");
            return Task.FromResult(ResultModel<bool>.Create(true));
        }, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        calls.ShouldBe(["record", "handle"]);
    }

    [Fact]
    public async Task TryCreateAsync_When_NoTransactionIsOpen_Then_Throws()
    {
        // Arrange - outside a transaction the row would commit even if the command then failed,
        // which is what IdentifiedBehavior registered ahead of TxBehavior used to allow.
        await using var context = new Outbox.OutboxTestDbContext(Outbox.OutboxTestDbContext.Options(Guid.NewGuid().ToString()));
        var repository = new ProcessedMessageRepository<Outbox.OutboxTestDbContext>(context);

        // Act & Assert
        await Should.ThrowAsync<InvalidOperationException>(() => repository.TryCreateAsync(Guid.NewGuid(), "Command"));
    }

    private Task<ResultModel<bool>> Handler()
    {
        _handlerRuns++;
        return Task.FromResult(ResultModel<bool>.Create(true));
    }

    public sealed class ReserveTestCommand : IIdentifiedCommand<bool>
    {
        public Guid Id { get; set; }

        public bool CreateDefaultResponse() => false;
    }
}
