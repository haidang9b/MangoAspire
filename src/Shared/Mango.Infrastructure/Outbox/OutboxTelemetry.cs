using System.Diagnostics;

namespace Mango.Infrastructure.Outbox;

/// <summary>
/// Keeps an event in the trace that enqueued it. <see cref="OutboxMessage.Create"/> stores the
/// current W3C trace context on the row; the relay publishes the row inside a span whose parent is
/// that context, so the event bus's publish span, and the consumer after it, continue the trace of
/// the request or message that raised the event instead of starting a new one.
/// </summary>
public static class OutboxTelemetry
{
    /// <summary>The relay's <see cref="System.Diagnostics.ActivitySource"/>; <c>AddOutbox</c> registers it with OpenTelemetry tracing.</summary>
    public const string ActivitySourceName = "Mango.Infrastructure.Outbox";

    internal static ActivitySource ActivitySource { get; } = new(ActivitySourceName);

    /// <summary>
    /// Starts the span the relay publishes <paramref name="message"/> in, as a child of the span
    /// that enqueued it. Returns <see langword="null"/> for a row without a stored context (written
    /// before BUG-TRACE-001, or outside any span) or with one that does not parse, and when nothing
    /// listens to the source; the publish then starts a new trace, as before.
    /// </summary>
    /// <remarks>
    /// The parent is marked remote: it was persisted, like a context read from message headers. That
    /// also keeps the trace id when the parent was not sampled: OpenTelemetry's default sampler
    /// creates an unrecorded span for a remote unsampled parent rather than none, and the event bus
    /// injects that span's context.
    /// <para>
    /// Never throws. A listener whose <c>Sample</c> or <c>ActivityStarted</c> throws would otherwise
    /// end the relay pass after the claim was saved, and repeated claims would abandon the row:
    /// telemetry must not cost an event. Such a failure only loses the span.
    /// </para>
    /// </remarks>
    internal static Activity? StartRelayActivity(OutboxMessage message)
    {
        if (!ActivitySource.HasListeners()
            || message.TraceParent is null
            || !ActivityContext.TryParse(message.TraceParent, message.TraceState, isRemote: true, out var parent))
        {
            return null;
        }

        var previous = Activity.Current;
        try
        {
            var activity = ActivitySource.StartActivity($"{EventName(message.EventType)} outbox relay", ActivityKind.Internal, parent);

            // Never the payload: events carry personal data.
            if (activity is { IsAllDataRequested: true })
            {
                activity.SetTag("messaging.message.id", message.Id.ToString());
                activity.SetTag("mango.outbox.attempt", message.Attempts);
            }

            return activity;
        }
        catch (Exception)
        {
            // ActivityStarted runs once the span is current: don't publish under a span nobody ends.
            Activity.Current = previous;
            return null;
        }
    }

    /// <summary><c>Namespace.Outer+CartCheckedOutEvent, Assembly</c> → <c>CartCheckedOutEvent</c>.</summary>
    private static string EventName(string eventType)
    {
        var typeName = eventType.Split(',', 2)[0];

        return typeName[(typeName.LastIndexOfAny(['.', '+']) + 1)..];
    }
}
