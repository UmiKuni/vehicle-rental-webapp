using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Users.Data.Migrations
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
                          FROM users.refresh_tokens AS token
                          LEFT JOIN users.users AS user_account ON user_account.id = token.user_id
                          WHERE user_account.id IS NULL
                      ) OR EXISTS (
                          SELECT 1
                          FROM users.user_action_tokens AS token
                          LEFT JOIN users.users AS user_account ON user_account.id = token.user_id
                          WHERE user_account.id IS NULL
                      ) THEN
                          RAISE EXCEPTION 'Cannot add user token foreign keys: orphaned user references exist.';
                      END IF;
                  END $$;");

            migrationBuilder.AddColumn<string>(
                name: "document_number",
                schema: "users",
                table: "identity_documents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_user_id",
                schema: "users",
                table: "refresh_tokens",
                column: "user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_refresh_tokens_users_user_id",
                schema: "users",
                table: "refresh_tokens",
                column: "user_id",
                principalSchema: "users",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_user_action_tokens_users_user_id",
                schema: "users",
                table: "user_action_tokens",
                column: "user_id",
                principalSchema: "users",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_refresh_tokens_users_user_id",
                schema: "users",
                table: "refresh_tokens");

            migrationBuilder.DropForeignKey(
                name: "FK_user_action_tokens_users_user_id",
                schema: "users",
                table: "user_action_tokens");

            migrationBuilder.DropIndex(
                name: "IX_refresh_tokens_user_id",
                schema: "users",
                table: "refresh_tokens");

            migrationBuilder.DropColumn(
                name: "document_number",
                schema: "users",
                table: "identity_documents");
        }
    }
}
