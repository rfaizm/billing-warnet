using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warnet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Alur5Transactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CloseNote",
                table: "Shifts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RelatedEntryId",
                table: "LedgerEntries",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MinutesExpired",
                table: "HourBatches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MinutesVoided",
                table: "HourBatches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "VoidedAtUtc",
                table: "GuestTickets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LedgerVoids",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    LedgerEntryId = table.Column<long>(type: "INTEGER", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    OperatorId = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", nullable: false),
                    Note = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LedgerVoids", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LedgerVoids_LedgerEntryId",
                table: "LedgerVoids",
                column: "LedgerEntryId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LedgerVoids");

            migrationBuilder.DropColumn(
                name: "CloseNote",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "RelatedEntryId",
                table: "LedgerEntries");

            migrationBuilder.DropColumn(
                name: "MinutesExpired",
                table: "HourBatches");

            migrationBuilder.DropColumn(
                name: "MinutesVoided",
                table: "HourBatches");

            migrationBuilder.DropColumn(
                name: "VoidedAtUtc",
                table: "GuestTickets");
        }
    }
}
