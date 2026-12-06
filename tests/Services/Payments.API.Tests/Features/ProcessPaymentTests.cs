using Mango.Core.Domain;
using Mango.Core.Exceptions;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Payments.API.Data;
using Payments.API.Data.EntityTypeConfigurations;
using Payments.API.Entities;

namespace Payments.API.Tests.Features;

public class ProcessPaymentTests
{
    private const string ChargeLogLine = "Charging order";

    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 30, 0, TimeSpan.Zero);

    private readonly Mock<IOptionsMonitor<PaymentOptions>> _optionsMock = new();
    private readonly Mock<TimeProvider> _clockMock = new();

    public ProcessPaymentTests()
    {
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = true });
        _clockMock.Setup(x => x.GetUtcNow()).Returns(Now);
    }

    /// <summary>A context on this test's in-memory store; contexts share the data.</summary>
    private PaymentDbContext CreateDbContext(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .AddInterceptors(interceptors)
            .Options;
        return new PaymentDbContext(options);
    }

    private ProcessPayment.Handler CreateHandler(PaymentDbContext dbContext, ILogger<ProcessPayment.Handler>? logger = null)
        => new(dbContext, new DbContextOutbox(dbContext), _optionsMock.Object, _clockMock.Object, logger ?? NullLogger<ProcessPayment.Handler>.Instance);

    /// <summary>Handles one delivery in a fresh context, as each message gets its own DI scope.</summary>
    private async Task<ResultModel<bool>> DeliverAsync(ProcessPayment.Command command, ILogger<ProcessPayment.Handler>? logger = null)
    {
        await using var dbContext = CreateDbContext();
        return await CreateHandler(dbContext, logger).HandleAsync(command, CancellationToken.None);
    }

    private static ProcessPayment.Command CreateCommand(
        Guid? correlationId = null,
        Guid? orderId = null,
        decimal orderTotal = 100,
        string? paymentToken = "tok_test_0001") => new()
        {
            CorrelationId = correlationId ?? Guid.NewGuid(),
            OrderId = orderId ?? Guid.NewGuid(),
            OrderTotal = orderTotal,
            PaymentToken = paymentToken,
            CardLast4 = "1234",
            Email = "test@test.com"
        };

    private async Task<List<Payment>> ReadPaymentsAsync()
    {
        await using var reader = CreateDbContext();
        return await reader.Payments.AsNoTracking().ToListAsync();
    }

    private async Task<List<OutboxMessage>> ReadOutboxAsync()
    {
        await using var reader = CreateDbContext();
        return await reader.Set<OutboxMessage>().AsNoTracking().ToListAsync();
    }

    /// <summary>Commits a payment and its result event the way a concurrent copy of the handler would.</summary>
    private async Task CommitPaymentAsync(Payment payment)
    {
        await using var other = CreateDbContext();
        other.Payments.Add(payment);
        await new DbContextOutbox(other).EnqueueAsync(payment.Status == PaymentStatus.Succeeded
            ? new PaymentSucceededEvent(payment.CorrelationId) { Id = payment.Id }
            : new PaymentFailedEvent(payment.CorrelationId, payment.FailureReason!) { Id = payment.Id });
        await other.SaveChangesAsync();
    }

    private static Payment RecordedPayment(ProcessPayment.Command command, PaymentStatus status, decimal? amount = null) => new()
    {
        Id = Guid.NewGuid(),
        CorrelationId = command.CorrelationId,
        OrderId = command.OrderId,
        Amount = amount ?? command.OrderTotal,
        Status = status,
        FailureReason = status == PaymentStatus.Failed ? "Payment declined" : null,
        CreatedAt = DateTime.UtcNow
    };

    private static int Charges(params RecordingLogger<ProcessPayment.Handler>[] loggers)
        => loggers.Sum(l => l.Entries.Count(e => e.Contains(ChargeLogLine)));

    [Fact]
    public async Task HandleAsync_When_PaymentOptionsSucceed_Then_RecordsPaymentAndEnqueuesSuccessEvent()
    {
        // Arrange
        var command = CreateCommand();

        // Act
        var result = await DeliverAsync(command);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldBeTrue();

        var payment = (await ReadPaymentsAsync()).ShouldHaveSingleItem();
        payment.CorrelationId.ShouldBe(command.CorrelationId);
        payment.OrderId.ShouldBe(command.OrderId);
        payment.Amount.ShouldBe(100m);
        payment.Status.ShouldBe(PaymentStatus.Succeeded);
        payment.FailureReason.ShouldBeNull();
        payment.CreatedAt.ShouldBe(Now.UtcDateTime);

        // The result goes through the outbox, keyed by the payment's Id.
        var row = (await ReadOutboxAsync()).ShouldHaveSingleItem();
        row.Id.ShouldBe(payment.Id);
        row.Deserialize().ShouldBeOfType<PaymentSucceededEvent>().CorrelationId.ShouldBe(command.CorrelationId);
    }

    [Fact]
    public async Task HandleAsync_When_PaymentOptionsFail_Then_RecordsDeclineAndEnqueuesFailedEvent()
    {
        // Arrange
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = false });
        var command = CreateCommand();

        // Act
        var result = await DeliverAsync(command);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeTrue();
        result.Data.ShouldBeFalse();
        result.ErrorMessage.ShouldBe("Payment declined");

        var payment = (await ReadPaymentsAsync()).ShouldHaveSingleItem();
        payment.Status.ShouldBe(PaymentStatus.Failed);
        payment.FailureReason.ShouldBe("Payment declined");

        var row = (await ReadOutboxAsync()).ShouldHaveSingleItem();
        row.Id.ShouldBe(payment.Id);
        var failed = row.Deserialize().ShouldBeOfType<PaymentFailedEvent>();
        failed.CorrelationId.ShouldBe(command.CorrelationId);
        failed.Reason.ShouldBe("Payment declined");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_When_PaymentTokenMissing_Then_PublishesFailedEventEvenIfPaymentsWouldSucceed(string? paymentToken)
    {
        // Arrange - a CreatePaymentCommand queued before SEC-PCI-001 arrives without a token.
        var command = CreateCommand(paymentToken: paymentToken);

        // Act
        var result = await DeliverAsync(command);

        // Assert - declined, so the saga compensates; not a thrown error that dead-letters it.
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe(ProcessPayment.Handler.MissingPaymentTokenReason);

        var payment = (await ReadPaymentsAsync()).ShouldHaveSingleItem();
        payment.Status.ShouldBe(PaymentStatus.Failed);
        payment.FailureReason.ShouldBe(ProcessPayment.Handler.MissingPaymentTokenReason);

        var failed = (await ReadOutboxAsync()).ShouldHaveSingleItem().Deserialize().ShouldBeOfType<PaymentFailedEvent>();
        failed.CorrelationId.ShouldBe(command.CorrelationId);
        failed.Reason.ShouldBe(ProcessPayment.Handler.MissingPaymentTokenReason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_When_PaymentTokenMissing_Then_DeclinesWithoutLoggingACharge(string? paymentToken)
    {
        // Arrange - the decline must come before the simulated charge and its log line.
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        // Act
        await DeliverAsync(CreateCommand(paymentToken: paymentToken), logger);

        // Assert
        logger.Entries.ShouldContain(e => e.Contains("no payment token"));
        logger.Entries.ShouldNotContain(e => e.Contains(ChargeLogLine));
    }

    [Fact]
    public async Task HandleAsync_When_PaymentTokenPresent_Then_LogsTheCharge()
    {
        // Arrange - the counterpart, so the tests that count charges cannot pass on a renamed log line.
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        // Act
        await DeliverAsync(CreateCommand(), logger);

        // Assert
        Charges(logger).ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_When_SameCommandDeliveredTwice_Then_ChargesOnceAndReturnsTheSameResult(bool paymentSucceeds)
    {
        // Arrange - a relay retry or a dead-letter replay delivers the identical command again.
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = paymentSucceeds });
        var command = CreateCommand();
        var firstLogger = new RecordingLogger<ProcessPayment.Handler>();
        var secondLogger = new RecordingLogger<ProcessPayment.Handler>();

        // Act
        var first = await DeliverAsync(command, firstLogger);
        var second = await DeliverAsync(command, secondLogger);

        // Assert - one charge, and the repeat gets the first delivery's result back.
        Charges(firstLogger, secondLogger).ShouldBe(1);
        second.ShouldBe(first);
        first.Data.ShouldBe(paymentSucceeds);

        var payment = (await ReadPaymentsAsync()).ShouldHaveSingleItem();
        // The repeat enqueued nothing: the only result event is the first one.
        (await ReadOutboxAsync()).ShouldHaveSingleItem().Id.ShouldBe(payment.Id);
    }

    [Fact]
    public async Task HandleAsync_When_PaymentsSettingChangesBetweenDeliveries_Then_RepeatReturnsTheRecordedResult()
    {
        // Arrange - proves the repeat reads the record rather than charging again with new settings.
        var command = CreateCommand();
        var secondLogger = new RecordingLogger<ProcessPayment.Handler>();
        await DeliverAsync(command);
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = false });

        // Act
        var second = await DeliverAsync(command, secondLogger);

        // Assert
        second.IsError.ShouldBeFalse();
        second.Data.ShouldBeTrue();
        Charges(secondLogger).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_TokenlessCommandDeliveredTwice_Then_DeclinesOnceAndReturnsTheSameDecline()
    {
        // Arrange
        var command = CreateCommand(paymentToken: null);
        var firstLogger = new RecordingLogger<ProcessPayment.Handler>();
        var secondLogger = new RecordingLogger<ProcessPayment.Handler>();

        // Act
        var first = await DeliverAsync(command, firstLogger);
        var second = await DeliverAsync(command, secondLogger);

        // Assert
        first.ErrorMessage.ShouldBe(ProcessPayment.Handler.MissingPaymentTokenReason);
        second.ShouldBe(first);
        Charges(firstLogger, secondLogger).ShouldBe(0);
        secondLogger.Entries.ShouldNotContain(e => e.Contains("no payment token"));

        (await ReadPaymentsAsync()).ShouldHaveSingleItem().FailureReason.ShouldBe(ProcessPayment.Handler.MissingPaymentTokenReason);
        (await ReadOutboxAsync()).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("amount")]
    [InlineData("order")]
    [InlineData("correlation")]
    public async Task HandleAsync_When_RepeatDiffersFromRecordedPayment_Then_ThrowsAndChangesNothing(string differs)
    {
        // Arrange - the same checkout with another amount or order, or the same order under another
        // correlation: never a plain redelivery.
        var command = CreateCommand();
        await DeliverAsync(command);
        var repeat = differs switch
        {
            "amount" => CreateCommand(command.CorrelationId, command.OrderId, orderTotal: 150),
            "order" => CreateCommand(command.CorrelationId, orderId: Guid.NewGuid()),
            _ => CreateCommand(orderId: command.OrderId)
        };
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        // Act
        var act = () => DeliverAsync(repeat, logger);

        // Assert - rejected (dead-lettered), not charged, and the recorded payment stands.
        await Should.ThrowAsync<DataVerificationException>(act);
        Charges(logger).ShouldBe(0);

        var payment = (await ReadPaymentsAsync()).ShouldHaveSingleItem();
        payment.CorrelationId.ShouldBe(command.CorrelationId);
        payment.OrderId.ShouldBe(command.OrderId);
        payment.Amount.ShouldBe(100m);
        payment.Status.ShouldBe(PaymentStatus.Succeeded);
        (await ReadOutboxAsync()).ShouldHaveSingleItem().Id.ShouldBe(payment.Id);
    }

    [Theory]
    [InlineData(PaymentConfiguration.CorrelationIdIndex)]
    [InlineData(PaymentConfiguration.OrderIdIndex)]
    public async Task HandleAsync_When_ConcurrentCopyClaimsThePaymentFirst_Then_ReturnsItsResultWithoutCharging(string constraintName)
    {
        // Arrange - another copy of the command commits its payment between this copy's look-up and
        // its claim. The winner declined, while this copy's settings would succeed, so the result
        // shows whose outcome is returned.
        var command = CreateCommand();
        var winner = RecordedPayment(command, PaymentStatus.Failed);
        var interceptor = new ConcurrentClaimInterceptor(() => CommitPaymentAsync(winner), constraintName);
        var logger = new RecordingLogger<ProcessPayment.Handler>();
        await using var dbContext = CreateDbContext(interceptor);

        // Act
        var result = await CreateHandler(dbContext, logger).HandleAsync(command, CancellationToken.None);

        // Assert
        interceptor.ViolationsRaised.ShouldBe(1);
        Charges(logger).ShouldBe(0);
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe("Payment declined");

        (await ReadPaymentsAsync()).ShouldHaveSingleItem().Id.ShouldBe(winner.Id);
        (await ReadOutboxAsync()).ShouldHaveSingleItem().Id.ShouldBe(winner.Id);
    }

    [Fact]
    public async Task HandleAsync_When_ClaimLosesRaceToPaymentWithDifferentAmount_Then_ThrowsDataVerificationException()
    {
        // Arrange
        var command = CreateCommand();
        var winner = RecordedPayment(command, PaymentStatus.Succeeded, amount: 150);
        var interceptor = new ConcurrentClaimInterceptor(() => CommitPaymentAsync(winner), PaymentConfiguration.CorrelationIdIndex);
        var logger = new RecordingLogger<ProcessPayment.Handler>();
        await using var dbContext = CreateDbContext(interceptor);

        // Act
        var act = () => CreateHandler(dbContext, logger).HandleAsync(command, CancellationToken.None);

        // Assert
        await Should.ThrowAsync<DataVerificationException>(act);
        Charges(logger).ShouldBe(0);
        (await ReadPaymentsAsync()).ShouldHaveSingleItem().Amount.ShouldBe(150m);
        (await ReadOutboxAsync()).ShouldHaveSingleItem().Id.ShouldBe(winner.Id);
    }

    [Theory]
    [InlineData("pk_payments")]
    [InlineData("pk_outbox_messages")]
    public async Task HandleAsync_When_ClaimFailsOnAnotherUniqueConstraint_Then_PropagatesTheError(string constraintName)
    {
        // Arrange - only the two payment indexes mean "another copy won"; anything else is a fault.
        var interceptor = new ConcurrentClaimInterceptor(competingWrite: null, constraintName);
        var logger = new RecordingLogger<ProcessPayment.Handler>();
        await using var dbContext = CreateDbContext(interceptor);

        // Act
        var act = () => CreateHandler(dbContext, logger).HandleAsync(CreateCommand(), CancellationToken.None);

        // Assert
        var ex = await Should.ThrowAsync<DbUpdateException>(act);
        ex.InnerException.ShouldBeOfType<PostgresException>().ConstraintName.ShouldBe(constraintName);
        Charges(logger).ShouldBe(0);
        (await ReadPaymentsAsync()).ShouldBeEmpty();
        (await ReadOutboxAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task HandleAsync_When_PaymentRecorded_Then_SavesResultEventWithTheOutcome()
    {
        // Arrange - in production TxBehavior commits both saves at once; here each save is inspected.
        var recorder = new SaveRecordingInterceptor();
        await using var dbContext = CreateDbContext(recorder);

        // Act
        await CreateHandler(dbContext).HandleAsync(CreateCommand(), CancellationToken.None);

        // Assert - the claim first, then the outcome and its result event in one SaveChangesAsync.
        recorder.Saves.Count.ShouldBe(2);
        recorder.Saves[0].ShouldBe(new SavedChanges(EntityState.Added, PaymentStatus.Pending, OutboxRowAdded: false));
        recorder.Saves[1].ShouldBe(new SavedChanges(EntityState.Modified, PaymentStatus.Succeeded, OutboxRowAdded: true));
    }

    [Fact]
    public async Task HandleAsync_When_RecordedPaymentIsStillPending_Then_ThrowsInsteadOfAcknowledging()
    {
        // Arrange - never committed in practice (claim and outcome share a transaction), so a Pending
        // row is a fault to surface, not a result to return.
        var command = CreateCommand();
        await using (var seed = CreateDbContext())
        {
            seed.Payments.Add(RecordedPayment(command, PaymentStatus.Pending));
            await seed.SaveChangesAsync();
        }
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        // Act
        var act = () => DeliverAsync(command, logger);

        // Assert
        await Should.ThrowAsync<InvalidOperationException>(act);
        Charges(logger).ShouldBe(0);
        (await ReadOutboxAsync()).ShouldBeEmpty();
    }

    [Fact]
    public void Handler_When_Inspected_Then_DoesNotDependOnTheEventBus()
    {
        // Arrange
        var parameters = typeof(ProcessPayment.Handler).GetConstructors().Single().GetParameters();

        // Act & Assert - results go through the outbox; nothing is published from the handler.
        parameters.ShouldNotContain(p => p.ParameterType == typeof(IEventBus));
        parameters.ShouldContain(p => p.ParameterType == typeof(IOutbox));
    }

    [Theory]
    [InlineData("tok_test_0001", 100, true)]
    [InlineData(null, 100, true)]
    [InlineData("tok_test_0001", 0, true)]
    [InlineData("tok_test_0001", -5, true)]
    public void Validate_When_CommandHasCorrelationId_Then_LeavesTokenAndTotalToHandler(string? paymentToken, decimal orderTotal, bool expectedValid)
    {
        // Arrange - a validation failure dead-letters the command and strands the saga, so only a
        // missing CorrelationId (nobody to tell) is a validation error.
        var validator = new ProcessPayment.Validator();
        var command = new ProcessPayment.Command
        {
            CorrelationId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(),
            OrderTotal = orderTotal,
            PaymentToken = paymentToken,
            Email = "test@test.com"
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBe(expectedValid);
    }

    [Fact]
    public void Validate_When_CorrelationIdMissing_Then_IsInvalid()
    {
        // Arrange
        var validator = new ProcessPayment.Validator();
        var command = new ProcessPayment.Command
        {
            CorrelationId = Guid.Empty,
            OrderId = Guid.NewGuid(),
            OrderTotal = 100,
            PaymentToken = "tok_test_0001",
            Email = "test@test.com"
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.01)]
    public async Task HandleAsync_When_OrderTotalNotPositive_Then_PublishesFailedEventWithoutCharging(decimal orderTotal)
    {
        // Arrange - a zero-total checkout (a coupon worth the whole cart) used to fail validation
        // here, dead-letter, and leave the saga holding the reserved stock.
        var command = CreateCommand(orderTotal: orderTotal);
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        // Act
        var result = await DeliverAsync(command, logger);

        // Assert - declined, so the saga releases the stock and cancels the order.
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe(ProcessPayment.Handler.NonPositiveTotalReason);

        var payment = (await ReadPaymentsAsync()).ShouldHaveSingleItem();
        payment.Status.ShouldBe(PaymentStatus.Failed);
        payment.FailureReason.ShouldBe(ProcessPayment.Handler.NonPositiveTotalReason);

        var failed = (await ReadOutboxAsync()).ShouldHaveSingleItem().Deserialize().ShouldBeOfType<PaymentFailedEvent>();
        failed.CorrelationId.ShouldBe(command.CorrelationId);
        failed.Reason.ShouldBe(ProcessPayment.Handler.NonPositiveTotalReason);
        Charges(logger).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_OrderIdMissing_Then_PublishesFailedEventWithoutCharging()
    {
        // Arrange
        var command = CreateCommand(orderId: Guid.Empty);
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        // Act
        var result = await DeliverAsync(command, logger);

        // Assert
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe(ProcessPayment.Handler.MissingOrderReason);

        var payment = (await ReadPaymentsAsync()).ShouldHaveSingleItem();
        payment.Status.ShouldBe(PaymentStatus.Failed);
        payment.FailureReason.ShouldBe(ProcessPayment.Handler.MissingOrderReason);

        var failed = (await ReadOutboxAsync()).ShouldHaveSingleItem().Deserialize().ShouldBeOfType<PaymentFailedEvent>();
        failed.CorrelationId.ShouldBe(command.CorrelationId);
        failed.Reason.ShouldBe(ProcessPayment.Handler.MissingOrderReason);
        Charges(logger).ShouldBe(0);
    }

    [Theory]
    [InlineData("CardNumber")]
    [InlineData("CVV")]
    [InlineData("ExpiryMonthYear")]
    public void Command_When_Inspected_Then_HasNoCardDataProperty(string cardField)
    {
        // Arrange
        var properties = typeof(ProcessPayment.Command).GetProperties();

        // Act & Assert - Payments works from the token only.
        properties.ShouldNotContain(p => string.Equals(p.Name, cardField, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Simulates another copy of the command claiming the same payment between this copy's look-up
    /// and its claim: on the claim's save it commits <c>competingWrite</c> through another context,
    /// then fails the save the way PostgreSQL does when a unique index rejects the second row. EF
    /// InMemory does not enforce unique indexes, so it cannot raise this by itself.
    /// </summary>
    private sealed class ConcurrentClaimInterceptor(Func<Task>? competingWrite, string constraintName) : SaveChangesInterceptor
    {
        public int ViolationsRaised { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var claims = eventData.Context?.ChangeTracker.Entries<Payment>().Any(e => e.State == EntityState.Added) ?? false;
            if (!claims || ViolationsRaised > 0)
            {
                return result;
            }

            ViolationsRaised++;
            if (competingWrite is not null)
            {
                await competingWrite();
            }

            throw new DbUpdateException(
                "An error occurred while saving the entity changes.",
                new PostgresException(
                    $"duplicate key value violates unique constraint \"{constraintName}\"",
                    "ERROR",
                    "ERROR",
                    PostgresErrorCodes.UniqueViolation,
                    constraintName: constraintName));
        }
    }

    private sealed record SavedChanges(EntityState PaymentState, PaymentStatus PaymentStatus, bool OutboxRowAdded);

    /// <summary>Notes, for each save, the payment's state and status and whether an outbox row is added.</summary>
    private sealed class SaveRecordingInterceptor : SaveChangesInterceptor
    {
        public List<SavedChanges> Saves { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var payment = tracker.Entries<Payment>().Single();
            Saves.Add(new SavedChanges(
                payment.State,
                payment.Entity.Status,
                tracker.Entries<OutboxMessage>().Any(e => e.State == EntityState.Added)));
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Keeps each formatted log message.</summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(formatter(state, exception));
    }
}
