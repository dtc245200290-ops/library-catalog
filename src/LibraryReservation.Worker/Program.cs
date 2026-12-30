using LibraryReservation.Shared;
using LibraryReservation.Worker;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDbContext<LibraryDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Library")));
builder.Services.AddHostedService<ReservationRequestConsumer>();
await builder.Build().RunAsync();
