using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warnet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Alur10Connection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DisconnectedAtUtc",
                table: "Sessions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockNotice",
                table: "Pcs",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsReplacement",
                table: "GuestTickets",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SourcePcNumber",
                table: "GuestTickets",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 1,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 2,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 3,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 4,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 5,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 6,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 7,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 8,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 9,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 10,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 11,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 12,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 13,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 14,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 15,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 16,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 17,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 18,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 19,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 20,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 21,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 22,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 23,
                column: "LockNotice",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 24,
                column: "LockNotice",
                value: null);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DisconnectedAtUtc",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "LockNotice",
                table: "Pcs");

            migrationBuilder.DropColumn(
                name: "IsReplacement",
                table: "GuestTickets");

            migrationBuilder.DropColumn(
                name: "SourcePcNumber",
                table: "GuestTickets");
        }
    }
}
