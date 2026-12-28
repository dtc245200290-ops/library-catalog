using ClinicQueue.Shared;
using ClinicQueue.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDbContext<ClinicQueueDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("ClinicQueue")));
builder.Services.AddSingleton<RabbitQueuePublisher>();
builder.Services.AddHostedService(serviceProvider =>
    new OutboxDispatcher(
        serviceProvider.GetRequiredService<IServiceScopeFactory>(),
        serviceProvider.GetRequiredService<RabbitQueuePublisher>(),
        QueueNames.QueueEvents,
        serviceProvider.GetRequiredService<ILogger<OutboxDispatcher>>()));
builder.Services.AddHostedService<AppointmentRequestConsumer>();

await builder.Build().RunAsync();
