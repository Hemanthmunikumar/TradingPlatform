using System.ComponentModel.DataAnnotations.Schema;
using TradingPlatform.Domain.Common;

namespace TradingPlatform.Domain.Entities;

public class AccountConfiguration : BaseEntity, IMustHaveTenant
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid TradingAccountId { get; set; }
    public TradingAccount TradingAccount { get; set; } = null!;

    public decimal MaxCapitalAllocation { get; set; } = 100000m;
    public decimal MaxOrderValue { get; set; } = 25000m;
    public int MaxPositions { get; set; } = 5;
    public decimal MaxRiskPerTradePercent { get; set; } = 1.0m;
    public decimal DailyLossLimit { get; set; } = 5000m;
    public decimal MaxExposurePerStockPercent { get; set; } = 20.0m;
    public int MaxTradesPerDay { get; set; } = 10;
    public bool StopLossRequired { get; set; } = true;
    public int ApprovalDurationSeconds { get; set; } = 60;
    public bool AutoExecuteOnTimeout { get; set; } // default false for live accounts
    public bool KillSwitchActive { get; set; }
    public TimeOnly TradingScheduleStart { get; set; } = new(9, 15);
    public TimeOnly TradingScheduleEnd { get; set; } = new(15, 30);
    public TimeOnly IntradaySquareOffTime { get; set; } = new(15, 15);

    // Selected Trading Segment: Both, Intraday, Delivery
    public string AllowedTradingSegment { get; set; } = "Both";

    // Intraday Specific Configurations
    public int IntradayMinVolume { get; set; } = 20000;
    public decimal IntradayStopLossPercent { get; set; } = 2.0m;
    public decimal IntradayTargetPercent { get; set; } = 5.0m;
    public decimal IntradayMaxCapitalAllocation { get; set; } = 500000m;
    public decimal IntradayMaxOrderValue { get; set; } = 50000m;
    public decimal IntradayDailyLossLimit { get; set; } = 10000m;
    public int IntradayMaxPositions { get; set; } = 5;
    public bool IntradayFoOnly { get; set; } = true;
    public decimal IntradayMinPrice { get; set; } = 300m;
    public bool IntradayTimeWindowEnabled { get; set; } = true;

    // Strategy-Specific Auto-Order Toggles & Daily Max Orders
    [Column("enable_ema21_auto_orders")]
    public bool EnableEma21AutoOrders { get; set; } = true;
    [Column("ema21_max_orders_per_day")]
    public int Ema21MaxOrdersPerDay { get; set; } = 3;
    [Column("enable_orb5m_auto_orders")]
    public bool EnableOrb5mAutoOrders { get; set; } = true;
    [Column("orb5m_max_orders_per_day")]
    public int Orb5mMaxOrdersPerDay { get; set; } = 4;
    [Column("enable_strong_buy_auto_orders")]
    public bool EnableStrongBuyAutoOrders { get; set; } = true;
    [Column("strong_buy_max_orders_per_day")]
    public int StrongBuyMaxOrdersPerDay { get; set; } = 2;
    [Column("intraday_instrument_mode")]
    public string IntradayInstrumentMode { get; set; } = "Auto"; // Auto, Equity, Option

    // Delivery Specific Configurations
    public int DeliveryMinVolume { get; set; } = 50000;
    public decimal DeliveryStopLossPercent { get; set; } = 4.0m;
    public decimal DeliveryTargetPercent { get; set; } = 10.0m;
    public decimal DeliveryMaxCapitalAllocation { get; set; } = 500000m;
    public decimal DeliveryMaxOrderValue { get; set; } = 100000m;
    public decimal DeliveryDailyLossLimit { get; set; } = 20000m;
    public int DeliveryMaxPositions { get; set; } = 10;
}

public class RiskProfile : BaseEntity, IMustHaveTenant
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid TradingAccountId { get; set; }
    public TradingAccount TradingAccount { get; set; } = null!;

    public string ProfileName { get; set; } = "Conservative";
    public decimal MaxCapital { get; set; }
    public decimal MaxDailyLoss { get; set; }
    public decimal MaxPositionSize { get; set; }
    public bool IsActive { get; set; } = true;
}
