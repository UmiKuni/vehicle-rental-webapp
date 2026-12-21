using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Handover.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHandoverOverKmSnapshotAndUniquePhotoCorner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_handover_photos_handover_id",
                schema: "handover",
                table: "handover_photos");

            migrationBuilder.AddColumn<int>(
                name: "km_limit_per_day",
                schema: "handover",
                table: "handover_contexts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "over_km_fee_per_km",
                schema: "handover",
                table: "handover_contexts",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_handover_photos_handover_id_corner",
                schema: "handover",
                table: "handover_photos",
                columns: new[] { "handover_id", "corner" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_handover_photos_handover_id_corner",
                schema: "handover",
                table: "handover_photos");

            migrationBuilder.DropColumn(
                name: "km_limit_per_day",
                schema: "handover",
                table: "handover_contexts");

            migrationBuilder.DropColumn(
                name: "over_km_fee_per_km",
                schema: "handover",
                table: "handover_contexts");

            migrationBuilder.CreateIndex(
                name: "IX_handover_photos_handover_id",
                schema: "handover",
                table: "handover_photos",
                column: "handover_id");
        }
    }
}
