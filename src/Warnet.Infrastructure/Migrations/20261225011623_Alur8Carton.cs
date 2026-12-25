using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warnet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Alur8Carton : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CartonPrice",
                table: "Products",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CartonSize",
                table: "Products",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ExtraCost",
                table: "Products",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CartonPrice",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "CartonSize",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ExtraCost",
                table: "Products");
        }
    }
}
