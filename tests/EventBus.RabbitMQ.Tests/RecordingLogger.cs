namespace EventBus.RabbitMQ.Tests;

/// <summary>
/// Keeps every log entry as the text an exporter would see: the formatted message, each
/// structured value rendered with <see cref="Convert.ToString(object?)"/> (what OpenTelemetry does
/// for non-primitive values) and the exception.
/// </summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Text)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
            ? pairs.Select(p => $"{p.Key}={Convert.ToString(p.Value)}")
            : [];

        Entries.Add((logLevel, string.Join(" | ", [formatter(state, exception), .. values, exception?.ToString() ?? ""])));
    }
}
