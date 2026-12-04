using EventBus.Events;
using System.Text.Json;

namespace Mango.Infrastructure.Outbox;

/// <summary>
/// An integration event waiting to be published, written in the same transaction as the
/// business change that raised it.
/// </summary>
/// <remarks>
/// The row's <see cref="Id"/> is the event's own <see cref="IntegrationEvent.Id"/>, so a relay
/// retry republishes the same Id and consumers' processed-message de-duplication still applies.
/// <para>
/// <see cref="Content"/> is the full event payload. Never log it: some events carry card data.
/// </para>
/// </remarks>
public class OutboxMessage
{
    internal const int EventTypeMaxLength = 512;

    internal const int LastErrorMaxLength = 2000;

    private OutboxMessage()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The CLR type as <c>Namespace.Type, Assembly</c>, without a version.</summary>
    public string EventType { get; private set; } = string.Empty;

    public string Content { get; private set; } = string.Empty;

    public OutboxMessageState State { get; private set; }

    /// <summary>How many times a relay has tried to publish the row.</summary>
    public int Attempts { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>
    /// When a relay may next pick the row up: the retry time while Pending, the claim expiry
    /// while InProgress.
    /// </summary>
    public DateTime NextAttemptAt { get; private set; }

    public DateTime? PublishedAt { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>The database transaction that wrote the row, for correlating with logs.</summary>
    public Guid? TransactionId { get; private set; }

    /// <summary>Changed on every update, so two relays cannot both claim the same row.</summary>
    public Guid ConcurrencyStamp { get; private set; }

    public static OutboxMessage Create(IntegrationEvent @event, Guid? transactionId, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(@event);

        var eventType = @event.GetType();

        return new OutboxMessage
        {
            Id = @event.Id,
            EventType = $"{eventType.FullName}, {eventType.Assembly.GetName().Name}",
            Content = JsonSerializer.Serialize(@event, eventType),
            State = OutboxMessageState.Pending,
            CreatedAt = utcNow,
            NextAttemptAt = utcNow,
            TransactionId = transactionId,
            ConcurrencyStamp = Guid.NewGuid()
        };
    }

    /// <summary>Rebuilds the event with its original Id and creation date.</summary>
    public object Deserialize()
    {
        var type = Type.GetType(EventType, throwOnError: true)!;

        return JsonSerializer.Deserialize(Content, type)
            ?? throw new InvalidOperationException($"Outbox message {Id} has an empty payload.");
    }

    internal void Claim(DateTime utcNow, TimeSpan claimDuration)
    {
        State = OutboxMessageState.InProgress;
        NextAttemptAt = utcNow + claimDuration;
        ConcurrencyStamp = Guid.NewGuid();
    }

    internal void MarkPublished(DateTime utcNow)
    {
        Attempts++;
        State = OutboxMessageState.Published;
        PublishedAt = utcNow;
        LastError = null;
        ConcurrencyStamp = Guid.NewGuid();
    }

    internal void MarkAttemptFailed(DateTime utcNow, string error, int maxAttempts, Func<int, TimeSpan> retryDelay)
    {
        Attempts++;
        LastError = error.Length > LastErrorMaxLength ? error[..LastErrorMaxLength] : error;

        if (Attempts >= maxAttempts)
        {
            State = OutboxMessageState.Failed;
        }
        else
        {
            State = OutboxMessageState.Pending;
            NextAttemptAt = utcNow + retryDelay(Attempts);
        }

        ConcurrencyStamp = Guid.NewGuid();
    }
}
