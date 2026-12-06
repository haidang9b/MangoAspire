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
    /// How long one publish attempt may take, counted from when it has the publish channel (waiting
    /// for another publish does not count), before it is retried.
    /// </summary>
    [PositiveTimeSpan(ErrorMessage = "EventBus:PublishAttemptTimeout must be positive.")]
    public TimeSpan PublishAttemptTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Routing keys of events this service publishes that no service subscribes to. The broker
    /// returns them as unroutable; these are logged and counted as published. Any other unroutable
    /// event throws <see cref="EventBus.Abstractions.UnroutableEventException"/>, so the outbox retries it until a
    /// consumer has bound its queue.
    /// </summary>
    public List<string> UnroutableEvents { get; set; } = [];
}
