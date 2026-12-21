using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Support.Data.Migrations
{
    /// <inheritdoc />
    public partial class BugReportFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "counterparty_id",
                schema: "support",
                table: "support_tickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_support_tickets_counterparty_id",
                schema: "support",
                table: "support_tickets",
                column: "counterparty_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_support_tickets_counterparty_id",
                schema: "support",
                table: "support_tickets");

            migrationBuilder.DropColumn(
                name: "counterparty_id",
                schema: "support",
                table: "support_tickets");
        }
    }
}
