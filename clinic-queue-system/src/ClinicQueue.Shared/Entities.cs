namespace ClinicQueue.Shared;

public sealed class Doctor
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Specialty { get; set; }
    public required string ClinicName { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Appointment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int DoctorId { get; set; }
    public required string PatientName { get; set; }
    public required string PatientPhone { get; set; }
    public DateTimeOffset SlotStartUtc { get; set; }
    public required string Status { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public Doctor? Doctor { get; set; }
    public QueueTicket? QueueTicket { get; set; }
}

public sealed class QueueTicket
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AppointmentId { get; set; }
    public int DoctorId { get; set; }
    public int TicketNumber { get; set; }
    public DateOnly ServiceDate { get; set; }
    public required string Status { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public Appointment? Appointment { get; set; }
}

public sealed class QueueCounter
{
    public int DoctorId { get; set; }
    public DateOnly ServiceDate { get; set; }
    public int LastNumber { get; set; }
}

public sealed class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string QueueName { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAtUtc { get; set; }
}

public static class AppointmentStatuses
{
    public const string Pending = "Pending";
    public const string Confirmed = "Confirmed";
    public const string Cancelled = "Cancelled";
}

public static class QueueStatuses
{
    public const string Waiting = "Waiting";
    public const string InService = "InService";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}
