namespace LibraryReservation.Shared;

public sealed class Book
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public required string Author { get; set; }
    public required string Isbn { get; set; }
    public int TotalCopies { get; set; }
    public int AvailableCopies { get; set; }
}

public sealed class LibraryUser
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Email { get; set; }
}

public sealed class Reservation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int BookId { get; set; }
    public int UserId { get; set; }
    public required string Status { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAtUtc { get; set; }
    public Book? Book { get; set; }
    public LibraryUser? User { get; set; }
}

public sealed class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string QueueName { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAtUtc { get; set; }
}

public static class ReservationStatuses
{
    public const string Pending = "Pending";
    public const string Reserved = "Reserved";
    public const string Rejected = "Rejected";
    public const string Borrowed = "Borrowed";
    public const string Returned = "Returned";
}
