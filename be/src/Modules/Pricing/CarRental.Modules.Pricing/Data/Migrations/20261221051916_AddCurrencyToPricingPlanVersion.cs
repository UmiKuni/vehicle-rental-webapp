using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Pricing.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCurrencyToPricingPlanVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "currency",
                schema: "pricing",
                table: "pricing_plan_versions",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "VND");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "currency",
                schema: "pricing",
                table: "pricing_plan_versions");
        }
    }
}
