using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace ClinicQueue.Shared;

public sealed class RabbitQueuePublisher(IConfiguration configuration) : IDisposable
{
    private readonly object _connectionLock = new();
    private IConnection? _connection;

    public void Publish(string queueName, string payload)
    {
        var connection = GetConnection();
        using var channel = connection.CreateModel();
        channel.QueueDeclare(queueName, durable: true, exclusive: false, autoDelete: false);
        channel.ConfirmSelect();
        var properties = channel.CreateBasicProperties();
        properties.Persistent = true;
        properties.ContentType = "application/json";
        channel.BasicPublish("", queueName, properties, Encoding.UTF8.GetBytes(payload));
        channel.WaitForConfirmsOrDie();
    }

    public static string Serialize<T>(T message) => JsonSerializer.Serialize(message);

    private IConnection GetConnection()
    {
        lock (_connectionLock)
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            var factory = new ConnectionFactory
            {
                HostName = configuration["RabbitMQ:Host"] ?? "localhost",
                UserName = configuration["RabbitMQ:User"] ?? "guest",
                Password = configuration["RabbitMQ:Password"] ?? "guest",
                AutomaticRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
            };
            _connection?.Dispose();
            _connection = factory.CreateConnection();
            return _connection;
        }
    }

    public void Dispose()
    {
        lock (_connectionLock)
        {
            _connection?.Dispose();
            _connection = null;
        }
    }
}
