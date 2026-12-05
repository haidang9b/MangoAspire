using EventBus.Abstractions;
using EventBus.Events;
using Mango.Core.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using Polly;
using Polly.Retry;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace EventBus.RabbitMQ;

public sealed class RabbitMQEventBus(
    ILogger<RabbitMQEventBus> logger,
    IServiceProvider serviceProvider,
    IOptions<EventBusOptions> options,
    IOptions<EventBusSubscriptionInfo> subscriptionOptions,
    IOptions<RabbitMQInfo> rabbitMQoptions,
    RabbitMQTelemetry rabbitMQTelemetry)
    : IEventBus, IEventBusConsumerStatus, IDisposable, IHostedService
{
    private IConnection? _rabbitMQConnection;
    private readonly EventBusSubscriptionInfo _eventBusSubscriptionInfo = subscriptionOptions.Value;
    private readonly ActivitySource _activitySource = rabbitMQTelemetry.ActivitySource;
    private readonly ResiliencePipeline _pipeline = CreateResiliencePipeline(options.Value.RetryCount);
    private readonly TimeSpan _publishAttemptTimeout = options.Value.PublishAttemptTimeout;
    private readonly HashSet<string> _unroutableEvents = new(options.Value.UnroutableEvents, StringComparer.Ordinal);
    private readonly TextMapPropagator _propagator = rabbitMQTelemetry.Propagator;

    private readonly RabbitMQInfo _rabbitMQInfo = rabbitMQoptions.Value;
    private IChannel? _consumerChannel;
    private IChannel? _publishChannel;
    private readonly SemaphoreSlim _publishSemaphore = new(1, 1);
    private readonly string _queueName = options.Value.SubscriptionClientName;
    private readonly string _exchangeName = options.Value.DomainName;

    private readonly string _dlxExchangeName = $"{options.Value.DomainName}.dlx";
    private readonly string _dlqQueueName = $"{options.Value.SubscriptionClientName}.dlx";

    private static readonly CreateChannelOptions PublishChannelOptions = new(
        publisherConfirmationsEnabled: true,
        publisherConfirmationTrackingEnabled: true);

    // The consumer's start-up runs in the background (see StartAsync); these record how it went for
    // the rabbitmq-consumer health check. The error is written before the state.
    private readonly CancellationTokenSource _stopping = new();
    private Task _consumerStartup = Task.CompletedTask;
    private volatile ConsumerStartupState _consumerState = ConsumerStartupState.Starting;
    private Exception? _consumerError;

    // UTC ticks of ConsumingSince; 0 while not consuming. Reset when the consumer channel shuts down.
    private long _consumingSinceTicks;

    private bool _disposed;

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (disposing)
        {
            _consumerChannel?.Dispose();
            _publishChannel?.Dispose();
            _publishSemaphore.Dispose();
            _stopping.Dispose();
        }

        _disposed = true;
    }

    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default) where TEvent : class
    {
        var routingKey = EventRoutingKey.For(@event);

        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Creating RabbitMQ channel to publish event: ({EventName})", routingKey);
        }

        var messageBody = JsonSerializer.Serialize(@event, _eventBusSubscriptionInfo.JsonSerializerOptions);
        var body = Encoding.UTF8.GetBytes(messageBody);

        var activityName = $"{routingKey} publish";

        // ExecuteAsync, not Execute: the synchronous overload took the async lambda's Task as its
        // result, so a failed publish was never retried. ct is the caller's token.
        await _pipeline.ExecuteAsync(async ct =>
        {
            using var activity = _activitySource.StartActivity(activityName, ActivityKind.Client);

            // Depending on Sampling (and whether a listener is registered or not), the activity above may not be created.
            // If it is created, then propagate its context. If it is not created, the propagate the Current context, if any.

            ActivityContext contextToInject = default;
            if (activity != null)
            {
                contextToInject = activity.Context;
            }
            else if (Activity.Current != null)
            {
                contextToInject = Activity.Current.Context;
            }

            var properties = new BasicProperties()
            {
                DeliveryMode = DeliveryModes.Persistent
            };

            static void InjectTraceContextIntoBasicProperties(IBasicProperties props, string key, string value)
            {
                props.Headers ??= new Dictionary<string, object?>();
                props.Headers[key] = value;
            }

            _propagator.Inject(new PropagationContext(contextToInject, Baggage.Current), properties, InjectTraceContextIntoBasicProperties);

            SetActivityContext(activity, routingKey, "publish");

            // The wait for another publish is bounded by the caller's token only; the attempt's own
            // timeout starts once this publish has the channel.
            await _publishSemaphore.WaitAsync(ct);
            using var attemptTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attemptTimeout.CancelAfter(_publishAttemptTimeout);
            try
            {
                if (_publishChannel is null || !_publishChannel.IsOpen)
                {
                    _rabbitMQConnection = serviceProvider.GetRequiredService<IConnection>();

                    // Publisher confirms: BasicPublishAsync completes only once the broker has
                    // taken the message, and throws on a nack, so the outbox keeps the row for retry.
                    _publishChannel = await _rabbitMQConnection.CreateChannelAsync(PublishChannelOptions, attemptTimeout.Token);

                    // Declare exchange only when re-creating channel to ensure it exists
                    await _publishChannel.ExchangeDeclareAsync(exchange: _exchangeName, type: ExchangeType.Direct, cancellationToken: attemptTimeout.Token);
                }

                await _publishChannel.BasicPublishAsync(
                    exchange: _exchangeName,
                    routingKey: routingKey,
                    mandatory: true,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: attemptTimeout.Token);
            }
            catch (PublishException ex) when (ex.IsReturn)
            {
                // Confirmed, but no queue is bound for this routing key. The channel is fine.
                if (_unroutableEvents.Contains(routingKey))
                {
                    // Configured as having no subscriber (EventBus:UnroutableEvents): nothing to retry.
                    logger.LogDebug("Event {EventName} has no subscriber on exchange {Exchange}", routingKey, _exchangeName);
                    return;
                }

                // Usually the consumer has not bound its queue on this broker yet. Throw so the
                // outbox keeps the row and retries it; dropping it would lose the event.
                activity?.SetExceptionTags(ex);
                throw new UnroutableEventException(routingKey, _exchangeName, ex);
            }
            catch (OperationCanceledException ex) when (attemptTimeout.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                // The attempt's own timeout, not the caller: retryable.
                activity?.SetExceptionTags(ex);
                await ResetPublishChannelAsync();
                throw new TimeoutException($"The broker did not confirm {routingKey} within {_publishAttemptTimeout}.", ex);
            }
            catch (Exception ex)
            {
                activity?.SetExceptionTags(ex);
                await ResetPublishChannelAsync();
                throw;
            }
            finally
            {
                _publishSemaphore.Release();
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Drops the publish channel so the next attempt creates a fresh one. Async: the synchronous
    /// Dispose blocks a thread-pool thread on the abort, here while holding the publish semaphore.
    /// </summary>
    private async Task ResetPublishChannelAsync()
    {
        var channel = _publishChannel;
        _publishChannel = null;

        if (channel is null)
        {
            return;
        }

        try
        {
            await channel.AbortAsync();
            await channel.DisposeAsync();
        }
        catch (Exception ex)
        {
            // The publish already failed; a failed cleanup must not hide why.
            logger.LogDebug(ex, "Error disposing the RabbitMQ publish channel");
        }
    }

    /// <summary>Where the consumer's start-up stands, and why it failed; read by the health check.</summary>
    internal (ConsumerStartupState State, Exception? Error) ConsumerStartup => (_consumerState, _consumerError);

    /// <summary>False before the consumer channel exists and while it is closed (e.g. the broker restarted).</summary>
    internal bool IsConsumerChannelOpen => _consumerChannel?.IsOpen == true;

    internal string QueueName => _queueName;

    /// <summary>The consumer's start-up; it never faults (a failure is recorded in <see cref="ConsumerStartup"/>).</summary>
    internal Task ConsumerStartupTask => _consumerStartup;

    /// <inheritdoc />
    /// <remarks>
    /// Read lazily: a consumer whose channel is closed reports <see langword="null"/> and forgets its
    /// period, and the first read after the channel is open again starts a new one. The channel's
    /// shutdown event also resets it, so a break between two reads is not missed.
    /// </remarks>
    public DateTimeOffset? ConsumingSince
    {
        get
        {
            if (_consumerState != ConsumerStartupState.Consuming || !IsConsumerChannelOpen)
            {
                Interlocked.Exchange(ref _consumingSinceTicks, 0);
                return null;
            }

            var ticks = Interlocked.Read(ref _consumingSinceTicks);
            if (ticks == 0)
            {
                var now = DateTimeOffset.UtcNow.UtcTicks;
                var previous = Interlocked.CompareExchange(ref _consumingSinceTicks, now, 0);
                ticks = previous == 0 ? now : previous;
            }

            return new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Not awaited: the connection wait retries for as long as the broker is unreachable, and host
        // start-up (HTTP, /health) must not wait for it. Unlike the fire-and-forget task this
        // replaces, the outcome is kept and reported by the rabbitmq-consumer health check.
        _consumerStartup = Task.Run(() => StartConsumingAsync(_stopping.Token), CancellationToken.None);

        return Task.CompletedTask;
    }

    private async Task StartConsumingAsync(CancellationToken cancellationToken)
    {
        try
        {
            logger.LogInformation("Starting RabbitMQ connection on a background thread");

            _rabbitMQConnection = serviceProvider.GetRequiredService<IConnection>();

            for (var attempt = 1; ; attempt++)
            {
                await WaitForConnectionAsync(_rabbitMQConnection, cancellationToken);
                try
                {
                    await DeclareAndConsumeAsync(_rabbitMQConnection);
                    break;
                }
                catch (Exception ex) when (IsConnectionLevel(ex) && !cancellationToken.IsCancellationRequested)
                {
                    // The connection dropped between the wait and the declares: not a configuration
                    // error, so wait for the connection again instead of giving up for good.
                    var delay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt - 1), 30));
                    logger.LogWarning(ex, "RabbitMQ connection lost while starting the consumer for queue {QueueName}; retrying in {Delay}s",
                        _queueName, delay.TotalSeconds);
                    await DiscardConsumerChannelAsync();
                    await Task.Delay(delay, cancellationToken);
                }
            }

            Interlocked.Exchange(ref _consumingSinceTicks, DateTimeOffset.UtcNow.UtcTicks);
            _consumerState = ConsumerStartupState.Consuming;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The host stopped before the consumer started.
        }
        catch (Exception ex)
        {
            // A configuration error (access refused, a queue declared with other arguments) or
            // anything unexpected: retrying would not help, so the service keeps serving and reports it.
            _consumerError = ex;
            _consumerState = ConsumerStartupState.Failed;
            logger.LogError(ex, "Error starting RabbitMQ consumer for queue {QueueName}; the rabbitmq-consumer health check reports Unhealthy", _queueName);
        }
    }

    /// <summary>
    /// True for a failure of the connection or of a channel it took down (retry once the connection is
    /// back); false for a channel-level refusal (403 access refused, 404 not found, 405 resource locked,
    /// 406 precondition failed), which is a configuration error, and for anything unexpected.
    /// </summary>
    internal static bool IsConnectionLevel(Exception ex) => ex switch
    {
        OperationInterruptedException { ShutdownReason.ReplyCode: 403 or 404 or 405 or 406 } => false,
        OperationInterruptedException => true, // AlreadyClosedException included
        BrokerUnreachableException or SocketException or IOException => true,
        _ => false,
    };

    private async Task WaitForConnectionAsync(IConnection connection, CancellationToken cancellationToken)
    {
        // Retry until connection is open using ResiliencePipeline
        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>().Handle<SocketException>(),
                MaxRetryAttempts = int.MaxValue,
                DelayGenerator = context => ValueTask.FromResult((TimeSpan?)TimeSpan.FromSeconds(Math.Min(Math.Pow(2, context.AttemptNumber), 30))),
                OnRetry = args =>
                {
                    logger.LogWarning(args.Outcome.Exception, "Could not connect to RabbitMQ, retrying in {TimeOut}s", args.RetryDelay.TotalSeconds);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();

        await pipeline.ExecuteAsync(async ct =>
        {
            if (!connection.IsOpen)
            {
                throw new SocketException((int)SocketError.NotConnected);
            }
            await Task.CompletedTask;
        }, cancellationToken);
    }

    private async Task DeclareAndConsumeAsync(IConnection connection)
    {
        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Creating RabbitMQ consumer channel");
        }

        _consumerChannel = await connection.CreateChannelAsync();

        _consumerChannel.CallbackExceptionAsync += (sender, ea) =>
        {
            logger.LogWarning(ea.Exception, "Error with RabbitMQ consumer channel");
            return Task.CompletedTask;
        };

        // A break in consuming starts a new ConsumingSince period once the channel is open again.
        _consumerChannel.ChannelShutdownAsync += (sender, ea) =>
        {
            Interlocked.Exchange(ref _consumingSinceTicks, 0);
            return Task.CompletedTask;
        };

        // Declare Dead Letter Exchange and Queue
        await CreateDeadLetterExchangeAndQueue();
        await _consumerChannel.ExchangeDeclareAsync(
            exchange: _exchangeName,
            type: "direct");

        var queueArgs = new Dictionary<string, object?>
        {
            { "x-dead-letter-exchange", _dlxExchangeName }
        };

        await _consumerChannel.QueueDeclareAsync(
            queue: _queueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: queueArgs);

        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Starting RabbitMQ basic consume");
        }

        var consumer = new AsyncEventingBasicConsumer(_consumerChannel);

        consumer.ReceivedAsync += OnMessageReceived;

        await _consumerChannel.BasicConsumeAsync(
            queue: _queueName,
            autoAck: false,
            consumer: consumer);

        foreach (var (exchangeName, eventType) in _rabbitMQInfo.EventTypes)
        {
            // Make sure the exchange is created
            await _consumerChannel.ExchangeDeclareAsync(exchange: exchangeName, type: ExchangeType.Direct);

            var routingKey = EventRoutingKey.For(eventType);

            await _consumerChannel.QueueBindAsync(
                queue: _queueName,
                exchange: exchangeName,
                routingKey: routingKey);
        }
    }

    /// <summary>Drops a consumer channel left half set up by a lost connection, before a retry.</summary>
    private async Task DiscardConsumerChannelAsync()
    {
        var channel = _consumerChannel;
        _consumerChannel = null;

        if (channel is null)
        {
            return;
        }

        try
        {
            await channel.AbortAsync();
            await channel.DisposeAsync();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Error disposing the RabbitMQ consumer channel");
        }
    }

    private async Task CreateDeadLetterExchangeAndQueue()
    {
        if (_consumerChannel == null)
        {
            return;
        }

        await _consumerChannel.ExchangeDeclareAsync(
                exchange: _dlxExchangeName,
                type: ExchangeType.Fanout);

        await _consumerChannel.QueueDeclareAsync(
            queue: _dlqQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null);

        await _consumerChannel.QueueBindAsync(
            queue: _dlqQueueName,
            exchange: _dlxExchangeName,
            routingKey: string.Empty);
    }

    internal async Task OnMessageReceived(object sender, BasicDeliverEventArgs eventArgs)
    {
        static IEnumerable<string> ExtractTraceContextFromBasicProperties(IReadOnlyBasicProperties props, string key)
        {
            if (props.Headers != null && props.Headers.TryGetValue(key, out var value))
            {
                var bytes = value as byte[];
                if (bytes == null)
                {
                    return [];
                }
                return [Encoding.UTF8.GetString(bytes)];
            }
            return [];
        }

        // Extract the PropagationContext of the upstream parent from the message headers.
        var parentContext = _propagator.Extract(default, eventArgs.BasicProperties, ExtractTraceContextFromBasicProperties);
        Baggage.Current = parentContext.Baggage;

        // Start an activity with a name following the semantic convention of the OpenTelemetry messaging specification.
        // https://github.com/open-telemetry/semantic-conventions/blob/main/docs/messaging/messaging-spans.md
        var activityName = $"{eventArgs.RoutingKey} receive";

        using var activity = _activitySource.StartActivity(activityName, ActivityKind.Client, parentContext.ActivityContext);

        SetActivityContext(activity, eventArgs.RoutingKey, "receive");

        var eventName = eventArgs.RoutingKey;
        var message = Encoding.UTF8.GetString(eventArgs.Body.Span);

        // Never put the message body in a span, a log or an exception: events carry customer
        // data. A failed message is kept in full in the durable dead-letter queue. Since
        // SEC-PCI-001 events carry a payment token, not the card; messages dead-lettered before
        // that change may still hold card numbers and CVVs and must be purged by an operator.
        try
        {
            await ProcessEventAsync(eventName, message);

            if (_consumerChannel != null)
            {
                await _consumerChannel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error processing message for event {EventName}", eventName);

            activity?.SetExceptionTags(ex);

            await HandleDeadLetterMessageAsync(eventArgs, ex);
        }
    }

    private async Task HandleDeadLetterMessageAsync(BasicDeliverEventArgs eventArgs, Exception ex)
    {
        if (_consumerChannel != null)
        {
            var properties = new BasicProperties
            {
                DeliveryMode = DeliveryModes.Persistent,
                Headers = new Dictionary<string, object?>()
            };

            // Copy existing headers
            if (eventArgs.BasicProperties.Headers != null)
            {
                foreach (var header in eventArgs.BasicProperties.Headers)
                {
                    properties.Headers[header.Key] = header.Value;
                }
            }

            // Exception details
            properties.Headers["x-exception-message"] = ex.Message;
            properties.Headers["x-exception-stacktrace"] = ex.ToString();
            properties.Headers["x-original-routing-key"] = eventArgs.RoutingKey;

            var death = new Dictionary<string, object?>
            {
                { "count", 1L },
                { "exchange", _exchangeName },
                { "queue", _queueName },
                { "reason", "rejected" },
                { "routing-keys", new List<object> { eventArgs.RoutingKey } },
                { "time", DateTimeOffset.UtcNow.ToUnixTimeSeconds() }
            };

            // RabbitMQ expects x-death to be a list of tables
            var xDeath = new List<object> { death };
            properties.Headers["x-death"] = xDeath;

            // Flat headers as requested
            properties.Headers["x-first-death-exchange"] = _exchangeName;
            properties.Headers["x-first-death-queue"] = _queueName;
            properties.Headers["x-first-death-reason"] = "rejected";
            properties.Headers["x-last-death-exchange"] = _exchangeName;
            properties.Headers["x-last-death-queue"] = _queueName;
            properties.Headers["x-last-death-reason"] = $"rejected: {ex.Message}";

            // Publish to DLX
            await _consumerChannel.BasicPublishAsync(
                exchange: $"{_exchangeName}.dlx",
                routingKey: eventArgs.RoutingKey,
                mandatory: true,
                basicProperties: properties,
                body: eventArgs.Body);

            // Ack the original message
            await _consumerChannel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
        }
    }

    private async Task ProcessEventAsync(string eventName, string message)
    {
        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Processing RabbitMQ event: {EventName}", eventName);
        }

        await using var scope = serviceProvider.CreateAsyncScope();
        var eventType = _rabbitMQInfo.EventTypes
            .FirstOrDefault(x => EventRoutingKey.For(x.EventType) == eventName).EventType;
        if (eventType == null)
        {
            logger.LogWarning("Unable to resolve event type for event name {EventName}", eventName);
            return;
        }

        // Deserialize the event
        var integrationEvent = DeserializeMessage(message, eventType);

        if (integrationEvent == null)
        {
            logger.LogWarning("Unable to deserialize message to event type {EventType}", eventType.Name);
            return;
        }

        // Get the handler using the event type as the key
        var handler = scope.ServiceProvider.GetRequiredKeyedService<IIntegrationEventHandler>(eventType);
        await handler.HandleAsync(integrationEvent);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026:RequiresUnreferencedCode",
    Justification = "The 'JsonSerializer.IsReflectionEnabledByDefault' feature switch, which is set to false by default for trimmed .NET apps, ensures the JsonSerializer doesn't use Reflection.")]
    [UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode", Justification = "See above.")]
    private IntegrationEvent? DeserializeMessage(string message, Type eventType)
    {
        return JsonSerializer.Deserialize(message, eventType, _eventBusSubscriptionInfo.JsonSerializerOptions) as IntegrationEvent;
    }

    private static void SetActivityContext(Activity? activity, string routingKey, string operation)
    {
        if (activity is null) return;

        // These tags are added demonstrating the semantic conventions of the OpenTelemetry messaging specification
        // https://github.com/open-telemetry/semantic-conventions/blob/main/docs/messaging/messaging-spans.md
        activity.SetTag("messaging.system", "rabbitmq");
        activity.SetTag("messaging.destination_kind", "queue");
        activity.SetTag("messaging.operation", operation);
        activity.SetTag("messaging.destination.name", routingKey);
        activity.SetTag("messaging.rabbitmq.routing_key", routingKey);
    }

    private static ResiliencePipeline CreateResiliencePipeline(int retryCount)
    {
        var retryOptions = new RetryStrategyOptions
        {
            // An unroutable event is not a transport fault: an immediate retry cannot route it, and
            // waiting here would hold up every other publish. The caller (the outbox) retries it.
            ShouldHandle = new PredicateBuilder().Handle<Exception>(ex => ex is not UnroutableEventException).Handle<SocketException>(),
            MaxRetryAttempts = retryCount,
            DelayGenerator = (context) => ValueTask.FromResult(GenerateDelay(context.AttemptNumber))
        };

        // Each attempt is bounded inside PublishAsync (PublishAttemptTimeout), after it has taken
        // the publish semaphore, so a broker that never confirms (a resource alarm, say) cannot hold
        // the semaphore indefinitely and time spent waiting for another publish does not count.
        return new ResiliencePipelineBuilder()
            .AddRetry(retryOptions)
            .Build();

        // Capped like the connection retry in StartAsync. Uncapped, the default 10 retries could hold
        // one publish for over half an hour. Capped, the worst case is 11 attempts x
        // PublishAttemptTimeout plus about three minutes of delays; the outbox bounds it further
        // with its own PublishTimeout.
        static TimeSpan? GenerateDelay(int attempt)
        {
            return TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 30));
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // Ends a start-up still waiting for the broker, so it cannot open a channel after this.
        await _stopping.CancelAsync();
        try
        {
            await _consumerStartup.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The host's stop timeout ran out first.
        }

        if (_consumerChannel != null)
        {
            await _consumerChannel.CloseAsync(cancellationToken);
        }

        if (_publishChannel != null)
        {
            await _publishChannel.CloseAsync(cancellationToken);
        }
    }
}
