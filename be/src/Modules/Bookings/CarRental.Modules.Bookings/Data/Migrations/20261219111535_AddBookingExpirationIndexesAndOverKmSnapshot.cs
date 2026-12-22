using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Bookings.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingExpirationIndexesAndOverKmSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "km_limit_per_day",
                schema: "booking",
                table: "bookings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "over_km_fee_amount",
                schema: "booking",
                table: "bookings",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "over_km_fee_currency",
                schema: "booking",
                table: "bookings",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_bookings_status_created_at",
                schema: "booking",
                table: "bookings",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_status_payment_deadline",
                schema: "booking",
                table: "bookings",
                columns: new[] { "status", "payment_deadline" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_bookings_status_created_at",
                schema: "booking",
                table: "bookings");

            migrationBuilder.DropIndex(
                name: "IX_bookings_status_payment_deadline",
                schema: "booking",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "km_limit_per_day",
                schema: "booking",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "over_km_fee_amount",
                schema: "booking",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "over_km_fee_currency",
                schema: "booking",
                table: "bookings");
        }
    }
}
