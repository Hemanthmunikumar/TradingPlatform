using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingPlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStrategyAutoOrderLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "enable_ema21_auto_orders",
                table: "account_configurations",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "ema21_max_orders_per_day",
                table: "account_configurations",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<bool>(
                name: "enable_orb5m_auto_orders",
                table: "account_configurations",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "orb5m_max_orders_per_day",
                table: "account_configurations",
                type: "integer",
                nullable: false,
                defaultValue: 4);

            migrationBuilder.AddColumn<bool>(
                name: "enable_strong_buy_auto_orders",
                table: "account_configurations",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "strong_buy_max_orders_per_day",
                table: "account_configurations",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<string>(
                name: "strategy_tag",
                table: "pending_trade_approvals",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "enable_ema21_auto_orders", table: "account_configurations");
            migrationBuilder.DropColumn(name: "ema21_max_orders_per_day", table: "account_configurations");
            migrationBuilder.DropColumn(name: "enable_orb5m_auto_orders", table: "account_configurations");
            migrationBuilder.DropColumn(name: "orb5m_max_orders_per_day", table: "account_configurations");
            migrationBuilder.DropColumn(name: "enable_strong_buy_auto_orders", table: "account_configurations");
            migrationBuilder.DropColumn(name: "strong_buy_max_orders_per_day", table: "account_configurations");
            migrationBuilder.DropColumn(name: "strategy_tag", table: "pending_trade_approvals");
        }
    }
}
