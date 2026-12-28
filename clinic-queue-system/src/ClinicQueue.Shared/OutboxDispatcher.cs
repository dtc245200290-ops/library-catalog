using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ClinicQueue.Shared;

public sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    RabbitQueuePublisher publisher,
    string queueName,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var foundMessages = false;
                await using (var scope = scopeFactory.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<ClinicQueueDbContext>();
                    var messages = await db.OutboxMessages
                        .Where(message => message.ProcessedAtUtc == null && message.QueueName == queueName)
                        .OrderBy(message => message.CreatedAtUtc)
                        .Take(25)
                        .ToListAsync(stoppingToken);
                    foundMessages = messages.Count > 0;

                    foreach (var message in messages)
                    {
                        publisher.Publish(message.QueueName, message.Payload);
                        message.ProcessedAtUtc = DateTimeOffset.UtcNow;
                        await db.SaveChangesAsync(stoppingToken);
                        logger.LogInformation("Published outbox message {MessageId} to {QueueName}",
                            message.Id, message.QueueName);
                    }
                }

                if (!foundMessages)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Outbox dispatch failed for queue {QueueName}; retrying",
                    queueName);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
