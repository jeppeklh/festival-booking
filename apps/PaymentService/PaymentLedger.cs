using Festival.Messaging;
using Festival.Storage;
using Microsoft.Data.Sqlite;

namespace PaymentService;

public sealed record Payment(Guid Id, Guid ReservationId, int AmountOre, int RefundCount, bool ConfirmationDispatched);

public sealed class PaymentLedger(IConfiguration configuration)
{
    private readonly string path = configuration["DatabasePath"] ?? "PaymentDatabase.db";
    public const int TicketPriceOre = 50000;

    public void Initialize()
    {
        using var db = Sqlite.Open(path);
        using var cmd = db.Command(null, """
            CREATE TABLE IF NOT EXISTS payments (
                id TEXT PRIMARY KEY, reservation_id TEXT NOT NULL UNIQUE,
                amount_ore INTEGER NOT NULL, delivered INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS refunds (
                payment_id TEXT PRIMARY KEY REFERENCES payments(id), amount_ore INTEGER NOT NULL);
            """);
        cmd.ExecuteNonQuery();
    }

    private static Payment? Find(SqliteConnection db, SqliteTransaction? tx, Guid id)
    {
        using var cmd = db.Command(tx, """
            SELECT reservation_id, amount_ore, delivered,
                (SELECT COUNT(*) FROM refunds WHERE payment_id=p.id)
            FROM payments p WHERE id=$id
            """, ("$id", id.ToString()));
        using var row = cmd.ExecuteReader();
        return row.Read() ? new(id, Guid.Parse(row.GetString(0)), row.GetInt32(1),
            row.GetInt32(3), row.GetBoolean(2)) : null;
    }

    public Payment Charge(Guid reservationId)
    {
        using var db = Sqlite.Open(path);
        using var tx = db.BeginTransaction();
        using var insert = db.Command(tx, """
            INSERT INTO payments(id,reservation_id,amount_ore) VALUES($id,$reservation,$amount)
            ON CONFLICT(reservation_id) DO NOTHING
            """, ("$id", Guid.NewGuid().ToString()), ("$reservation", reservationId.ToString()),
            ("$amount", TicketPriceOre));
        insert.ExecuteNonQuery();
        using var select = db.Command(tx, "SELECT id FROM payments WHERE reservation_id=$reservation",
            ("$reservation", reservationId.ToString()));
        var payment = Find(db, tx, Guid.Parse((string)select.ExecuteScalar()!))!;
        tx.Commit();
        return payment;
    }

    public Payment? Get(Guid id)
    {
        using var db = Sqlite.Open(path);
        return Find(db, null, id);
    }

    public Payment? Refund(Guid id, Guid reservationId)
    {
        using var db = Sqlite.Open(path);
        using var cmd = db.Command(null, """
            INSERT INTO refunds(payment_id,amount_ore)
            SELECT id,amount_ore FROM payments WHERE id=$id AND reservation_id=$reservation
            ON CONFLICT(payment_id) DO NOTHING
            """, ("$id", id.ToString()), ("$reservation", reservationId.ToString()));
        cmd.ExecuteNonQuery();
        return Find(db, null, id);
    }

    public List<PaymentSucceeded> PendingDispatch()
    {
        using var db = Sqlite.Open(path);
        using var cmd = db.Command(null, "SELECT reservation_id, id FROM payments WHERE delivered=0 ORDER BY rowid LIMIT 100");
        using var reader = cmd.ExecuteReader();
        var payments = new List<PaymentSucceeded>();
        while (reader.Read())
            payments.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1))));
        return payments;
    }

    public void MarkDispatched(Guid id)
    {
        using var db = Sqlite.Open(path);
        using var cmd = db.Command(null, "UPDATE payments SET delivered=1 WHERE id=$id", ("$id", id.ToString()));
        cmd.ExecuteNonQuery();
    }
}
