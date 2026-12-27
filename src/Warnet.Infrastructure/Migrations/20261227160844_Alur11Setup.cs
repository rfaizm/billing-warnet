using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warnet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Alur11Setup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MachineName",
                table: "Pcs",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PairedAtUtc",
                table: "Pcs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Registered",
                table: "Pcs",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "TokenHash",
                table: "Pcs",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 2,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 3,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 4,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 5,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 6,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 7,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 8,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 9,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 10,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 11,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 12,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 13,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 14,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 15,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 16,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 17,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 18,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 19,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 20,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 21,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 22,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 23,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 24,
                columns: new[] { "MachineName", "PairedAtUtc", "Registered", "TokenHash" },
                values: new object[] { null, null, true, null });

            migrationBuilder.CreateIndex(
                name: "IX_Pcs_TokenHash",
                table: "Pcs",
                column: "TokenHash",
                unique: true,
                filter: "\"TokenHash\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Pcs_TokenHash",
                table: "Pcs");

            migrationBuilder.DropColumn(
                name: "MachineName",
                table: "Pcs");

            migrationBuilder.DropColumn(
                name: "PairedAtUtc",
                table: "Pcs");

            migrationBuilder.DropColumn(
                name: "Registered",
                table: "Pcs");

            migrationBuilder.DropColumn(
                name: "TokenHash",
                table: "Pcs");
        }
    }
}
