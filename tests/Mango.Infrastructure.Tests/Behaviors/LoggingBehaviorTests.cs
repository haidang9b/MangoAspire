using Mango.Core.Domain;
using Mango.Infrastructure.Behaviors;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Mango.Infrastructure.Tests.Behaviors;

/// <summary>
/// SEC-LOG-002: the "handled" line used to log the whole <see cref="ResultModel{T}"/>. A record
/// renders every property, so an order's customer name, email and phone reached the logs.
/// </summary>
public class LoggingBehaviorTests
{
    private const string FirstName = "FirstName-DoNotLog";
    private const string LastName = "LastName-DoNotLog";
    private const string Email = "customer-do-not-log@example.com";
    private const string Phone = "+84-900-000-001";
    private const string ErrorMessage = "Declined: error-message-do-not-log";

    private readonly RecordingLogger<LoggingBehavior<GetCustomerQuery, ResultModel<CustomerTestDto>>> _logger = new();
    private readonly LoggingBehavior<GetCustomerQuery, ResultModel<CustomerTestDto>> _behavior;

    public LoggingBehaviorTests()
    {
        _behavior = new LoggingBehavior<GetCustomerQuery, ResultModel<CustomerTestDto>>(_logger);
    }

    [Fact]
    public async Task HandleAsync_When_ResponseCarriesPersonalData_Then_LogsNoneOfIt()
    {
        // Arrange
        var response = ResultModel<CustomerTestDto>.Create(CreateCustomer());

        // Act
        await _behavior.HandleAsync(new GetCustomerQuery(), () => Task.FromResult(response), CancellationToken.None);

        // Assert
        _logger.Entries.ShouldNotBeEmpty();
        _logger.Entries.ShouldAllBe(e =>
            !e.Text.Contains(FirstName) && !e.Text.Contains(LastName) && !e.Text.Contains(Email) && !e.Text.Contains(Phone));
        _logger.Entries.ShouldAllBe(e => e.Values.All(v => !v.Key.Contains("Response")));
    }

    [Fact]
    public async Task HandleAsync_When_HandlerSucceeds_Then_LogsTypeNameAndNoError()
    {
        // Arrange
        var response = ResultModel<CustomerTestDto>.Create(CreateCustomer());

        // Act
        await _behavior.HandleAsync(new GetCustomerQuery(), () => Task.FromResult(response), CancellationToken.None);

        // Assert
        var handled = _logger.Entries.Where(e => e.Message.Contains("handled")).ShouldHaveSingleItem();
        handled.Level.ShouldBe(LogLevel.Information);
        handled.Message.ShouldContain(nameof(GetCustomerQuery));
        handled.Value("IsError").ShouldBe(false);
    }

    [Fact]
    public async Task HandleAsync_When_HandlerReturnsAnError_Then_LogsTheOutcomeButNotTheMessage()
    {
        // Arrange - saga-step commands return an error result instead of throwing.
        var response = ResultModel<CustomerTestDto>.Create(null, isError: true, errorMessage: ErrorMessage);

        // Act
        await _behavior.HandleAsync(new GetCustomerQuery(), () => Task.FromResult(response), CancellationToken.None);

        // Assert
        _logger.Entries.Where(e => e.Message.Contains("handled")).ShouldHaveSingleItem().Value("IsError").ShouldBe(true);
        _logger.Entries.ShouldAllBe(e => !e.Text.Contains(ErrorMessage));
    }

    [Fact]
    public async Task HandleAsync_When_Handled_Then_ReturnsTheHandlersResponse()
    {
        // Arrange
        var response = ResultModel<CustomerTestDto>.Create(CreateCustomer());

        // Act
        var result = await _behavior.HandleAsync(new GetCustomerQuery(), () => Task.FromResult(response), CancellationToken.None);

        // Assert
        result.ShouldBeSameAs(response);
    }

    [Fact]
    public async Task HandleAsync_When_ResponseIsNull_Then_LogsIsErrorAsNull()
    {
        // Arrange - no handler returns null today; the behaviour must still not throw on one.
        static Task<ResultModel<CustomerTestDto>> ReturnNull() => Task.FromResult<ResultModel<CustomerTestDto>>(null!);

        // Act
        var result = await _behavior.HandleAsync(new GetCustomerQuery(), ReturnNull, CancellationToken.None);

        // Assert
        result.ShouldBeNull();
        _logger.Entries.Where(e => e.Message.Contains("handled")).ShouldHaveSingleItem().Value("IsError").ShouldBeNull();
    }

    private static CustomerTestDto CreateCustomer() => new()
    {
        Id = Guid.NewGuid(),
        FirstName = FirstName,
        LastName = LastName,
        Email = Email,
        Phone = Phone
    };

    public sealed class GetCustomerQuery : IQuery<CustomerTestDto>;

    /// <summary>Shaped like Orders' <c>OrderDetailDto</c>: a record, so <c>ToString()</c> prints every property.</summary>
    public sealed record CustomerTestDto
    {
        public Guid Id { get; init; }
        public required string FirstName { get; init; }
        public required string LastName { get; init; }
        public required string Email { get; init; }
        public string? Phone { get; init; }
    }

    private sealed record LogEntry(LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> Values, string Text)
    {
        public object? Value(string key) => Values.Single(v => v.Key == key).Value;
    }

    /// <summary>
    /// Keeps each entry's formatted message and structured values. <see cref="LogEntry.Text"/>
    /// renders every value both ways a sink can: with <see cref="Convert.ToString(object?)"/>, as
    /// OpenTelemetry exports it, and serialised in full, as a destructuring sink writes it.
    /// </summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? pairs.ToList() : [];
            var message = formatter(state, exception);
            var rendered = values.Select(v => $"{v.Key}={Convert.ToString(v.Value)} {Serialize(v.Value)}");

            Entries.Add(new LogEntry(logLevel, message, values, string.Join(" | ", [message, .. rendered])));
        }

        private static string Serialize(object? value) =>
            value is null ? "null" : JsonSerializer.Serialize(value, value.GetType());
    }
}
