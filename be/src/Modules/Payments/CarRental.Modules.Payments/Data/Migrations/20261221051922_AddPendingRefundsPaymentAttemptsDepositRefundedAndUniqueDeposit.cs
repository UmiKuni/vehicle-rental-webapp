using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Payments.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPendingRefundsPaymentAttemptsDepositRefundedAndUniqueDeposit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_deposits_booking_id",
                schema: "payments",
                table: "deposits");

            migrationBuilder.AddColumn<long>(
                name: "deposit_refunded_amount",
                schema: "payments",
                table: "payments",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "deposit_refunded_currency",
                schema: "payments",
                table: "payments",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "VND");

            migrationBuilder.CreateTable(
                name: "payment_attempts",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    gateway_reference_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    gateway_currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    gateway_amount = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    exchange_rate_snapshot = table.Column<decimal>(type: "numeric(18,6)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_attempts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pending_refunds",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    rent_refunded_portion_amount = table.Column<long>(type: "bigint", nullable: false),
                    rent_refunded_portion_currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    is_deposit_refund = table.Column<bool>(type: "boolean", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    gateway_refund_transaction_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    retry_count = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pending_refunds", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_deposits_booking_id",
                schema: "payments",
                table: "deposits",
                column: "booking_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_attempts_gateway_reference_id",
                schema: "payments",
                table: "payment_attempts",
                column: "gateway_reference_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_attempts_payment_id",
                schema: "payments",
                table: "payment_attempts",
                column: "payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_pending_refunds_booking_id",
                schema: "payments",
                table: "pending_refunds",
                column: "booking_id");

            migrationBuilder.CreateIndex(
                name: "IX_pending_refunds_gateway_refund_transaction_id",
                schema: "payments",
                table: "pending_refunds",
                column: "gateway_refund_transaction_id");

            migrationBuilder.CreateIndex(
                name: "IX_pending_refunds_idempotency_key",
                schema: "payments",
                table: "pending_refunds",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pending_refunds_payment_id",
                schema: "payments",
                table: "pending_refunds",
                column: "payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_pending_refunds_status",
                schema: "payments",
                table: "pending_refunds",
                column: "status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payment_attempts",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "pending_refunds",
                schema: "payments");

            migrationBuilder.DropIndex(
                name: "IX_deposits_booking_id",
                schema: "payments",
                table: "deposits");

            migrationBuilder.DropColumn(
                name: "deposit_refunded_amount",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "deposit_refunded_currency",
                schema: "payments",
                table: "payments");

            migrationBuilder.CreateIndex(
                name: "IX_deposits_booking_id",
                schema: "payments",
                table: "deposits",
                column: "booking_id");
        }
    }
}
