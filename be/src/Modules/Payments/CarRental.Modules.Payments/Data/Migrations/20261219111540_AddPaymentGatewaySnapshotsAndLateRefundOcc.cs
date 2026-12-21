using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Payments.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentGatewaySnapshotsAndLateRefundOcc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate_snapshot",
                schema: "payments",
                table: "payments",
                type: "numeric(18,6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "gateway_amount",
                schema: "payments",
                table: "payments",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "gateway_currency",
                schema: "payments",
                table: "payments",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "gateway_pay_date",
                schema: "payments",
                table: "payments",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate_snapshot",
                schema: "payments",
                table: "late_payment_refunds",
                type: "numeric(18,6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "gateway_amount",
                schema: "payments",
                table: "late_payment_refunds",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "gateway_currency",
                schema: "payments",
                table: "late_payment_refunds",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "gateway_pay_date",
                schema: "payments",
                table: "late_payment_refunds",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "payments",
                table: "late_payment_refunds",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "exchange_rate_snapshot",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "gateway_amount",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "gateway_currency",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "gateway_pay_date",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "exchange_rate_snapshot",
                schema: "payments",
                table: "late_payment_refunds");

            migrationBuilder.DropColumn(
                name: "gateway_amount",
                schema: "payments",
                table: "late_payment_refunds");

            migrationBuilder.DropColumn(
                name: "gateway_currency",
                schema: "payments",
                table: "late_payment_refunds");

            migrationBuilder.DropColumn(
                name: "gateway_pay_date",
                schema: "payments",
                table: "late_payment_refunds");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "payments",
                table: "late_payment_refunds");
        }
    }
}
