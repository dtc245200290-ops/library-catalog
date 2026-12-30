using Microsoft.EntityFrameworkCore;

namespace LibraryReservation.Shared;

public sealed class LibraryDbContext(DbContextOptions<LibraryDbContext> options) : DbContext(options)
{
    public DbSet<Book> Books => Set<Book>();
    public DbSet<LibraryUser> Users => Set<LibraryUser>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Book>().HasIndex(book => book.Isbn).IsUnique();
        modelBuilder.Entity<Book>().HasData(
            new Book { Id = 1, Title = "Clean Code", Author = "Robert C. Martin", Isbn = "9780132350884", TotalCopies = 3, AvailableCopies = 3 },
            new Book { Id = 2, Title = "The Pragmatic Programmer", Author = "David Thomas and Andrew Hunt", Isbn = "9780135957059", TotalCopies = 2, AvailableCopies = 2 },
            new Book { Id = 3, Title = "Domain-Driven Design", Author = "Eric Evans", Isbn = "9780321125217", TotalCopies = 1, AvailableCopies = 1 });
        modelBuilder.Entity<LibraryUser>().HasIndex(user => user.Email).IsUnique();
        modelBuilder.Entity<LibraryUser>().HasData(
            new LibraryUser { Id = 1, Name = "Nguyen Van A", Email = "user1@example.test" },
            new LibraryUser { Id = 2, Name = "Tran Thi B", Email = "user2@example.test" });
        modelBuilder.Entity<Reservation>()
            .HasOne(reservation => reservation.Book)
            .WithMany()
            .HasForeignKey(reservation => reservation.BookId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Reservation>()
            .HasOne(reservation => reservation.User)
            .WithMany()
            .HasForeignKey(reservation => reservation.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<OutboxMessage>()
            .HasIndex(message => new { message.ProcessedAtUtc, message.CreatedAtUtc });
    }
}
