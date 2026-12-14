using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Festival.Storage;

public abstract class FestivalDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<RefundOutboxEntry> RefundOutbox => Set<RefundOutboxEntry>();

    public static string ConnectionString(string path) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        ForeignKeys = true,
        Pooling = false
    }.ToString();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Existing SQLite files store GUIDs as lowercase, hyphenated text.
        configurationBuilder.Properties<Guid>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        var entry = model.Entity<RefundOutboxEntry>();
        entry.ToTable("refund_outbox");
        entry.HasKey(x => x.PaymentId);
        entry.Property(x => x.PaymentId).HasColumnName("payment_id").ValueGeneratedNever();
        entry.Property(x => x.ReservationId).HasColumnName("reservation_id");
        entry.Property(x => x.Dispatched).HasColumnName("dispatched").HasDefaultValue(false);
    }
}
