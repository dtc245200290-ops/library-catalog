using Microsoft.EntityFrameworkCore;

namespace ClinicQueue.Shared;

public sealed class ClinicQueueDbContext(DbContextOptions<ClinicQueueDbContext> options) : DbContext(options)
{
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<QueueTicket> QueueTickets => Set<QueueTicket>();
    public DbSet<QueueCounter> QueueCounters => Set<QueueCounter>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Doctor>().HasData(
            new Doctor { Id = 1, Name = "Nguyen Minh An", Specialty = "Noi tong quat", ClinicName = "Phong kham A" },
            new Doctor { Id = 2, Name = "Tran Thu Ha", Specialty = "Nhi khoa", ClinicName = "Phong kham B" },
            new Doctor { Id = 3, Name = "Le Quoc Bao", Specialty = "Tim mach", ClinicName = "Phong kham C" });

        modelBuilder.Entity<Appointment>()
            .HasIndex(appointment => new { appointment.DoctorId, appointment.SlotStartUtc })
            .IsUnique()
            .HasFilter("\"Status\" <> 'Cancelled'");
        modelBuilder.Entity<Appointment>()
            .HasOne(appointment => appointment.Doctor)
            .WithMany()
            .HasForeignKey(appointment => appointment.DoctorId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<QueueTicket>()
            .HasIndex(ticket => ticket.AppointmentId)
            .IsUnique();
        modelBuilder.Entity<QueueTicket>()
            .HasIndex(ticket => new { ticket.DoctorId, ticket.ServiceDate, ticket.TicketNumber })
            .IsUnique();
        modelBuilder.Entity<QueueTicket>()
            .HasOne(ticket => ticket.Appointment)
            .WithOne(appointment => appointment.QueueTicket)
            .HasForeignKey<QueueTicket>(ticket => ticket.AppointmentId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<QueueCounter>()
            .HasKey(counter => new { counter.DoctorId, counter.ServiceDate });
        modelBuilder.Entity<OutboxMessage>()
            .HasIndex(message => new { message.ProcessedAtUtc, message.CreatedAtUtc });
    }
}
