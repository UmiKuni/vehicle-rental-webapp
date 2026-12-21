using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Reviews.Data.Migrations
{
    /// <inheritdoc />
    public partial class BugReportFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "rating_sum",
                schema: "reviews",
                table: "rating_summaries",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql(
                @"UPDATE reviews.rating_summaries AS summary
                  SET rating_sum = COALESCE((
                      SELECT SUM(review.rating)::integer
                      FROM reviews.reviews AS review
                      WHERE review.vehicle_id = summary.vehicle_id
                        AND review.status = 'Published'
                  ), 0);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "rating_sum",
                schema: "reviews",
                table: "rating_summaries");
        }
    }
}
