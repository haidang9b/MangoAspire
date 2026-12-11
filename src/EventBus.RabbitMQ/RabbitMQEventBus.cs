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
using System.Data.Common;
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
    RabbitMQTelemetry rabbitMQTelemetry,
    TimeProvider? timeProvider = null)
    : IEventBus, IEventBusConsumerStatus, IDisposable, IHostedService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private IConnection? _rabbitMQConnection;
    private readonly EventBusSubscriptionInfo _eventBusSubscriptionInfo = subscriptionOptions.Value;
    private readonly ActivitySource _activitySource = rabbitMQTelemetry.ActivitySource;
    private readonly ResiliencePipeline _pipeline = CreateResiliencePipeline(options.Value.RetryCount);
    private readonly ResiliencePipeline _handlerPipeline = CreateHandlerPipeline(
        options.Value.HandlerRetryCount, options.Value.HandlerRetryBudget, timeProvider ?? TimeProvider.System, logger);

    /// <summary>When a message's first handler attempt started (<see cref="TimeProvider.GetTimestamp"/>), for the retry budget.</summary>
    private static readonly ResiliencePropertyKey<long> FirstAttemptStartedAt = new("EventBus.FirstAttemptStartedAt");
    private readonly TimeSpan _publishAttemptTimeout = options.Value.PublishAttemptTimeout;
    private readonly HashSet<string> _unroutableEvents = new(options.Value.UnroutableEvents, StringComparer.Ordinal);
    private readonly TextMapPropagator _propagator = rabbitMQTelemetry.Propagator;

    private readonly RabbitMQInfo _rabbitMQInfo = rabbitMQoptions.Value;
    private readonly Dictionary<string, Type> _eventTypesByRoutingKey = MapEventTypesByRoutingKey(rabbitMQoptions.Value);
    private readonly ushort _prefetchCount = options.Value.PrefetchCount;
    private IChannel? _consumerChannel;
    private AsyncEventingBasicConsumer? _consumer;
    private IChannel? _publishChannel;
    private readonly SemaphoreSlim _publishSemaphore = new(1, 1);
    private readonly string _queueName = options.Value.SubscriptionClientName;
    private readonly string _exchangeName = options.Value.DomainName;

    private readonly string _dlxExchangeName = $"{options.Value.DomainName}.dlx";
    private readonly string _dlqQueueName = $"{options.Value.SubscriptionClientName}.dlx";

    private static readonly CreateChannelOptions PublishChannelOptions = new(
        publisherConfirmationsEnabled: true,
        publisherConfirmationTrackingEnabled: true);

    // The consumer's start-up runs in the background (see StartAsync), and again when the broker closes
    // its channel (see OnConsumerChannelShutdown); these record how it went for the rabbitmq-consumer
    // health check. The error is written before the state. The lock orders a restart against StopAsync.
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _restartLock = new();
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
            using var activity = _activitySource.StartActivity(activityName, ActivityKind.Producer);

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

    /// <summary>
    /// True while the consumer channel is open and the broker has the consumer registered: false before
    /// they exist, while the channel is closed (e.g. the broker restarted) and after the broker cancelled
    /// the consumer (e.g. its queue was deleted).
    /// </summary>
    internal bool IsConsuming => _consumerChannel?.IsOpen == true && _consumer?.IsRunning == true;

    internal string QueueName => _queueName;

    /// <summary>The consumer's start-up; it never faults (a failure is recorded in <see cref="ConsumerStartup"/>).</summary>
    internal Task ConsumerStartupTask => _consumerStartup;

    /// <summary>A set-up attempt that fails for a transient reason waits this long before the next one.</summary>
    internal static TimeSpan SetupRetryDelay(int attempt) => TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt - 1), 30));

    /// <inheritdoc />
    /// <remarks>
    /// Read lazily: while the consumer is not consuming (see <see cref="IsConsuming"/>) it reports
    /// <see langword="null"/> and forgets its period; the first read once it consumes again starts a
    /// new one. The channel's shutdown and the consumer's unregistration or shutdown also reset it, so
    /// a break between two reads is not missed.
    /// </remarks>
    public DateTimeOffset? ConsumingSince
    {
        get
        {
            if (_consumerState != ConsumerStartupState.Consuming || !IsConsuming)
            {
                ResetConsumingSince();
                return null;
            }

            var ticks = Interlocked.Read(ref _consumingSinceTicks);
            if (ticks == 0)
            {
                var now = _timeProvider.GetUtcNow().UtcTicks;
                var previous = Interlocked.CompareExchange(ref _consumingSinceTicks, now, 0);
                ticks = previous == 0 ? now : previous;

                // The consumer may have stopped while the period was being started.
                if (!IsConsuming)
                {
                    ResetConsumingSince();
                    return null;
                }
            }

            return new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    private void ResetConsumingSince() => Interlocked.Exchange(ref _consumingSinceTicks, 0);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Not awaited: the start-up retries for as long as the broker is unreachable (when the
        // connection is first created, and while it is not open), and host start-up (HTTP, /health)
        // must not wait for it. Unlike the fire-and-forget task this replaces, the outcome is kept and
        // reported by the rabbitmq-consumer health check.
        _consumerStartup = Task.Run(() => StartConsumingAsync(_stopping.Token), CancellationToken.None);

        return Task.CompletedTask;
    }

    private async Task StartConsumingAsync(CancellationToken cancellationToken)
    {
        try
        {
            logger.LogInformation("Starting RabbitMQ connection on a background thread");

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    // Inside the retry: Aspire creates the connection lazily, in the IConnection
                    // singleton's factory, which throws BrokerUnreachableException once its own connect
                    // retries are spent. The container does not cache that, so the next resolve connects again.
                    _rabbitMQConnection = serviceProvider.GetRequiredService<IConnection>();
                    await WaitForConnectionAsync(_rabbitMQConnection, cancellationToken);
                    await DeclareAndConsumeAsync(_rabbitMQConnection, cancellationToken);
                    break;
                }
                catch (Exception ex) when (IsTransientSetupFailure(ex) && !cancellationToken.IsCancellationRequested)
                {
                    // The broker was unreachable, or the connection dropped between the wait and the
                    // declares: not a configuration error, so try again instead of giving up for good.
                    var delay = SetupRetryDelay(attempt);
                    logger.LogWarning(ex, "Could not reach RabbitMQ while starting the consumer for queue {QueueName}; retrying in {Delay}s",
                        _queueName, delay.TotalSeconds);
                    await DiscardConsumerChannelAsync();
                    await Task.Delay(delay, _timeProvider, cancellationToken);
                }
            }

            Interlocked.Exchange(ref _consumingSinceTicks, _timeProvider.GetUtcNow().UtcTicks);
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
    /// True when a set-up attempt failed because the connection went away, so it is worth waiting for
    /// the connection and trying again: a close with 320 (connection forced) or 541 (internal error), a
    /// close the client library itself initiated (missed heartbeats, a broken socket), a socket or I/O
    /// error, an unreachable broker, or an RPC continuation timeout. Anything else is a configuration
    /// error or unexpected (403/404/405/406 channel refusals, 503/530/540 connection errors, …), and the
    /// consumer is reported as Failed instead of retrying for ever.
    /// </summary>
    internal static bool IsTransientSetupFailure(Exception ex) => ex switch
    {
        OperationInterruptedException { ShutdownReason: { } reason } =>
            reason.ReplyCode is 320 or 541 || reason.Initiator == ShutdownInitiator.Library,
        BrokerUnreachableException or SocketException or IOException or TimeoutException => true,
        _ => false,
    };

    /// <summary>
    /// True when database work (a handler, the stream reader's offset read) failed for a reason worth
    /// trying again: the exception, or one it wraps, is a <see cref="DbException"/> its provider reports
    /// as transient (a failover, a dropped connection) or a <see cref="TimeoutException"/>. The inner
    /// exceptions are walked because EF Core wraps the provider's error, in <c>DbUpdateException</c> or,
    /// once its own retries are spent, in <c>RetryLimitExceededException</c>.
    /// </summary>
    internal static bool IsTransientHandlerFailure(Exception ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is DbException { IsTransient: true } or TimeoutException)
            {
                return true;
            }
        }

        return false;
    }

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

    private async Task DeclareAndConsumeAsync(IConnection connection, CancellationToken cancellationToken)
    {
        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Creating RabbitMQ consumer channel");
        }

        var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        _consumerChannel = channel;

        channel.CallbackExceptionAsync += (sender, ea) =>
        {
            logger.LogWarning(ea.Exception, "Error with RabbitMQ consumer channel");
            return Task.CompletedTask;
        };

        // A break in consuming starts a new ConsumingSince period once it consumes again.
        channel.ChannelShutdownAsync += (sender, ea) =>
        {
            ResetConsumingSince();
            OnConsumerChannelShutdown(channel, ea);
            return Task.CompletedTask;
        };

        // Declare Dead Letter Exchange and Queue
        await CreateDeadLetterExchangeAndQueue(channel, cancellationToken);
        await channel.ExchangeDeclareAsync(
            exchange: _exchangeName,
            type: "direct",
            cancellationToken: cancellationToken);

        var queueArgs = new Dictionary<string, object?>
        {
            { "x-dead-letter-exchange", _dlxExchangeName }
        };

        await channel.QueueDeclareAsync(
            queue: _queueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: queueArgs,
            cancellationToken: cancellationToken);

        foreach (var (exchangeName, eventType) in _rabbitMQInfo.EventTypes)
        {
            // Make sure the exchange is created
            await channel.ExchangeDeclareAsync(exchange: exchangeName, type: ExchangeType.Direct, cancellationToken: cancellationToken);

            var routingKey = EventRoutingKey.For(eventType);

            await channel.QueueBindAsync(
                queue: _queueName,
                exchange: exchangeName,
                routingKey: routingKey,
                cancellationToken: cancellationToken);
        }

        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Starting RabbitMQ basic consume");
        }

        // Before consuming: without a prefetch window the broker pushes the queue's whole backlog
        // into this process as fast as it can, however slowly the handlers ack it.
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: _prefetchCount, global: false, cancellationToken);

        // Consume last, once every binding is in place: a set-up that fails part way has received
        // nothing that a retry on a new channel would have to account for.
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += OnMessageReceived;
        consumer.UnregisteredAsync += (sender, ea) =>
        {
            ResetConsumingSince();
            return Task.CompletedTask;
        };
        consumer.ShutdownAsync += (sender, ea) =>
        {
            ResetConsumingSince();
            return Task.CompletedTask;
        };
        _consumer = consumer;

        await channel.BasicConsumeAsync(
            queue: _queueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Subscribes again when the consumer channel closes and we did not close it: e.g. the broker
    /// closes it with 406 when a delivery stays unacknowledged past its consumer_timeout. The client
    /// recovers channels only with their connection, never one the broker closed, so without this the
    /// service would consume nothing until restarted. Health is Degraded until it consumes again.
    /// </summary>
    private void OnConsumerChannelShutdown(IChannel channel, ShutdownEventArgs reason)
    {
        // Our own close (StopAsync, Dispose, a set-up retry dropping the channel), or a channel already replaced.
        if (reason.Initiator == ShutdownInitiator.Application || !ReferenceEquals(channel, _consumerChannel))
        {
            return;
        }

        lock (_restartLock)
        {
            // Never while stopping, and one restart at a time: while a start-up (or restart) runs, the
            // state is Starting and that start-up deals with its own channel's failures.
            if (_stopping.IsCancellationRequested || _consumerState != ConsumerStartupState.Consuming)
            {
                return;
            }

            _consumerState = ConsumerStartupState.Starting;
            logger.LogWarning("The RabbitMQ consumer channel for queue {QueueName} was closed ({ReplyCode} {ReplyText}); subscribing again",
                _queueName, reason.ReplyCode, reason.ReplyText);

            // The old channel is dropped first, so a connection recovery cannot bring its consumer back
            // beside the new one; off this event's thread, because closing a channel from its own
            // shutdown handler can deadlock the client.
            var stopping = _stopping.Token;
            _consumerStartup = Task.Run(async () =>
            {
                await DiscardConsumerChannelAsync();
                await StartConsumingAsync(stopping);
            }, CancellationToken.None);
        }
    }

    /// <summary>Drops a consumer channel left half set up by a lost connection, before a retry.</summary>
    private async Task DiscardConsumerChannelAsync()
    {
        var channel = _consumerChannel;
        _consumerChannel = null;
        _consumer = null;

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

    private async Task CreateDeadLetterExchangeAndQueue(IChannel channel, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(
                exchange: _dlxExchangeName,
                type: ExchangeType.Fanout,
                cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: _dlqQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: _dlqQueueName,
            exchange: _dlxExchangeName,
            routingKey: string.Empty,
            cancellationToken: cancellationToken);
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

        using var activity = _activitySource.StartActivity(activityName, ActivityKind.Consumer, parentContext.ActivityContext);

        SetActivityContext(activity, eventArgs.RoutingKey, "receive");

        var eventName = eventArgs.RoutingKey;
        var message = Encoding.UTF8.GetString(eventArgs.Body.Span);

        // Never put the message body in a span, a log or an exception: events carry customer
        // data. A failed message is kept in full in the durable dead-letter queue. Since
        // SEC-PCI-001 events carry a payment token, not the card; messages dead-lettered before
        // that change may still hold card numbers and CVVs and must be purged by an operator.
        // Ack (or dead-letter) on the channel that delivered the message: a delivery tag means nothing
        // on any other channel, e.g. one a set-up retry created after this delivery started.
        var channel = (sender as IAsyncBasicConsumer)?.Channel;

        // Keyed by the event name, so a retry's warning says which event it retries.
        var context = ResilienceContextPool.Shared.Get(eventName, _stopping.Token);
        context.Properties.Set(FirstAttemptStartedAt, _timeProvider.GetTimestamp());
        try
        {
            // The stopping token reaches the handler, so a shutdown stops the work in progress. A
            // transient failure (a database failover, a timeout) runs the handler again, in a new DI
            // scope (ProcessEventAsync creates one per call) so a failed DbContext is never reused;
            // handlers are idempotent, so that is safe.
            await _handlerPipeline.ExecuteAsync(
                async ctx => await ProcessEventAsync(eventName, message, ctx.CancellationToken), context);

            if (channel != null)
            {
                await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Stopped mid-handler or while waiting to retry it: neither ack nor dead-letter. The broker
            // redelivers an unacked message when its channel closes, and the handlers are idempotent;
            // dead-lettering it here would turn every restart into lost messages.
            logger.LogInformation("Stopping: {EventName} was left unacknowledged for redelivery", eventName);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error processing message for event {EventName}", eventName);

            activity?.SetExceptionTags(ex);

            await HandleDeadLetterMessageAsync(channel, eventArgs, ex);
        }
        finally
        {
            ResilienceContextPool.Shared.Return(context);
        }
    }

    private async Task HandleDeadLetterMessageAsync(IChannel? channel, BasicDeliverEventArgs eventArgs, Exception ex)
    {
        if (channel != null)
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
            await channel.BasicPublishAsync(
                exchange: $"{_exchangeName}.dlx",
                routingKey: eventArgs.RoutingKey,
                mandatory: true,
                basicProperties: properties,
                body: eventArgs.Body);

            // Ack the original message
            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
        }
    }

    private async Task ProcessEventAsync(string eventName, string message, CancellationToken cancellationToken)
    {
        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("Processing RabbitMQ event: {EventName}", eventName);
        }

        await using var scope = serviceProvider.CreateAsyncScope();
        if (!_eventTypesByRoutingKey.TryGetValue(eventName, out var eventType))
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
        await handler.HandleAsync(integrationEvent, cancellationToken);
    }

    /// <summary>
    /// The subscribed event types by routing key, built once: resolving a routing key per message
    /// used to read every subscribed type's attributes. The first subscription of a routing key wins,
    /// as it did in that scan.
    /// </summary>
    private static Dictionary<string, Type> MapEventTypesByRoutingKey(RabbitMQInfo rabbitMQInfo)
    {
        var map = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var (_, eventType) in rabbitMQInfo.EventTypes)
        {
            map.TryAdd(EventRoutingKey.For(eventType), eventType);
        }

        return map;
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
        var builder = new ResiliencePipelineBuilder();

        // Polly needs at least one retry; 0 turns retrying off.
        if (retryCount > 0)
        {
            builder.AddRetry(retryOptions);
        }

        return builder.Build();

        // Capped like the connection retry in StartAsync. Uncapped, the default 10 retries could hold
        // one publish for over half an hour. Capped, the worst case is 11 attempts x
        // PublishAttemptTimeout plus about three minutes of delays; the outbox bounds it further
        // with its own PublishTimeout.
        static TimeSpan? GenerateDelay(int attempt)
        {
            return TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 30));
        }
    }

    /// <summary>
    /// Runs a handler again while it fails for a transient reason (<see cref="IsTransientHandlerFailure"/>),
    /// up to <paramref name="retryCount"/> times with the stream consumer's backoff (1 s, 2 s, 4 s … 30 s),
    /// so a database failover longer than EF's own retries does not dead-letter the message. A retry is
    /// made only if it would start, wait included, before <paramref name="budget"/> has passed since the
    /// first attempt: each attempt includes EF's own retries, so the count alone does not bound the time.
    /// Never once the service is stopping: that leaves the message unacknowledged for redelivery, as before.
    /// </summary>
    private static ResiliencePipeline CreateHandlerPipeline(int retryCount, TimeSpan budget, TimeProvider timeProvider, ILogger logger)
    {
        var builder = new ResiliencePipelineBuilder { TimeProvider = timeProvider };

        // Polly needs at least one retry; 0 turns retrying off.
        if (retryCount > 0)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                // Polly passes the same attempt number to ShouldHandle and DelayGenerator, so the wait
                // checked against the budget here is the one DelayGenerator then returns.
                ShouldHandle = args => ValueTask.FromResult(
                    !args.Context.CancellationToken.IsCancellationRequested
                    && args.Outcome.Exception is { } ex
                    && IsTransientHandlerFailure(ex)
                    && args.Context.Properties.TryGetValue(FirstAttemptStartedAt, out var startedAt)
                    && timeProvider.GetElapsedTime(startedAt) + HandlerRetryDelay(args.AttemptNumber) < budget),
                MaxRetryAttempts = retryCount,
                DelayGenerator = args => ValueTask.FromResult((TimeSpan?)HandlerRetryDelay(args.AttemptNumber)),
                OnRetry = args =>
                {
                    logger.LogWarning(args.Outcome.Exception, "Transient failure handling {EventName}; retry {Attempt} of {RetryCount} in {Delay}s",
                        args.Context.OperationKey, args.AttemptNumber + 1, retryCount, args.RetryDelay.TotalSeconds);
                    return ValueTask.CompletedTask;
                }
            });
        }

        return builder.Build();
    }

    /// <summary>The wait before a handler's retry: 1 s, doubling to at most 30 s (Polly's attempt number starts at 0).</summary>
    private static TimeSpan HandlerRetryDelay(int attemptNumber) => TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attemptNumber), 30));

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // Ends a start-up (or restart) still waiting for the broker, so it cannot open a channel after
        // this. Read under the lock: a restart begun before the cancel is awaited, and none begins after it.
        await _stopping.CancelAsync();
        Task startup;
        lock (_restartLock)
        {
            startup = _consumerStartup;
        }

        try
        {
            await startup.WaitAsync(cancellationToken);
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
