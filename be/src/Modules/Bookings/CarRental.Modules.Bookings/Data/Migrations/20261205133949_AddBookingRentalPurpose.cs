using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Bookings.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingRentalPurpose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "purpose",
                schema: "booking",
                table: "bookings",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Personal");

            migrationBuilder.AddColumn<string>(
                name: "purpose_note",
                schema: "booking",
                table: "bookings",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "purpose",
                schema: "booking",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "purpose_note",
                schema: "booking",
                table: "bookings");
        }
    }
}
