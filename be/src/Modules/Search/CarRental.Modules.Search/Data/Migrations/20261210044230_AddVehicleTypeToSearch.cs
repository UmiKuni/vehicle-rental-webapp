using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Search.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleTypeToSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "vehicle_type",
                schema: "search",
                table: "vehicle_search_documents",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Car");

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_search_documents_vehicle_type",
                schema: "search",
                table: "vehicle_search_documents",
                column: "vehicle_type");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_vehicle_search_documents_vehicle_type",
                schema: "search",
                table: "vehicle_search_documents");

            migrationBuilder.DropColumn(
                name: "vehicle_type",
                schema: "search",
                table: "vehicle_search_documents");
        }
    }
}
