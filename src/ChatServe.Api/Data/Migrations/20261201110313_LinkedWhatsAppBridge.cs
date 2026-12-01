using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatServe.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinkedWhatsAppBridge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LinkedWhatsAppActiveSince",
                table: "Restaurants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LinkedWhatsAppGroupId",
                table: "Restaurants",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LinkedWhatsAppRequested",
                table: "Restaurants",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LinkedGroupAlertSentAt",
                table: "Orders",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LinkedWhatsAppActiveSince",
                table: "Restaurants");

            migrationBuilder.DropColumn(
                name: "LinkedWhatsAppGroupId",
                table: "Restaurants");

            migrationBuilder.DropColumn(
                name: "LinkedWhatsAppRequested",
                table: "Restaurants");

            migrationBuilder.DropColumn(
                name: "LinkedGroupAlertSentAt",
                table: "Orders");
        }
    }
}
