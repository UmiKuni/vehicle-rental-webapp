using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Fleet.Data.Migrations
{
    /// <inheritdoc />
    public partial class BugReportFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                @"DO $$
                  BEGIN
                      IF EXISTS (
                          SELECT 1
                          FROM fleet.vehicle_brands
                          GROUP BY lower(name)
                          HAVING COUNT(*) > 1
                      ) THEN
                          RAISE EXCEPTION 'Cannot add case-insensitive brand uniqueness: duplicate brand names exist.';
                      END IF;

                      IF EXISTS (
                          SELECT 1
                          FROM fleet.vehicle_models
                          GROUP BY brand_id, lower(name)
                          HAVING COUNT(*) > 1
                      ) THEN
                          RAISE EXCEPTION 'Cannot add case-insensitive model uniqueness: duplicate model names exist within a brand.';
                      END IF;

                      IF EXISTS (
                          SELECT 1
                          FROM fleet.vehicle_models AS model
                          LEFT JOIN fleet.vehicle_brands AS brand ON brand.id = model.brand_id
                          WHERE brand.id IS NULL
                      ) OR EXISTS (
                          SELECT 1
                          FROM fleet.vehicles AS vehicle
                          LEFT JOIN fleet.vehicle_brands AS brand ON brand.id = vehicle.brand_id
                          LEFT JOIN fleet.vehicle_models AS model ON model.id = vehicle.model_id
                          WHERE brand.id IS NULL OR model.id IS NULL
                      ) THEN
                          RAISE EXCEPTION 'Cannot add Fleet foreign keys: orphaned brand or model references exist.';
                      END IF;
                  END $$;");

            migrationBuilder.DropIndex(
                name: "IX_vehicle_brands_name",
                schema: "fleet",
                table: "vehicle_brands");

            migrationBuilder.AddColumn<string>(
                name: "normalized_name",
                schema: "fleet",
                table: "vehicle_models",
                type: "text",
                nullable: false,
                computedColumnSql: "lower(name)",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "normalized_name",
                schema: "fleet",
                table: "vehicle_brands",
                type: "text",
                nullable: false,
                computedColumnSql: "lower(name)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_brand_id",
                schema: "fleet",
                table: "vehicles",
                column: "brand_id");

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_model_id",
                schema: "fleet",
                table: "vehicles",
                column: "model_id");

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_models_brand_id_normalized_name",
                schema: "fleet",
                table: "vehicle_models",
                columns: new[] { "brand_id", "normalized_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_brands_normalized_name",
                schema: "fleet",
                table: "vehicle_brands",
                column: "normalized_name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_vehicle_models_vehicle_brands_brand_id",
                schema: "fleet",
                table: "vehicle_models",
                column: "brand_id",
                principalSchema: "fleet",
                principalTable: "vehicle_brands",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_vehicles_vehicle_brands_brand_id",
                schema: "fleet",
                table: "vehicles",
                column: "brand_id",
                principalSchema: "fleet",
                principalTable: "vehicle_brands",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_vehicles_vehicle_models_model_id",
                schema: "fleet",
                table: "vehicles",
                column: "model_id",
                principalSchema: "fleet",
                principalTable: "vehicle_models",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_vehicle_models_vehicle_brands_brand_id",
                schema: "fleet",
                table: "vehicle_models");

            migrationBuilder.DropForeignKey(
                name: "FK_vehicles_vehicle_brands_brand_id",
                schema: "fleet",
                table: "vehicles");

            migrationBuilder.DropForeignKey(
                name: "FK_vehicles_vehicle_models_model_id",
                schema: "fleet",
                table: "vehicles");

            migrationBuilder.DropIndex(
                name: "IX_vehicles_brand_id",
                schema: "fleet",
                table: "vehicles");

            migrationBuilder.DropIndex(
                name: "IX_vehicles_model_id",
                schema: "fleet",
                table: "vehicles");

            migrationBuilder.DropIndex(
                name: "IX_vehicle_models_brand_id_normalized_name",
                schema: "fleet",
                table: "vehicle_models");

            migrationBuilder.DropIndex(
                name: "IX_vehicle_brands_normalized_name",
                schema: "fleet",
                table: "vehicle_brands");

            migrationBuilder.DropColumn(
                name: "normalized_name",
                schema: "fleet",
                table: "vehicle_models");

            migrationBuilder.DropColumn(
                name: "normalized_name",
                schema: "fleet",
                table: "vehicle_brands");

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_brands_name",
                schema: "fleet",
                table: "vehicle_brands",
                column: "name",
                unique: true);
        }
    }
}
