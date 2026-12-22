using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warnet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Alur6PcControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Paused",
                table: "Sessions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "NeedsCheck",
                table: "Pcs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "NeedsCheckNote",
                table: "Pcs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BlockedApps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ExeName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    AddedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    OperatorId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlockedApps", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PcActionLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PcId = table.Column<int>(type: "INTEGER", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    OperatorId = table.Column<int>(type: "INTEGER", nullable: false),
                    Action = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Detail = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PcActionLogs", x => x.Id);
                });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 2,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 3,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 4,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 5,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 6,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 7,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 8,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 9,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 10,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 11,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 12,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 13,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 14,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 15,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 16,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 17,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 18,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 19,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 20,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 21,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 22,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 23,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 24,
                columns: new[] { "NeedsCheck", "NeedsCheckNote" },
                values: new object[] { false, null });

            migrationBuilder.CreateIndex(
                name: "IX_BlockedApps_ExeName",
                table: "BlockedApps",
                column: "ExeName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PcActionLogs_PcId_AtUtc",
                table: "PcActionLogs",
                columns: new[] { "PcId", "AtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BlockedApps");

            migrationBuilder.DropTable(
                name: "PcActionLogs");

            migrationBuilder.DropColumn(
                name: "Paused",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "NeedsCheck",
                table: "Pcs");

            migrationBuilder.DropColumn(
                name: "NeedsCheckNote",
                table: "Pcs");
        }
    }
}
