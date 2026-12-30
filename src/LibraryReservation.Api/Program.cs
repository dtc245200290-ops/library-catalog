using LibraryReservation.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<LibraryDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Library")));
builder.Services.AddSingleton<RabbitQueuePublisher>();
builder.Services.AddHostedService<OutboxDispatcher>();

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LibraryDbContext>();
    await db.Database.EnsureCreatedAsync();
}

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/books", async (
    bool? availableOnly,
    LibraryDbContext db,
    CancellationToken cancellationToken) =>
{
    var query = db.Books.AsNoTracking();
    if (availableOnly == true)
    {
        query = query.Where(book => book.AvailableCopies > 0);
    }

    return Results.Ok(await query.OrderBy(book => book.Id)
        .Select(book => new BookResponse(
            book.Id, book.Title, book.Author, book.Isbn, book.TotalCopies, book.AvailableCopies))
        .ToListAsync(cancellationToken));
});

app.MapGet("/books/{id:int}", async (
    int id,
    LibraryDbContext db,
    CancellationToken cancellationToken) =>
{
    var book = await db.Books.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
    return book is null
        ? Results.NotFound(new { error = "Book not found." })
        : Results.Ok(new BookResponse(
            book.Id, book.Title, book.Author, book.Isbn, book.TotalCopies, book.AvailableCopies));
});

app.MapPost("/reservations", async (
    CreateReservationRequest request,
    LibraryDbContext db,
    CancellationToken cancellationToken) =>
{
    if (request.BookId <= 0 || request.UserId <= 0)
    {
        return Results.BadRequest(new { error = "BookId and UserId must be positive." });
    }

    if (!await db.Books.AnyAsync(book => book.Id == request.BookId, cancellationToken))
    {
        return Results.NotFound(new { error = "Book not found." });
    }

    if (!await db.Users.AnyAsync(user => user.Id == request.UserId, cancellationToken))
    {
        return Results.NotFound(new { error = "User not found." });
    }

    var reservation = new Reservation
    {
        BookId = request.BookId,
        UserId = request.UserId,
        Status = ReservationStatuses.Pending
    };
    db.Reservations.Add(reservation);
    db.OutboxMessages.Add(new OutboxMessage
    {
        QueueName = QueueNames.ReservationRequests,
        Payload = RabbitQueuePublisher.Serialize(new ReservationRequested(reservation.Id))
    });
    await db.SaveChangesAsync(cancellationToken);

    return Results.Accepted(
        $"/reservations/{reservation.Id}",
        new ReservationResponse(
            reservation.Id, reservation.BookId, reservation.UserId, reservation.Status,
            reservation.CreatedAtUtc, reservation.UpdatedAtUtc));
});

app.MapGet("/reservations/{id:guid}", async (
    Guid id,
    LibraryDbContext db,
    CancellationToken cancellationToken) =>
{
    var reservation = await db.Reservations.AsNoTracking()
        .Include(item => item.Book)
        .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
    return reservation is null
        ? Results.NotFound(new { error = "Reservation not found." })
        : Results.Ok(ReservationDetailsResponse.From(reservation));
});

app.MapGet("/users/{userId:int}/reservations", async (
    int userId,
    LibraryDbContext db,
    CancellationToken cancellationToken) =>
{
    if (!await db.Users.AnyAsync(user => user.Id == userId, cancellationToken))
    {
        return Results.NotFound(new { error = "User not found." });
    }

    var reservations = await db.Reservations.AsNoTracking()
        .Where(item => item.UserId == userId)
        .Include(item => item.Book)
        .OrderByDescending(item => item.CreatedAtUtc)
        .Select(item => new ReservationDetailsResponse(
            item.Id, item.BookId, item.Book!.Title, item.UserId, item.Status,
            item.CreatedAtUtc, item.UpdatedAtUtc))
        .ToListAsync(cancellationToken);
    return Results.Ok(reservations);
});

app.MapPatch("/reservations/{id:guid}/status", async (
    Guid id,
    UpdateReservationStatusRequest request,
    LibraryDbContext db,
    CancellationToken cancellationToken) =>
{
    await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
    var connection = db.Database.GetDbConnection();
    await using var reservationLock = connection.CreateCommand();
    reservationLock.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
    reservationLock.CommandText = """
        SELECT "Id" FROM "Reservations" WHERE "Id" = @reservationId FOR UPDATE;
        """;
    var reservationParameter = reservationLock.CreateParameter();
    reservationParameter.ParameterName = "reservationId";
    reservationParameter.Value = id;
    reservationLock.Parameters.Add(reservationParameter);
    var lockedId = await reservationLock.ExecuteScalarAsync(cancellationToken);
    if (lockedId is null or DBNull)
    {
        return Results.NotFound(new { error = "Reservation not found." });
    }

    var reservation = await db.Reservations.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (reservation is null)
    {
        return Results.NotFound(new { error = "Reservation not found." });
    }

    if (string.IsNullOrWhiteSpace(request.Status))
    {
        return Results.BadRequest(new { error = "Status is required." });
    }

    var nextStatus = request.Status.Trim();
    var allowed = (reservation.Status, nextStatus) switch
    {
        (ReservationStatuses.Reserved, ReservationStatuses.Borrowed) => true,
        (ReservationStatuses.Borrowed, ReservationStatuses.Returned) => true,
        _ => false
    };
    if (!allowed)
    {
        return Results.Conflict(new { error = "Only Reserved -> Borrowed -> Returned is allowed." });
    }

    if (nextStatus == ReservationStatuses.Returned)
    {
        var book = await db.Books.FirstAsync(item => item.Id == reservation.BookId, cancellationToken);
        book.AvailableCopies++;
    }

    reservation.Status = nextStatus;
    reservation.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await db.SaveChangesAsync(cancellationToken);
    await transaction.CommitAsync(cancellationToken);
    return Results.Ok(new ReservationResponse(
        reservation.Id, reservation.BookId, reservation.UserId, reservation.Status,
        reservation.CreatedAtUtc, reservation.UpdatedAtUtc));
});

app.Run();

public sealed record CreateReservationRequest(int BookId, int UserId);
public sealed record UpdateReservationStatusRequest(string Status);
public sealed record BookResponse(
    int Id, string Title, string Author, string Isbn, int TotalCopies, int AvailableCopies);
public sealed record ReservationResponse(
    Guid Id, int BookId, int UserId, string Status, DateTimeOffset CreatedAtUtc, DateTimeOffset? UpdatedAtUtc);
public sealed record ReservationDetailsResponse(
    Guid Id, int BookId, string BookTitle, int UserId, string Status,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? UpdatedAtUtc)
{
    public static ReservationDetailsResponse From(Reservation reservation) =>
        new(reservation.Id, reservation.BookId, reservation.Book?.Title ?? "",
            reservation.UserId, reservation.Status, reservation.CreatedAtUtc, reservation.UpdatedAtUtc);
}
