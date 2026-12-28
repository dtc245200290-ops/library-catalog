using System.Text;
using System.Text.Json;
using ClinicQueue.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace ClinicQueue.Worker;

public sealed class AppointmentRequestConsumer(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<AppointmentRequestConsumer> logger) : BackgroundService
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
        _channel.QueueDeclare(QueueNames.AppointmentRequests, durable: true, exclusive: false, autoDelete: false);
        _channel.BasicQos(0, 1, false);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += async (_, delivery) =>
        {
            try
            {
                var request = JsonSerializer.Deserialize<AppointmentRequested>(
                    Encoding.UTF8.GetString(delivery.Body.ToArray()));
                if (request is null)
                {
                    throw new JsonException("Appointment request payload was empty.");
                }

                await ProcessAsync(request, stoppingToken);
                _channel.BasicAck(delivery.DeliveryTag, multiple: false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to process appointment request; message will be requeued");
                _channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
            }
        };

        _channel.BasicConsume(QueueNames.AppointmentRequests, autoAck: false, consumer);
        logger.LogInformation("Listening for appointment requests on {QueueName}", QueueNames.AppointmentRequests);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task ProcessAsync(AppointmentRequested request, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClinicQueueDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var appointment = await db.Appointments
            .Include(item => item.QueueTicket)
            .FirstOrDefaultAsync(item => item.Id == request.AppointmentId, cancellationToken);
        if (appointment is null || appointment.Status == AppointmentStatuses.Cancelled
            || appointment.QueueTicket is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var serviceDate = DateOnly.FromDateTime(appointment.SlotStartUtc.UtcDateTime);
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            INSERT INTO "QueueCounters" ("DoctorId", "ServiceDate", "LastNumber")
            VALUES (@doctorId, @serviceDate, 1)
            ON CONFLICT ("DoctorId", "ServiceDate")
            DO UPDATE SET "LastNumber" = "QueueCounters"."LastNumber" + 1
            RETURNING "LastNumber";
            """;
        var doctorParameter = command.CreateParameter();
        doctorParameter.ParameterName = "doctorId";
        doctorParameter.Value = appointment.DoctorId;
        command.Parameters.Add(doctorParameter);
        var dateParameter = command.CreateParameter();
        dateParameter.ParameterName = "serviceDate";
        dateParameter.Value = serviceDate;
        command.Parameters.Add(dateParameter);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        if (result is null or DBNull)
        {
            throw new InvalidOperationException("Could not allocate a queue ticket number.");
        }

        var ticket = new QueueTicket
        {
            AppointmentId = appointment.Id,
            DoctorId = appointment.DoctorId,
            TicketNumber = Convert.ToInt32(result),
            ServiceDate = serviceDate,
            Status = QueueStatuses.Waiting
        };
        appointment.Status = AppointmentStatuses.Confirmed;
        db.QueueTickets.Add(ticket);
        db.OutboxMessages.Add(new OutboxMessage
        {
            QueueName = QueueNames.QueueEvents,
            Payload = RabbitQueuePublisher.Serialize(new QueueChanged(
                ticket.DoctorId,
                ticket.Id,
                appointment.Id,
                ticket.TicketNumber,
                appointment.PatientName,
                ticket.ServiceDate,
                ticket.Status))
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Created ticket {TicketNumber} for appointment {AppointmentId}",
            ticket.TicketNumber, appointment.Id);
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
