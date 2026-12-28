using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Users.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOwnerBusinessDocKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "business_doc_keys",
                schema: "users",
                table: "owner_profiles",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "business_doc_keys",
                schema: "users",
                table: "owner_profiles");
        }
    }
}
