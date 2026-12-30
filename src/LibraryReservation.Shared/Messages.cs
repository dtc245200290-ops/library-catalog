namespace LibraryReservation.Shared;

public sealed record ReservationRequested(Guid ReservationId);

public static class QueueNames
{
    public const string ReservationRequests = "library.reservation-requests";
}
