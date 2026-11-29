using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIntradayFoMinPriceAndTimeWindow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "intraday_fo_only",
                table: "account_configurations",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<decimal>(
                name: "intraday_min_price",
                table: "account_configurations",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 300m);

            migrationBuilder.AddColumn<bool>(
                name: "intraday_time_window_enabled",
                table: "account_configurations",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "intraday_fo_only",
                table: "account_configurations");

            migrationBuilder.DropColumn(
                name: "intraday_min_price",
                table: "account_configurations");

            migrationBuilder.DropColumn(
                name: "intraday_time_window_enabled",
                table: "account_configurations");
        }
    }
}
