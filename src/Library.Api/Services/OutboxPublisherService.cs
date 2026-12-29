using Library.Shared.Data;
using Library.Shared.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Library.Api.Services;

public sealed class OutboxPublisherService(
    IServiceScopeFactory scopeFactory,
    IRabbitMqPublisher publisher,
    IOptions<OutboxOptions> outboxOptions,
    ILogger<OutboxPublisherService> logger) : BackgroundService
{
    private readonly OutboxOptions _options = outboxOptions.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, _options.PollIntervalSeconds));
        logger.LogInformation("OutboxPublisherService started (poll interval: {Interval}s).", interval.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishPendingBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Outbox publish cycle failed; will retry on next poll.");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task PublishPendingBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LibraryDbContext>();

        var pendingMessages = await db.OutboxMessages
            .Where(m => m.PublishedAt == null)
            .OrderBy(m => m.CreatedAt)
            .Take(Math.Max(1, _options.BatchSize))
            .ToListAsync(cancellationToken);

        if (pendingMessages.Count == 0)
        {
            return;
        }

        logger.LogInformation("OutboxPublisherService found {Count} unpublished message(s).", pendingMessages.Count);

        foreach (var message in pendingMessages)
        {
            using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = message.CorrelationId }))
            {
                try
                {
                    await publisher.PublishAsync(
                        message.Id,
                        message.RoutingKey,
                        message.Payload,
                        message.CorrelationId,
                        cancellationToken);

                    message.PublishedAt = DateTimeOffset.UtcNow;
                    message.LastError = null;
                    await db.SaveChangesAsync(cancellationToken);

                    logger.LogInformation("Outbox message {MessageId} delivered to RabbitMQ.", message.Id);
                }
                catch (Exception ex)
                {
                    message.RetryCount++;
                    message.LastError = ex.Message.Length > 950 ? ex.Message[..950] : ex.Message;
                    await db.SaveChangesAsync(cancellationToken);

                    logger.LogWarning(
                        ex,
                        "Failed to publish outbox message {MessageId} (attempt {Attempt}). Stopping current batch until broker recovers.",
                        message.Id, message.RetryCount);
                    break;
                }
            }
        }
    }
}
