using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Modules.Handover.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHandoverPhotoCreatedAtAndSignatureTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "customer_signature_token",
                schema: "handover",
                table: "handovers",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "owner_signature_token",
                schema: "handover",
                table: "handovers",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "created_at",
                schema: "handover",
                table: "handover_photos",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.Sql("UPDATE handover.handover_photos SET created_at = client_captured_at;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "customer_signature_token",
                schema: "handover",
                table: "handovers");

            migrationBuilder.DropColumn(
                name: "owner_signature_token",
                schema: "handover",
                table: "handovers");

            migrationBuilder.DropColumn(
                name: "created_at",
                schema: "handover",
                table: "handover_photos");
        }
    }
}
