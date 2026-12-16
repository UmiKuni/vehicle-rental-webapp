using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Users.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNonGplxIdentityDocumentUniqueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_identity_documents_user_id_type_non_gplx",
                schema: "users",
                table: "identity_documents",
                columns: new[] { "user_id", "type" },
                unique: true,
                filter: "type <> 'GPLX'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_identity_documents_user_id_type_non_gplx",
                schema: "users",
                table: "identity_documents");
        }
    }
}
