using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warnet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Alur7Kas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CountLockedAtUtc",
                table: "Shifts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LockedCount",
                table: "Shifts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CashMoves",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ShiftId = table.Column<int>(type: "INTEGER", nullable: false),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<long>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Note = table.Column<string>(type: "TEXT", nullable: true),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    WitnessOperatorId = table.Column<int>(type: "INTEGER", nullable: false),
                    RequestId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashMoves", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CashMoveVoids",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CashMoveId = table.Column<long>(type: "INTEGER", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    OperatorId = table.Column<int>(type: "INTEGER", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", nullable: false),
                    Note = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashMoveVoids", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashMoves_RequestId",
                table: "CashMoves",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashMoves_ShiftId",
                table: "CashMoves",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_CashMoveVoids_CashMoveId",
                table: "CashMoveVoids",
                column: "CashMoveId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashMoves");

            migrationBuilder.DropTable(
                name: "CashMoveVoids");

            migrationBuilder.DropColumn(
                name: "CountLockedAtUtc",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "LockedCount",
                table: "Shifts");
        }
    }
}
