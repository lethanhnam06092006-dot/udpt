using System.Text;
using System.Text.Json;
using Library.Shared.Contracts;
using Library.Shared.Data;
using Library.Shared.Messaging;
using Library.Shared.Options;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Library.Worker;

public sealed class ReservationConsumerWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> rabbitOptions,
    ILogger<ReservationConsumerWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly RabbitMqOptions _options = rabbitOptions.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Ensure schema exists even if Worker starts before API
        using (var initScope = scopeFactory.CreateScope())
        {
            var db = initScope.ServiceProvider.GetRequiredService<LibraryDbContext>();
            await DbInitializer.InitializeAsync(db, logger, stoppingToken);
        }

        var reconnectDelay = TimeSpan.FromSeconds(Math.Max(2, _options.ReconnectDelaySeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            IConnection? connection = null;
            IChannel? channel = null;

            try
            {
                var factory = RabbitMqTopology.CreateConnectionFactory(_options, "library-reservation-worker");
                connection = await factory.CreateConnectionAsync(stoppingToken);
                channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await RabbitMqTopology.DeclareAsync(channel, _options, stoppingToken);
                await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

                var connectionLost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                connection.ConnectionShutdownAsync += (_, args) =>
                {
                    logger.LogWarning("RabbitMQ connection shut down: {ReplyText}", args.ReplyText);
                    connectionLost.TrySetResult();
                    return Task.CompletedTask;
                };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, eventArgs) =>
                {
                    await HandleDeliveryAsync(channel, eventArgs, stoppingToken);
                };

                await channel.BasicConsumeAsync(
                    queue: _options.ReservationQueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation(
                    "ReservationConsumerWorker listening on queue '{Queue}' (host {Host}:{Port}, max retries: {MaxRetries}).",
                    _options.ReservationQueueName, _options.HostName, _options.Port, _options.MaxRetries);

                using var reg = stoppingToken.Register(() => connectionLost.TrySetResult());
                await connectionLost.Task;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Worker connection to RabbitMQ ({Host}:{Port}) failed. Retrying in {Delay}s...",
                    _options.HostName, _options.Port, reconnectDelay.TotalSeconds);
            }
            finally
            {
                if (channel is not null)
                {
                    try { await channel.DisposeAsync(); } catch { /* ignore */ }
                }
                if (connection is not null)
                {
                    try { await connection.DisposeAsync(); } catch { /* ignore */ }
                }
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(reconnectDelay, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        logger.LogInformation("ReservationConsumerWorker stopped.");
    }

    private async Task HandleDeliveryAsync(
        IChannel channel,
        BasicDeliverEventArgs eventArgs,
        CancellationToken cancellationToken)
    {
        var bodyBytes = eventArgs.Body.ToArray();
        var correlationId = eventArgs.BasicProperties?.CorrelationId;
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            correlationId = eventArgs.BasicProperties?.MessageId ?? Guid.NewGuid().ToString("N");
        }

        using var scopeLog = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });
        var retryCount = RabbitMqTopology.ReadRetryCount(eventArgs.BasicProperties);

        ReservationRequestedMessage? message;
        try
        {
            var json = Encoding.UTF8.GetString(bodyBytes);
            message = JsonSerializer.Deserialize<ReservationRequestedMessage>(json, JsonOptions);
            if (message is null || message.ReservationId == Guid.Empty)
            {
                throw new InvalidOperationException("Deserialized message payload is null or missing ReservationId.");
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Malformed message received on '{Queue}'; routing directly to DLQ '{Dlq}'.",
                _options.ReservationQueueName, _options.DeadLetterQueueName);
            await PublishToExchangeAsync(
                channel,
                _options.DeadLetterExchangeName,
                _options.DeadLetterRoutingKey,
                bodyBytes,
                eventArgs.BasicProperties,
                retryCount,
                ex.Message,
                cancellationToken);
            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken);
            return;
        }

        try
        {
            logger.LogInformation(
                "Processing message {MessageId} for reservation {ReservationId} (attempt {Attempt}/{Max}).",
                message.MessageId, message.ReservationId, retryCount + 1, _options.MaxRetries + 1);

            using var scope = scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<ReservationProcessor>();
            var outcome = await processor.ProcessAsync(message, cancellationToken);

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken);
            logger.LogInformation(
                "Acknowledged message {MessageId} (reservation {ReservationId}, outcome: {Outcome}, duplicate: {Duplicate}).",
                message.MessageId, message.ReservationId, outcome.Status, outcome.AlreadyProcessed);
        }
        catch (Exception ex)
        {
            if (retryCount < _options.MaxRetries)
            {
                var nextRetry = retryCount + 1;
                logger.LogWarning(
                    ex,
                    "Transient failure processing reservation {ReservationId}. Scheduling retry {Retry}/{Max} via '{RetryQueue}'.",
                    message.ReservationId, nextRetry, _options.MaxRetries, _options.RetryQueueName);

                await PublishToExchangeAsync(
                    channel,
                    _options.RetryExchangeName,
                    _options.RetryRoutingKey,
                    bodyBytes,
                    eventArgs.BasicProperties,
                    nextRetry,
                    ex.Message,
                    cancellationToken);
            }
            else
            {
                logger.LogError(
                    ex,
                    "Exhausted {MaxRetries} retries for reservation {ReservationId}. Moving message to DLQ '{Dlq}'.",
                    _options.MaxRetries, message.ReservationId, _options.DeadLetterQueueName);

                await PublishToExchangeAsync(
                    channel,
                    _options.DeadLetterExchangeName,
                    _options.DeadLetterRoutingKey,
                    bodyBytes,
                    eventArgs.BasicProperties,
                    retryCount,
                    ex.Message,
                    cancellationToken);
            }

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken);
        }
    }

    private static async Task PublishToExchangeAsync(
        IChannel channel,
        string exchange,
        string routingKey,
        byte[] body,
        IReadOnlyBasicProperties? originalProps,
        int retryCount,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, object?>();
        if (originalProps?.Headers is not null)
        {
            foreach (var kvp in originalProps.Headers)
            {
                headers[kvp.Key] = kvp.Value;
            }
        }

        headers[RabbitMqTopology.RetryCountHeader] = retryCount;
        headers[RabbitMqTopology.ErrorReasonHeader] = errorMessage.Length > 500 ? errorMessage[..500] : errorMessage;

        var properties = new BasicProperties
        {
            MessageId = originalProps?.MessageId ?? Guid.NewGuid().ToString(),
            CorrelationId = originalProps?.CorrelationId ?? Guid.NewGuid().ToString("N"),
            ContentType = originalProps?.ContentType ?? "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            Headers = headers
        };

        await channel.BasicPublishAsync(
            exchange: exchange,
            routingKey: routingKey,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: cancellationToken);
    }
}
