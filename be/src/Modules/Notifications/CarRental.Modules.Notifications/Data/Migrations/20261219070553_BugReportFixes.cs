using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Notifications.Data.Migrations
{
    /// <inheritdoc />
    public partial class BugReportFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_read",
                schema: "notifications",
                table: "notifications",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "read_at",
                schema: "notifications",
                table: "notifications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subject",
                schema: "notifications",
                table: "notifications",
                type: "character varying(256)",
                maxLength: 256,
                nullable: false,
                defaultValue: "CarRental notification");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_user_id_type_is_read_created_at",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "user_id", "type", "is_read", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_notifications_user_id_type_is_read_created_at",
                schema: "notifications",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "is_read",
                schema: "notifications",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "read_at",
                schema: "notifications",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "subject",
                schema: "notifications",
                table: "notifications");
        }
    }
}
