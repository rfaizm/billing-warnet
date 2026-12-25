using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Warnet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LancarIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Payments_Status_PcId",
                table: "Payments",
                columns: new[] { "Status", "PcId" });

            migrationBuilder.CreateIndex(
                name: "IX_FoodOrders_PcId",
                table: "FoodOrders",
                column: "PcId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payments_Status_PcId",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_FoodOrders_PcId",
                table: "FoodOrders");
        }
    }
}
