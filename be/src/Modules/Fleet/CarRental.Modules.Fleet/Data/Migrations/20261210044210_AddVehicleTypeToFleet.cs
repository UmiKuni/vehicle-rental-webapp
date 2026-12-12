using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Fleet.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleTypeToFleet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "vehicle_type",
                schema: "fleet",
                table: "vehicles",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Car");

            migrationBuilder.AddColumn<string>(
                name: "vehicle_type",
                schema: "fleet",
                table: "vehicle_models",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Car");

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_vehicle_type",
                schema: "fleet",
                table: "vehicles",
                column: "vehicle_type");

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_models_brand_id_vehicle_type",
                schema: "fleet",
                table: "vehicle_models",
                columns: new[] { "brand_id", "vehicle_type" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_vehicles_vehicle_type",
                schema: "fleet",
                table: "vehicles");

            migrationBuilder.DropIndex(
                name: "IX_vehicle_models_brand_id_vehicle_type",
                schema: "fleet",
                table: "vehicle_models");

            migrationBuilder.DropColumn(
                name: "vehicle_type",
                schema: "fleet",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "vehicle_type",
                schema: "fleet",
                table: "vehicle_models");
        }
    }
}
