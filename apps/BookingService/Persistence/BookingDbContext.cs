using BookingService.Persistence.Entities;
using Festival.Storage;
using Microsoft.EntityFrameworkCore;

namespace BookingService.Persistence;

public sealed class BookingDbContext(DbContextOptions<BookingDbContext> options) : FestivalDbContext(options)
{
    public DbSet<Reservation> Reservations => Set<Reservation>();

    internal void SeedAndRecoverRefunds()
    {
        var priorSale = Guid.Parse("00000000-0000-0000-0000-000000000001");
        if (!Reservations.Any(r => r.Id == priorSale || (r.Ticket == 1 &&
            (r.State == ReservationState.AwaitingPayment || r.State == ReservationState.Confirmed))))
        {
            Reservations.Add(new Reservation
            {
                Id = priorSale, Ticket = 1, Customer = "Prior sale", State = ReservationState.Confirmed,
                Deadline = DateTimeOffset.UnixEpoch, ReleaseAt = DateTimeOffset.UnixEpoch
            });
        }

        // Older HTTP releases could leave a refund pending without an outbox entry.
        var missing = Reservations.Where(r => r.State == ReservationState.RefundPending && r.PaymentId != null &&
            !RefundOutbox.Any(entry => entry.PaymentId == r.PaymentId))
            .Select(r => new RefundOutboxEntry { ReservationId = r.Id, PaymentId = r.PaymentId!.Value }).ToList();
        RefundOutbox.AddRange(missing);
        SaveChanges();
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        var reservation = model.Entity<Reservation>();
        reservation.ToTable("reservations");
        reservation.HasKey(r => r.Id);
        reservation.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        reservation.Property(r => r.Customer).HasColumnName("customer");
        reservation.Property(r => r.Ticket).HasColumnName("ticket");
        reservation.Property(r => r.State).HasColumnName("state").HasConversion<string>();
        reservation.Property(r => r.Deadline).HasColumnName("deadline")
            .HasConversion(t => t.ToUnixTimeMilliseconds(), n => DateTimeOffset.FromUnixTimeMilliseconds(n));
        reservation.Property(r => r.ReleaseAt).HasColumnName("release_at")
            .HasConversion(t => t.ToUnixTimeMilliseconds(), n => DateTimeOffset.FromUnixTimeMilliseconds(n));
        reservation.Property(r => r.PaymentId).HasColumnName("payment_id");
        reservation.HasIndex(r => r.PaymentId).IsUnique();
        reservation.HasIndex(r => r.Ticket).IsUnique().HasDatabaseName("active_ticket")
            .HasFilter("state IN ('AwaitingPayment','Confirmed')");
    }
}
