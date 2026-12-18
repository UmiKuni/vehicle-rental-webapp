using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Payments.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLatePaymentRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "gateway_reference_id",
                schema: "payments",
                table: "payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "late_payment_refunds",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    gateway_transaction_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    original_payment_completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    refund_transaction_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    refunded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_late_payment_refunds", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_payments_gateway_reference_id",
                schema: "payments",
                table: "payments",
                column: "gateway_reference_id");

            migrationBuilder.CreateIndex(
                name: "IX_late_payment_refunds_booking_id",
                schema: "payments",
                table: "late_payment_refunds",
                column: "booking_id");

            migrationBuilder.CreateIndex(
                name: "IX_late_payment_refunds_gateway_transaction_id",
                schema: "payments",
                table: "late_payment_refunds",
                column: "gateway_transaction_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_late_payment_refunds_payment_id",
                schema: "payments",
                table: "late_payment_refunds",
                column: "payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_late_payment_refunds_status",
                schema: "payments",
                table: "late_payment_refunds",
                column: "status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "late_payment_refunds",
                schema: "payments");

            migrationBuilder.DropIndex(
                name: "IX_payments_gateway_reference_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "gateway_reference_id",
                schema: "payments",
                table: "payments");
        }
    }
}
