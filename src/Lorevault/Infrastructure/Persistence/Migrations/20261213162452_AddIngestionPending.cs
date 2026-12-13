using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lorevault.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIngestionPending : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "pending_sequencer",
                schema: "app",
                table: "documents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "pending_since",
                schema: "app",
                table: "documents",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "pending_sequencer",
                schema: "app",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "pending_since",
                schema: "app",
                table: "documents");
        }
    }
}
