using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Users.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLicenseClassToIdentityDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_identity_documents_user_id_type",
                schema: "users",
                table: "identity_documents");

            migrationBuilder.AddColumn<string>(
                name: "license_class",
                schema: "users",
                table: "identity_documents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_identity_documents_user_id_gplx_class",
                schema: "users",
                table: "identity_documents",
                columns: new[] { "user_id", "type", "license_class" },
                unique: true,
                filter: "type = 'GPLX' AND license_class IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_identity_documents_user_id_gplx_unclassified",
                schema: "users",
                table: "identity_documents",
                columns: new[] { "user_id", "type" },
                unique: true,
                filter: "type = 'GPLX' AND license_class IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_identity_documents_user_id_gplx_class",
                schema: "users",
                table: "identity_documents");

            migrationBuilder.DropIndex(
                name: "IX_identity_documents_user_id_gplx_unclassified",
                schema: "users",
                table: "identity_documents");

            migrationBuilder.DropColumn(
                name: "license_class",
                schema: "users",
                table: "identity_documents");

            migrationBuilder.CreateIndex(
                name: "IX_identity_documents_user_id_type",
                schema: "users",
                table: "identity_documents",
                columns: new[] { "user_id", "type" },
                unique: true);
        }
    }
}
