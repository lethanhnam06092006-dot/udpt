using System.Text;
using Library.Shared.Messaging;
using Library.Shared.Options;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Library.Api.Services;

public interface IRabbitMqPublisher : IAsyncDisposable
{
    Task PublishAsync(
        Guid messageId,
        string routingKey,
        string payloadJson,
        string correlationId,
        CancellationToken cancellationToken = default);

    Task<bool> CanConnectAsync(CancellationToken cancellationToken = default);
}

public sealed class RabbitMqPublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqPublisher> logger) : IRabbitMqPublisher
{
    private readonly RabbitMqOptions _options = options.Value;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;
    private bool _topologyDeclared;

    public async Task PublishAsync(
        Guid messageId,
        string routingKey,
        string payloadJson,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var channel = await EnsureChannelAsync(cancellationToken);
            var body = Encoding.UTF8.GetBytes(payloadJson);

            var properties = new BasicProperties
            {
                MessageId = messageId.ToString(),
                CorrelationId = correlationId,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
                Headers = new Dictionary<string, object?>
                {
                    [RabbitMqTopology.CorrelationIdHeader] = correlationId,
                    [RabbitMqTopology.RetryCountHeader] = 0
                }
            };

            await channel.BasicPublishAsync(
                exchange: _options.ExchangeName,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            logger.LogInformation(
                "Published message {MessageId} to exchange {Exchange} with routing key {RoutingKey}.",
                messageId, _options.ExchangeName, routingKey);
        }
        catch
        {
            await ResetConnectionUnlockedAsync();
            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken = default)
    {
        if (!await _lock.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken))
        {
            return _connection?.IsOpen == true;
        }

        try
        {
            await EnsureChannelAsync(cancellationToken);
            return _connection?.IsOpen == true && _channel?.IsOpen == true;
        }
        catch
        {
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<IChannel> EnsureChannelAsync(CancellationToken cancellationToken)
    {
        if (_connection is not { IsOpen: true })
        {
            await ResetConnectionUnlockedAsync();
            var factory = RabbitMqTopology.CreateConnectionFactory(_options, "library-api-publisher");
            _connection = await factory.CreateConnectionAsync(cancellationToken);
            _topologyDeclared = false;
            logger.LogInformation("Connected to RabbitMQ at {Host}:{Port}.", _options.HostName, _options.Port);
        }

        if (_channel is not { IsOpen: true })
        {
            if (_channel is not null)
            {
                await _channel.DisposeAsync();
            }
            _channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
            _topologyDeclared = false;
        }

        if (!_topologyDeclared)
        {
            await RabbitMqTopology.DeclareAsync(_channel, _options, cancellationToken);
            _topologyDeclared = true;
        }

        return _channel;
    }

    private async Task ResetConnectionUnlockedAsync()
    {
        _topologyDeclared = false;

        if (_channel is not null)
        {
            try { await _channel.DisposeAsync(); } catch { /* ignore cleanup errors */ }
            _channel = null;
        }

        if (_connection is not null)
        {
            try { await _connection.DisposeAsync(); } catch { /* ignore cleanup errors */ }
            _connection = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync();
        try
        {
            await ResetConnectionUnlockedAsync();
        }
        finally
        {
            _lock.Release();
            _lock.Dispose();
        }
    }
}
