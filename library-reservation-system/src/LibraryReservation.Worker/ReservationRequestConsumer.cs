using System.Text;
using System.Text.Json;
using LibraryReservation.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace LibraryReservation.Worker;

public sealed class ReservationRequestConsumer(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ReservationRequestConsumer> logger) : BackgroundService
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
        _channel.QueueDeclare(QueueNames.ReservationRequests, durable: true, exclusive: false, autoDelete: false);
        _channel.BasicQos(0, 1, false);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += async (_, delivery) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<ReservationRequested>(
                    Encoding.UTF8.GetString(delivery.Body.ToArray()));
                if (message is null)
                {
                    throw new JsonException("Reservation request payload was empty.");
                }

                await ProcessAsync(message, stoppingToken);
                _channel.BasicAck(delivery.DeliveryTag, multiple: false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Reservation processing failed; message will be requeued");
                _channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
            }
        };

        _channel.BasicConsume(QueueNames.ReservationRequests, autoAck: false, consumer);
        logger.LogInformation("Listening on {QueueName}", QueueNames.ReservationRequests);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task ProcessAsync(ReservationRequested message, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LibraryDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var connection = db.Database.GetDbConnection();
        await using var reservationLock = connection.CreateCommand();
        reservationLock.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        reservationLock.CommandText = """
            SELECT "Id" FROM "Reservations" WHERE "Id" = @reservationId FOR UPDATE;
            """;
        var reservationParameter = reservationLock.CreateParameter();
        reservationParameter.ParameterName = "reservationId";
        reservationParameter.Value = message.ReservationId;
        reservationLock.Parameters.Add(reservationParameter);
        var lockedId = await reservationLock.ExecuteScalarAsync(cancellationToken);
        if (lockedId is null or DBNull)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var reservation = await db.Reservations
            .FirstOrDefaultAsync(item => item.Id == message.ReservationId, cancellationToken);
        if (reservation is null || reservation.Status != ReservationStatuses.Pending)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE "Books"
            SET "AvailableCopies" = "AvailableCopies" - 1
            WHERE "Id" = @bookId AND "AvailableCopies" > 0;
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "bookId";
        parameter.Value = reservation.BookId;
        command.Parameters.Add(parameter);
        var changed = await command.ExecuteNonQueryAsync(cancellationToken);

        reservation.Status = changed == 1
            ? ReservationStatuses.Reserved
            : ReservationStatuses.Rejected;
        reservation.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Reservation {ReservationId} processed as {Status}",
            reservation.Id, reservation.Status);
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
                logger.LogError(exception, "RabbitMQ unavailable; retrying in five seconds");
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
