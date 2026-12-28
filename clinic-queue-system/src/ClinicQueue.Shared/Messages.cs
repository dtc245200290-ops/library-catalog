namespace ClinicQueue.Shared;

public sealed record AppointmentRequested(Guid AppointmentId);

public sealed record QueueChanged(
    int DoctorId,
    Guid TicketId,
    Guid AppointmentId,
    int TicketNumber,
    string PatientName,
    DateOnly ServiceDate,
    string Status);

public static class QueueNames
{
    public const string AppointmentRequests = "clinic.appointment-requests";
    public const string QueueEvents = "clinic.queue-events";
}
