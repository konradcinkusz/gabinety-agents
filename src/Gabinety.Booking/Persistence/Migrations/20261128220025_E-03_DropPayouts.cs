using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gabinety.Booking.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class E03_DropPayouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // E-03 (ADR proposal 0014): the platform is the seller. THIS MIGRATION DELETES DATA, which needs the owner's attention before it is deployed:
            //  - the tables payouts and practitioner_payment_accounts and the columns bookings.fee_minor, payout_minor, payout_due_at and ledger_entries.pair_key;
            //  - the ledger rows of the removed kinds (a row whose kind the code no longer knows could not be read) and the unsent-payout notifications.
            // Down recreates the schema only (empty tables and columns); it cannot bring the data back. Run it after the code that no longer reads these columns is deployed.
            migrationBuilder.Sql("DELETE FROM ledger_entries WHERE kind IN ('PlatformFee', 'PractitionerPayout', 'PayoutReversal');");
            migrationBuilder.Sql("DELETE FROM notifications WHERE kind = 'PayoutSent';");

            migrationBuilder.DropTable(
                name: "payouts");

            migrationBuilder.DropTable(
                name: "practitioner_payment_accounts");

            migrationBuilder.DropIndex(
                name: "IX_ledger_entries_pair_key",
                table: "ledger_entries");

            migrationBuilder.DropColumn(
                name: "pair_key",
                table: "ledger_entries");

            migrationBuilder.DropColumn(
                name: "fee_minor",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "payout_due_at",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "payout_minor",
                table: "bookings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "pair_key",
                table: "ledger_entries",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "fee_minor",
                table: "bookings",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "payout_due_at",
                table: "bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "payout_minor",
                table: "bookings",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "payouts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount_minor = table.Column<long>(type: "bigint", nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    practitioner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_ref = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payouts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "practitioner_payment_accounts",
                columns: table => new
                {
                    practitioner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provider_account_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ready = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_practitioner_payment_accounts", x => x.practitioner_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_pair_key",
                table: "ledger_entries",
                column: "pair_key",
                unique: true,
                filter: "kind = 'PlatformFee'");

            migrationBuilder.CreateIndex(
                name: "IX_payouts_booking_id",
                table: "payouts",
                column: "booking_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_practitioner_payment_accounts_provider_account_id",
                table: "practitioner_payment_accounts",
                column: "provider_account_id",
                unique: true);
        }
    }
}
