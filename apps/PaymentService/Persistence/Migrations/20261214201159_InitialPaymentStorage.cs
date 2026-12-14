using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentService.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialPaymentStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The pre-EF releases already created these tables, without a migration history.
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS payments (
                    id TEXT NOT NULL PRIMARY KEY, reservation_id TEXT NOT NULL,
                    amount_ore INTEGER NOT NULL, delivered INTEGER NOT NULL DEFAULT 0);
                CREATE UNIQUE INDEX IF NOT EXISTS IX_payments_reservation_id ON payments(reservation_id);
                CREATE TABLE IF NOT EXISTS refunds (
                    payment_id TEXT NOT NULL PRIMARY KEY REFERENCES payments(id), amount_ore INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS refund_outbox (
                    payment_id TEXT NOT NULL PRIMARY KEY, reservation_id TEXT NOT NULL,
                    dispatched INTEGER NOT NULL DEFAULT 0);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "refund_outbox");

            migrationBuilder.DropTable(
                name: "refunds");

            migrationBuilder.DropTable(
                name: "payments");
        }
    }
}
