using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace CarRental.Modules.Search.Data.Migrations
{
    /// <inheritdoc />
    public partial class BugReportFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .Annotation("Npgsql:PostgresExtension:postgis", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.AddColumn<Point>(
                name: "geo_location",
                schema: "search",
                table: "vehicle_search_documents",
                type: "geography(Point, 4326)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "primary_image_key",
                schema: "search",
                table: "vehicle_search_documents",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_search_documents_brand",
                schema: "search",
                table: "vehicle_search_documents",
                column: "brand")
                .Annotation("Npgsql:IndexMethod", "GIN")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_search_documents_geo_location",
                schema: "search",
                table: "vehicle_search_documents",
                column: "geo_location")
                .Annotation("Npgsql:IndexMethod", "GIST");

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_search_documents_model",
                schema: "search",
                table: "vehicle_search_documents",
                column: "model")
                .Annotation("Npgsql:IndexMethod", "GIN")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_search_documents_vehicle_type_transmission_seats_pr~",
                schema: "search",
                table: "vehicle_search_documents",
                columns: new[] { "vehicle_type", "transmission", "seats", "price_from", "average_rating" },
                filter: "is_published = true AND price_from IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_vehicle_search_documents_brand",
                schema: "search",
                table: "vehicle_search_documents");

            migrationBuilder.DropIndex(
                name: "IX_vehicle_search_documents_geo_location",
                schema: "search",
                table: "vehicle_search_documents");

            migrationBuilder.DropIndex(
                name: "IX_vehicle_search_documents_model",
                schema: "search",
                table: "vehicle_search_documents");

            migrationBuilder.DropIndex(
                name: "IX_vehicle_search_documents_vehicle_type_transmission_seats_pr~",
                schema: "search",
                table: "vehicle_search_documents");

            migrationBuilder.DropColumn(
                name: "geo_location",
                schema: "search",
                table: "vehicle_search_documents");

            migrationBuilder.DropColumn(
                name: "primary_image_key",
                schema: "search",
                table: "vehicle_search_documents");

        }
    }
}
