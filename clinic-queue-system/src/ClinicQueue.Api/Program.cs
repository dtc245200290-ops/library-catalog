using System.Text.Json;
using ClinicQueue.Shared;
using Microsoft.EntityFrameworkCore;
using Npgsql;

if (args.Contains("--health-check", StringComparer.Ordinal))
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        var response = await client.GetAsync("http://127.0.0.1:8080/health");
        Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException)
    {
        Environment.ExitCode = 1;
    }

    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<ClinicQueueDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("ClinicQueue")));
builder.Services.AddSingleton<RabbitQueuePublisher>();
builder.Services.AddHostedService(serviceProvider =>
    new OutboxDispatcher(
        serviceProvider.GetRequiredService<IServiceScopeFactory>(),
        serviceProvider.GetRequiredService<RabbitQueuePublisher>(),
        QueueNames.AppointmentRequests,
        serviceProvider.GetRequiredService<ILogger<OutboxDispatcher>>()));

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ClinicQueueDbContext>();
    await db.Database.EnsureCreatedAsync();
}

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/doctors", async (ClinicQueueDbContext db, CancellationToken cancellationToken) =>
    Results.Ok(await db.Doctors
        .Where(doctor => doctor.IsActive)
        .OrderBy(doctor => doctor.Id)
        .Select(doctor => new DoctorResponse(doctor.Id, doctor.Name, doctor.Specialty, doctor.ClinicName))
        .ToListAsync(cancellationToken)));

app.MapGet("/doctors/{id:int}/slots", async (
    int id,
    DateOnly date,
    ClinicQueueDbContext db,
    CancellationToken cancellationToken) =>
{
    var doctorExists = await db.Doctors.AnyAsync(
        doctor => doctor.Id == id && doctor.IsActive, cancellationToken);
    if (!doctorExists)
    {
        return Results.NotFound(new { error = "Bac si khong ton tai." });
    }

    if (date < DateOnly.FromDateTime(DateTime.UtcNow))
    {
        return Results.BadRequest(new { error = "Ngay kham khong duoc nam trong qua khu." });
    }

    var dayStart = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
    var bookedSlots = await db.Appointments
        .Where(appointment => appointment.DoctorId == id
            && appointment.SlotStartUtc >= dayStart
            && appointment.SlotStartUtc < dayStart.AddDays(1)
            && appointment.Status != AppointmentStatuses.Cancelled)
        .Select(appointment => appointment.SlotStartUtc)
        .ToListAsync(cancellationToken);
    var booked = bookedSlots.ToHashSet();
    var slots = Enumerable.Range(9, 8)
        .SelectMany(hour => new[] { 0, 30 }.Select(minute =>
            new DateTimeOffset(date.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Utc))))
        .Where(slot => slot > DateTimeOffset.UtcNow && !booked.Contains(slot))
        .Select(slot => new SlotResponse(slot))
        .ToList();
    return Results.Ok(slots);
});

app.MapPost("/appointments", async (
    CreateAppointmentRequest request,
    ClinicQueueDbContext db,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.PatientName) || request.PatientName.Trim().Length > 120
        || string.IsNullOrWhiteSpace(request.PatientPhone) || request.PatientPhone.Trim().Length > 30)
    {
        return Results.BadRequest(new { error = "Ho ten hoac so dien thoai khong hop le." });
    }

    var doctorExists = await db.Doctors.AnyAsync(
        doctor => doctor.Id == request.DoctorId && doctor.IsActive, cancellationToken);
    if (!doctorExists)
    {
        return Results.NotFound(new { error = "Bac si khong ton tai." });
    }

    var slotUtc = request.SlotStart.ToUniversalTime();
    var minutes = slotUtc.Minute;
    if (slotUtc <= DateTimeOffset.UtcNow || slotUtc.Second != 0
        || minutes % 30 != 0 || slotUtc.Hour < 9 || slotUtc.Hour >= 17)
    {
        return Results.BadRequest(new { error = "Khung gio kham khong hop le." });
    }

    var appointment = new Appointment
    {
        DoctorId = request.DoctorId,
        PatientName = request.PatientName.Trim(),
        PatientPhone = request.PatientPhone.Trim(),
        SlotStartUtc = slotUtc,
        Status = AppointmentStatuses.Pending
    };
    db.Appointments.Add(appointment);
    db.OutboxMessages.Add(new OutboxMessage
    {
        QueueName = QueueNames.AppointmentRequests,
        Payload = RabbitQueuePublisher.Serialize(new AppointmentRequested(appointment.Id))
    });

    try
    {
        await db.SaveChangesAsync(cancellationToken);
    }
    catch (DbUpdateException exception) when (
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
    {
        return Results.Conflict(new { error = "Khung gio vua duoc dat boi benh nhan khac." });
    }

    return Results.Accepted($"/appointments/{appointment.Id}", AppointmentResponse.From(appointment));
});

app.MapGet("/appointments/{id:guid}", async (
    Guid id,
    ClinicQueueDbContext db,
    CancellationToken cancellationToken) =>
{
    var appointment = await db.Appointments
        .Include(item => item.QueueTicket)
        .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
    return appointment is null
        ? Results.NotFound(new { error = "Lich hen khong ton tai." })
        : Results.Ok(AppointmentResponse.From(appointment));
});

app.MapDelete("/appointments/{id:guid}", async (
    Guid id,
    ClinicQueueDbContext db,
    CancellationToken cancellationToken) =>
{
    var appointment = await db.Appointments
        .Include(item => item.QueueTicket)
        .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (appointment is null)
    {
        return Results.NotFound(new { error = "Lich hen khong ton tai." });
    }

    if (appointment.Status == AppointmentStatuses.Cancelled)
    {
        return Results.NoContent();
    }

    if (appointment.QueueTicket is { Status: QueueStatuses.InService or QueueStatuses.Completed })
    {
        return Results.Conflict(new { error = "Khong the huy luot kham da bat dau." });
    }

    appointment.Status = AppointmentStatuses.Cancelled;
    if (appointment.QueueTicket is not null)
    {
        appointment.QueueTicket.Status = QueueStatuses.Cancelled;
        db.OutboxMessages.Add(CreateQueueChangedOutbox(appointment, appointment.QueueTicket));
    }

    await db.SaveChangesAsync(cancellationToken);
    return Results.NoContent();
});

app.MapGet("/queues/{doctorId:int}", async (
    int doctorId,
    DateOnly? date,
    ClinicQueueDbContext db,
    CancellationToken cancellationToken) =>
{
    var serviceDate = date ?? DateOnly.FromDateTime(DateTime.UtcNow);
    var exists = await db.Doctors.AnyAsync(
        doctor => doctor.Id == doctorId && doctor.IsActive, cancellationToken);
    if (!exists)
    {
        return Results.NotFound(new { error = "Bac si khong ton tai." });
    }

    var tickets = await db.QueueTickets
        .Where(ticket => ticket.DoctorId == doctorId && ticket.ServiceDate == serviceDate)
        .Include(ticket => ticket.Appointment)
        .OrderBy(ticket => ticket.TicketNumber)
        .Select(ticket => new QueueResponse(
            ticket.Id,
            ticket.DoctorId,
            ticket.TicketNumber,
            ticket.ServiceDate,
            ticket.Status,
            ticket.Appointment!.PatientName,
            ticket.Appointment.SlotStartUtc))
        .ToListAsync(cancellationToken);
    return Results.Ok(tickets);
});

app.MapPatch("/queues/{doctorId:int}/{ticketId:guid}/status", async (
    int doctorId,
    Guid ticketId,
    UpdateQueueStatusRequest request,
    ClinicQueueDbContext db,
    CancellationToken cancellationToken) =>
{
    if (request.Status is not (QueueStatuses.InService or QueueStatuses.Completed))
    {
        return Results.BadRequest(new { error = "Trang thai chi duoc phep la InService hoac Completed." });
    }

    var ticket = await db.QueueTickets
        .Include(item => item.Appointment)
        .FirstOrDefaultAsync(item => item.Id == ticketId && item.DoctorId == doctorId, cancellationToken);
    if (ticket is null)
    {
        return Results.NotFound(new { error = "Luot kham khong ton tai." });
    }

    if (request.Status == QueueStatuses.InService && ticket.Status != QueueStatuses.Waiting)
    {
        return Results.Conflict(new { error = "Chi co the goi benh nhan dang cho." });
    }

    if (request.Status == QueueStatuses.InService)
    {
        var anotherTicketInService = await db.QueueTickets.AnyAsync(
            item => item.DoctorId == doctorId && item.Status == QueueStatuses.InService,
            cancellationToken);
        var nextWaitingTicketNumber = await db.QueueTickets
            .Where(item => item.DoctorId == doctorId
                && item.ServiceDate == ticket.ServiceDate
                && item.Status == QueueStatuses.Waiting)
            .MinAsync(item => (int?)item.TicketNumber, cancellationToken);
        if (anotherTicketInService || nextWaitingTicketNumber != ticket.TicketNumber)
        {
            return Results.Conflict(new { error = "Hay luot kham khac dang phuc vu hoac phai goi dung so tiep theo." });
        }
    }

    if (request.Status == QueueStatuses.Completed && ticket.Status != QueueStatuses.InService)
    {
        return Results.Conflict(new { error = "Chi co the hoan tat luot dang phuc vu." });
    }

    ticket.Status = request.Status;
    if (ticket.Appointment is not null)
    {
        db.OutboxMessages.Add(CreateQueueChangedOutbox(ticket.Appointment, ticket));
    }

    await db.SaveChangesAsync(cancellationToken);
    return Results.Ok(new QueueResponse(
        ticket.Id, ticket.DoctorId, ticket.TicketNumber, ticket.ServiceDate, ticket.Status,
        ticket.Appointment?.PatientName ?? "", ticket.Appointment?.SlotStartUtc ?? default));
});

app.Run();

static OutboxMessage CreateQueueChangedOutbox(Appointment appointment, QueueTicket ticket) =>
    new()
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
    };

public sealed record CreateAppointmentRequest(
    int DoctorId, string PatientName, string PatientPhone, DateTimeOffset SlotStart);
public sealed record UpdateQueueStatusRequest(string Status);
public sealed record DoctorResponse(int Id, string Name, string Specialty, string ClinicName);
public sealed record SlotResponse(DateTimeOffset SlotStartUtc);
public sealed record QueueResponse(
    Guid Id, int DoctorId, int TicketNumber, DateOnly ServiceDate, string Status,
    string PatientName, DateTimeOffset SlotStartUtc);
public sealed record AppointmentResponse(
    Guid Id, int DoctorId, string PatientName, string PatientPhone, DateTimeOffset SlotStartUtc,
    string Status, int? TicketNumber)
{
    public static AppointmentResponse From(Appointment appointment) =>
        new(appointment.Id, appointment.DoctorId, appointment.PatientName, appointment.PatientPhone,
            appointment.SlotStartUtc, appointment.Status, appointment.QueueTicket?.TicketNumber);
}
