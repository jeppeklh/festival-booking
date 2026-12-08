using Microsoft.Data.Sqlite;

namespace Festival.Storage;

// Each service uses this table in its own database, for its own outgoing refund message.
internal sealed class RefundOutbox(string path)
{
    internal const string Schema = """
        CREATE TABLE IF NOT EXISTS refund_outbox (
            payment_id TEXT PRIMARY KEY, reservation_id TEXT NOT NULL, dispatched INTEGER NOT NULL DEFAULT 0);
        """;

    public static void Enqueue(SqliteConnection db, SqliteTransaction tx, Guid reservationId, Guid paymentId)
    {
        using var cmd = db.Command(tx, """
            INSERT INTO refund_outbox(payment_id,reservation_id) VALUES($payment,$reservation)
            ON CONFLICT(payment_id) DO NOTHING
            """, ("$payment", paymentId.ToString()), ("$reservation", reservationId.ToString()));
        cmd.ExecuteNonQuery();
    }

    public List<T> Pending<T>(Func<Guid, Guid, T> message)
    {
        using var db = Sqlite.Open(path);
        using var cmd = db.Command(null, "SELECT reservation_id,payment_id FROM refund_outbox WHERE dispatched=0 ORDER BY rowid LIMIT 100");
        using var reader = cmd.ExecuteReader();
        var result = new List<T>();
        while (reader.Read()) result.Add(message(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1))));
        return result;
    }

    public void MarkDispatched(Guid paymentId)
    {
        using var db = Sqlite.Open(path);
        using var cmd = db.Command(null, "UPDATE refund_outbox SET dispatched=1 WHERE payment_id=$id", ("$id", paymentId.ToString()));
        cmd.ExecuteNonQuery();
    }
}
