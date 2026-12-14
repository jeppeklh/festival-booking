using Festival.Storage;
using Microsoft.EntityFrameworkCore;
using PaymentService.Persistence.Entities;

namespace PaymentService.Persistence;

public sealed class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : FestivalDbContext(options)
{
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Refund> Refunds => Set<Refund>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        var payment = model.Entity<Payment>();
        payment.ToTable("payments");
        payment.HasKey(p => p.Id);
        payment.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        payment.Property(p => p.ReservationId).HasColumnName("reservation_id");
        payment.HasIndex(p => p.ReservationId).IsUnique();
        payment.Property(p => p.AmountOre).HasColumnName("amount_ore");
        payment.Property(p => p.ConfirmationDispatched).HasColumnName("delivered").HasDefaultValue(false);

        var refund = model.Entity<Refund>();
        refund.ToTable("refunds");
        refund.HasKey(r => r.PaymentId);
        refund.Property(r => r.PaymentId).HasColumnName("payment_id").ValueGeneratedNever();
        refund.Property(r => r.AmountOre).HasColumnName("amount_ore");
        payment.HasOne(p => p.Refund).WithOne().HasForeignKey<Refund>(r => r.PaymentId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
