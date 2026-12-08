using Festival.Storage;
using Festival.Messaging;
using Microsoft.Data.Sqlite;

namespace BookingService;

public enum ReservationState { AwaitingPayment, Confirmed, Expired, RefundPending, Refunded }

public sealed record Reservation(Guid Id, string Customer, ReservationState State,
    DateTimeOffset Deadline, DateTimeOffset ReleaseAt, Guid? PaymentId);

public sealed class ReservationStore
{
    private readonly string path;
    private readonly RefundOutbox refundOutbox;
    private readonly TimeProvider clock;
    private readonly int graceMinutes;

    public ReservationStore(IConfiguration configuration, TimeProvider clock)
    {
        path = configuration["DatabasePath"] ?? "BookingDatabase.db";
        refundOutbox = new(path);
        this.clock = clock;
        graceMinutes = configuration.GetValue<int>("GraceMinutes");
        if (graceMinutes is not (0 or 2))
            throw new ArgumentOutOfRangeException(nameof(configuration), "GraceMinutes must be 0 or 2.");
    }

    public void Initialize()
    {
        using var db = Sqlite.Open(path);
        using var tx = db.BeginTransaction();
        using var command = db.Command(tx, RefundOutbox.Schema + """
            CREATE TABLE IF NOT EXISTS reservations (
                id TEXT PRIMARY KEY, customer TEXT NOT NULL, ticket INTEGER NOT NULL,
                state TEXT NOT NULL, deadline INTEGER NOT NULL, release_at INTEGER NOT NULL,
                payment_id TEXT UNIQUE);
            CREATE UNIQUE INDEX IF NOT EXISTS active_ticket ON reservations(ticket)
                WHERE state IN ('AwaitingPayment','Confirmed');
            INSERT OR IGNORE INTO reservations VALUES
                ('00000000-0000-0000-0000-000000000001','Prior sale',1,'Confirmed',0,0,NULL);
            """);
        command.ExecuteNonQuery();
        // Adopt refunds still pending in databases created by the HTTP implementation.
        using var migrate = db.Command(tx, """
            INSERT OR IGNORE INTO refund_outbox(payment_id,reservation_id)
            SELECT payment_id,id FROM reservations WHERE state='RefundPending' AND payment_id IS NOT NULL
            """);
        migrate.ExecuteNonQuery();
        tx.Commit();
    }

    // An immediate transaction serializes expiry, reading the holder and assigning the ticket.
    private T AtCurrentTime<T>(Func<SqliteConnection, SqliteTransaction, DateTimeOffset, T> action)
    {
        using var db = Sqlite.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        var now = clock.GetUtcNow();
        using var expire = db.Command(tx, """
            UPDATE reservations SET state='Expired'
            WHERE state='AwaitingPayment' AND release_at <= $now
            """, ("$now", now.ToUnixTimeMilliseconds()));
        expire.ExecuteNonQuery();
        var result = action(db, tx, now);
        tx.Commit();
        return result;
    }

    private static Reservation? Read(SqliteConnection db, SqliteTransaction tx, Guid id)
    {
        using var cmd = db.Command(tx, """
            SELECT customer,state,deadline,release_at,payment_id FROM reservations
            WHERE id=$id AND ticket=2
            """, ("$id", id.ToString()));
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return null;
        return new(id, row.GetString(0), Enum.Parse<ReservationState>(row.GetString(1)),
            DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(2)),
            DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(3)),
            row.IsDBNull(4) ? null : Guid.Parse(row.GetString(4)));
    }

    public Reservation? Get(Guid id) => AtCurrentTime((db, tx, _) => Read(db, tx, id));

    public Reservation? Reserve(Guid id, string customer) => AtCurrentTime((db, tx, now) =>
    {
        var existing = Read(db, tx, id);
        if (existing is not null) return existing.Customer == customer ? existing : null;

        var deadline = now.AddMinutes(5);
        using var insert = db.Command(tx, """
            INSERT INTO reservations(id,customer,ticket,state,deadline,release_at)
            VALUES($id,$customer,2,'AwaitingPayment',$deadline,$release)
            ON CONFLICT DO NOTHING
            """, ("$id", id.ToString()), ("$customer", customer),
            ("$deadline", deadline.ToUnixTimeMilliseconds()),
            ("$release", deadline.AddMinutes(graceMinutes).ToUnixTimeMilliseconds()));
        return insert.ExecuteNonQuery() == 1 ? Read(db, tx, id) : null;
    });

    public Reservation? ApplyPayment(Guid reservationId, Guid paymentId) => AtCurrentTime((db, tx, _) =>
    {
        using var update = db.Command(tx, """
            UPDATE reservations SET payment_id=$payment,
                state=CASE state WHEN 'AwaitingPayment' THEN 'Confirmed' ELSE 'RefundPending' END
            WHERE id=$id AND ticket=2 AND state IN ('AwaitingPayment','Expired')
              AND NOT EXISTS (SELECT 1 FROM reservations WHERE payment_id=$payment)
            """, ("$id", reservationId.ToString()), ("$payment", paymentId.ToString()));
        update.ExecuteNonQuery();
        var reservation = Read(db, tx, reservationId);
        if (reservation is { State: ReservationState.RefundPending } && reservation.PaymentId == paymentId)
            RefundOutbox.Enqueue(db, tx, reservationId, paymentId);
        return reservation;
    });

    public List<RefundPayment> PendingRefunds() => refundOutbox.Pending((r, p) => new RefundPayment(r, p));
    public void MarkRefundDispatched(Guid id) => refundOutbox.MarkDispatched(id);

    public bool CompleteRefund(Guid id, Guid paymentId)
    {
        using var db = Sqlite.Open(path);
        using var cmd = db.Command(null, """
            UPDATE reservations SET state='Refunded'
            WHERE id=$id AND payment_id=$payment AND state IN ('RefundPending','Refunded')
            """, ("$id", id.ToString()), ("$payment", paymentId.ToString()));
        return cmd.ExecuteNonQuery() == 1;
    }
}
