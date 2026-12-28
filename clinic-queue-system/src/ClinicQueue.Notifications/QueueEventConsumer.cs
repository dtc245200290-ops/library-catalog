using System.Text;
using System.Text.Json;
using ClinicQueue.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace ClinicQueue.Notifications;

public sealed class QueueEventConsumer(
    IHubContext<ClinicQueueHub> hub,
    IConfiguration configuration,
    ILogger<QueueEventConsumer> logger) : BackgroundService
{
    private IConnection? _connection;
    private IModel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = configuration["RabbitMQ:Host"] ?? "localhost",
            UserName = configuration["RabbitMQ:User"] ?? "guest",
            Password = configuration["RabbitMQ:Password"] ?? "guest",
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
            DispatchConsumersAsync = true
        };
        _connection = await ConnectWithRetryAsync(factory, stoppingToken);
        _channel = _connection.CreateModel();
        _channel.QueueDeclare(QueueNames.QueueEvents, durable: true, exclusive: false, autoDelete: false);
        _channel.BasicQos(0, 1, false);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += async (_, delivery) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<QueueChanged>(
                    Encoding.UTF8.GetString(delivery.Body.ToArray()));
                if (message is null)
                {
                    throw new JsonException("Queue event payload was empty.");
                }

                using var scope = logger.BeginScope(new Dictionary<string, object>
                {
                    ["DoctorId"] = message.DoctorId,
                    ["TicketId"] = message.TicketId
                });
                await hub.Clients.Group($"doctor-{message.DoctorId}").SendAsync(
                    "QueueUpdated", message, stoppingToken);
                _channel.BasicAck(delivery.DeliveryTag, multiple: false);
                logger.LogInformation("Broadcast queue update for ticket {TicketNumber}", message.TicketNumber);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to broadcast queue event; message will be requeued");
                _channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
            }
        };

        _channel.BasicConsume(QueueNames.QueueEvents, autoAck: false, consumer);
        logger.LogInformation("Listening for queue events on {QueueName}", QueueNames.QueueEvents);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task<IConnection> ConnectWithRetryAsync(
        ConnectionFactory factory,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                return factory.CreateConnection();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "RabbitMQ connection failed; retrying in five seconds");
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }
        }

        throw new OperationCanceledException(cancellationToken);
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        base.Dispose();
    }
}
