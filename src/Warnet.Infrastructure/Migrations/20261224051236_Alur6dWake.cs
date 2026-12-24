using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warnet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Alur6dWake : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MacAddress",
                table: "Pcs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 1,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 2,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 3,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 4,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 5,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 6,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 7,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 8,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 9,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 10,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 11,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 12,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 13,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 14,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 15,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 16,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 17,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 18,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 19,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 20,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 21,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 22,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 23,
                column: "MacAddress",
                value: null);

            migrationBuilder.UpdateData(
                table: "Pcs",
                keyColumn: "Id",
                keyValue: 24,
                column: "MacAddress",
                value: null);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MacAddress",
                table: "Pcs");
        }
    }
}
