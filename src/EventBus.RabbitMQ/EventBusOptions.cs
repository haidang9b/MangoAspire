using System.ComponentModel.DataAnnotations;

namespace EventBus.RabbitMQ;

/// <summary>Bound from the <c>EventBus</c> section and validated at startup.</summary>
public class EventBusOptions
{
    /// <summary>
    /// Each subscription is a queue present for service listening to events
    /// Each message in subscription is an event, consumer will process base on routing key
    /// </summary>
    [Required(ErrorMessage = "EventBus:SubscriptionClientName is required: the queue this service consumes from.")]
    public required string SubscriptionClientName { get; set; }

    /// <summary>
    /// Domain name name is used to scope exchanges base on domain
    /// For example: "OrderService" => "orders.events
    /// </summary>
    [Required(ErrorMessage = "EventBus:DomainName is required: the exchange this service publishes to.")]
    public required string DomainName { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "EventBus:RetryCount must be 0 or more.")]
    public int RetryCount { get; set; } = 10;

    /// <summary>
    /// How many unacknowledged messages the broker hands this service's queue consumer at a time
    /// (<c>basic.qos</c>). Messages are still handled one at a time; the window only bounds how much
    /// of a backlog sits in the service's memory instead of in the queue.
    /// </summary>
    [Range(1, ushort.MaxValue, ErrorMessage = "EventBus:PrefetchCount must be at least 1: 0 means no limit, and the broker would push the whole queue to this service.")]
    public ushort PrefetchCount { get; set; } = 20;

    /// <summary>
    /// How long one publish attempt may take, counted from when it has the publish channel (waiting
    /// for another publish does not count), before it is retried.
    /// </summary>
    [PositiveTimeSpan(ErrorMessage = "EventBus:PublishAttemptTimeout must be positive.")]
    public TimeSpan PublishAttemptTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How many more times the queue consumer runs a handler that failed for a transient reason (a
    /// database error its provider reports as transient, such as a failover, or a timeout), each time
    /// in a new DI scope, before it dead-letters the message. The waits double from 1 s up to 30 s, so
    /// the default of 6 waits about a minute in all. Any other failure is dead-lettered at once; 0 turns
    /// the retry off.
    /// </summary>
    [Range(0, int.MaxValue, ErrorMessage = "EventBus:HandlerRetryCount must be 0 or more.")]
    public int HandlerRetryCount { get; set; } = 6;

    /// <summary>
    /// The longest a message's handler retries may go on: a retry is made only if it would start, its
    /// wait included, within this long of the first attempt. Each attempt already includes EF Core's own
    /// retries, so in a long database outage the time, not <see cref="HandlerRetryCount"/>, ends the
    /// retries, and one delivery holds the consumer for about this budget plus one attempt. It does not
    /// keep every delivery inside the broker's <c>consumer_timeout</c> (30 minutes by default): the
    /// prefetched deliveries queued behind it can wait up to <see cref="PrefetchCount"/> times that. If one
    /// times out, the broker closes the channel and the bus subscribes again; that is the safety net.
    /// </summary>
    [PositiveTimeSpan(ErrorMessage = "EventBus:HandlerRetryBudget must be positive.")]
    public TimeSpan HandlerRetryBudget { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Routing keys of events this service publishes that no service subscribes to. The broker
    /// returns them as unroutable; these are logged and counted as published. Any other unroutable
    /// event throws <see cref="EventBus.Abstractions.UnroutableEventException"/>, so the outbox retries it until a
    /// consumer has bound its queue.
    /// </summary>
    public List<string> UnroutableEvents { get; set; } = [];
}
