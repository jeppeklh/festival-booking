using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookingService.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialBookingStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The pre-EF releases already created these tables, without a migration history.
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS reservations (
                    id TEXT NOT NULL PRIMARY KEY, customer TEXT NOT NULL, ticket INTEGER NOT NULL,
                    state TEXT NOT NULL, deadline INTEGER NOT NULL, release_at INTEGER NOT NULL,
                    payment_id TEXT);
                CREATE UNIQUE INDEX IF NOT EXISTS active_ticket ON reservations(ticket)
                    WHERE state IN ('AwaitingPayment','Confirmed');
                CREATE UNIQUE INDEX IF NOT EXISTS IX_reservations_payment_id ON reservations(payment_id);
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
                name: "reservations");
        }
    }
}
