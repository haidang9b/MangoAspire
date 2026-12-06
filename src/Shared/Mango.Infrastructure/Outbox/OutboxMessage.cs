using EventBus.Events;
using System.Diagnostics;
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
/// <see cref="Content"/> is the full event payload. Never log it: some events carry personal data.
/// It is cleared on Failed rows after <see cref="OutboxOptions.FailedContentRetention"/>.
/// </para>
/// </remarks>
public class OutboxMessage
{
    internal const int EventTypeMaxLength = 512;

    internal const int LastErrorMaxLength = 2000;

    /// <summary>A W3C <c>traceparent</c>, version 00: <c>00-</c>, 32 + 16 hex digits, the flags.</summary>
    internal const int TraceParentMaxLength = 55;

    /// <summary>The <c>tracestate</c> length W3C asks every vendor to propagate.</summary>
    internal const int TraceStateMaxLength = 512;

    private OutboxMessage()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The CLR type as <c>Namespace.Type, Assembly</c>, without a version.</summary>
    public string EventType { get; private set; } = string.Empty;

    /// <summary>The JSON payload; <see langword="null"/> once redacted on an old Failed row.</summary>
    public string? Content { get; private set; }

    public OutboxMessageState State { get; private set; }

    /// <summary>
    /// How many times a relay has claimed the row to publish it. Counted at the claim, so an
    /// attempt that crashed the process still counts and a poison row eventually becomes Failed.
    /// </summary>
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

    /// <summary>
    /// The W3C <c>traceparent</c> of the span that enqueued the event (the request or the consumed
    /// message), so the relay publishes it in the same trace; <see langword="null"/> when there was
    /// none, and on rows written before BUG-TRACE-001.
    /// </summary>
    public string? TraceParent { get; private set; }

    /// <summary>That span's W3C <c>tracestate</c>, if any.</summary>
    public string? TraceState { get; private set; }

    /// <summary>
    /// Builds the row for <paramref name="event"/> and captures the current trace context
    /// (<see cref="Activity.Current"/>) into <see cref="TraceParent"/> and <see cref="TraceState"/>.
    /// </summary>
    public static OutboxMessage Create(IntegrationEvent @event, Guid? transactionId, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(@event);

        var eventType = @event.GetType();
        var (traceParent, traceState) = CaptureTraceContext(Activity.Current);

        return new OutboxMessage
        {
            Id = @event.Id,
            EventType = $"{eventType.FullName}, {eventType.Assembly.GetName().Name}",
            Content = JsonSerializer.Serialize(@event, eventType),
            State = OutboxMessageState.Pending,
            CreatedAt = utcNow,
            NextAttemptAt = utcNow,
            TransactionId = transactionId,
            ConcurrencyStamp = Guid.NewGuid(),
            TraceParent = traceParent,
            TraceState = traceState
        };
    }

    /// <summary>
    /// The span's W3C ids, sampled or not, so every hop keeps the trace id and sampling decision.
    /// A value that does not fit its column is dropped, never truncated (a cut <c>tracestate</c>
    /// could split a list member), so capturing can never fail the business save.
    /// </summary>
    private static (string? TraceParent, string? TraceState) CaptureTraceContext(Activity? activity)
    {
        if (activity is not { IdFormat: ActivityIdFormat.W3C, Id: { Length: <= TraceParentMaxLength } traceParent })
        {
            return (null, null);
        }

        var traceState = activity.TraceStateString;

        return (traceParent, traceState is { Length: <= TraceStateMaxLength } ? traceState : null);
    }

    /// <summary>Rebuilds the event with its original Id and creation date.</summary>
    public object Deserialize()
    {
        var type = Type.GetType(EventType, throwOnError: true)!;

        return JsonSerializer.Deserialize(Content ?? throw new InvalidOperationException($"Outbox message {Id} has no payload."), type)
            ?? throw new InvalidOperationException($"Outbox message {Id} has an empty payload.");
    }

    internal void Claim(DateTime utcNow, TimeSpan claimDuration)
    {
        Attempts++;
        State = OutboxMessageState.InProgress;
        NextAttemptAt = utcNow + claimDuration;
        ConcurrencyStamp = Guid.NewGuid();
    }

    internal void MarkPublished(DateTime utcNow)
    {
        State = OutboxMessageState.Published;
        PublishedAt = utcNow;
        LastError = null;
        ConcurrencyStamp = Guid.NewGuid();
    }

    /// <summary>Records a failed attempt: retry after the delay, or give up after <paramref name="maxAttempts"/>.</summary>
    internal void MarkAttemptFailed(DateTime utcNow, string error, int maxAttempts, Func<int, TimeSpan> retryDelay)
    {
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

    /// <summary>
    /// The broker accepted the event but no queue is bound for it yet. The event is still wanted, so
    /// the row stays Pending however long that takes: the claim's attempt is given back, so an
    /// unroutable row never reaches Failed (nothing would ever re-send it).
    /// </summary>
    internal void MarkUnroutable(DateTime utcNow, string error, TimeSpan retryDelay)
    {
        Attempts = Math.Max(0, Attempts - 1);
        LastError = error.Length > LastErrorMaxLength ? error[..LastErrorMaxLength] : error;
        State = OutboxMessageState.Pending;
        NextAttemptAt = utcNow + retryDelay;
        ConcurrencyStamp = Guid.NewGuid();
    }

    /// <summary>Gives up on a row whose claims never reported an outcome, e.g. it crashed the process each time.</summary>
    internal void MarkAbandoned()
    {
        State = OutboxMessageState.Failed;
        LastError = $"Claimed {Attempts} times without an outcome: the relay probably crashed while publishing it.";
        ConcurrencyStamp = Guid.NewGuid();
    }

    /// <summary>Drops the payload of an old Failed row; its metadata stays for inspection.</summary>
    internal void RedactContent()
    {
        Content = null;
        ConcurrencyStamp = Guid.NewGuid();
    }
}
