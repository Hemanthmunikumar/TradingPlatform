namespace TradingPlatform.Application.Interfaces.AI;

public record PreMarket21EmaSignalDto(
    string Symbol,
    string Name,
    decimal SpotPrice,
    decimal PrevClose,
    decimal GainPercent,
    long Volume,
    decimal Ema21,
    decimal DistanceToEmaPercent,
    string Status, // "ACTIVE_BUY_AT_21EMA" or "MONITORING_PULLBACK"
    string SuggestedAtmOption, // e.g. "1000 CE", "1250 CE"
    decimal StopLoss,
    decimal TargetPrice,
    string Strategy,
    string Timeframe,
    DateTime Timestamp,
    string OptionSymbol = "",
    decimal OptionLtp = 0m,
    decimal OptionEma21 = 0m,
    decimal OptionStopLoss = 0m,
    decimal OptionTarget = 0m,
    bool UptrendConfirmed = true,
    string NewsSentiment = "NEUTRAL",
    string NewsHeadline = "",
    long TotalCeChgOi = 0,
    long TotalPeChgOi = 0,
    decimal? CallOiWall = null,
    bool BullishOiConfirmed = false,
    string OiSource = "black-scholes-fallback"
);

public record PreMarketScanResponse(
    string Strategy,
    decimal MinGain,
    decimal MaxGain,
    long MinVolume,
    int TotalScanned,
    int HitCount,
    IReadOnlyList<PreMarket21EmaSignalDto> Signals,
    decimal StopLossPercent = 2.5m,
    decimal TargetPercent = 10.0m,
    string Side = "BULLISH"
);

public record IndiaOrbHitDto(
    string Symbol,
    string Exchange,
    IReadOnlyList<string> Setups,
    decimal Price,
    decimal PrevClose,
    decimal Rsi,
    long Volume,
    bool NearUpperCircuit,
    string SquareOff,
    string SessionClose,
    DateTime? Timestamp = null,
    string? SuggestedAtmOption = null,
    string? OptionSymbol = null,
    decimal? OptionLtp = null,
    decimal? OptionStopLoss = null,
    decimal? OptionTarget = null,
    long TotalCeChgOi = 0,
    long TotalPeChgOi = 0,
    decimal? CallOiWall = null,
    bool BullishOiConfirmed = false,
    string OiSource = "black-scholes-fallback"
);

public record IndiaInsiderDealDto(
    string Id,
    string Kind,
    string Date,
    string Symbol,
    string Security,
    string Client,
    string Side,
    string Action,
    long Shares,
    decimal Price,
    decimal ValueInr,
    bool SameDayBothSides
);

public record IndiaNewsItemDto(
    string Source,
    string Kind,
    string Symbol,
    string Title,
    string Publisher,
    string Link,
    string TimeIst,
    IReadOnlyList<string> Tags,
    bool IsRedFlag
);

public record IndiaNewsResponse(
    string Symbol,
    decimal? Price,
    decimal? ChangePercent,
    bool HasRedFlag,
    string RedFlagReason,
    IReadOnlyList<IndiaNewsItemDto> Items
);

public record IndiaQuarterlyResultDto(
    string Fiscal,
    string EndDate,
    decimal? RevenueCrore,
    decimal? NetProfitCrore,
    decimal? RevenueYoyPercent,
    decimal? NetProfitYoyPercent,
    decimal? EbitdaMarginPercent,
    decimal? NetMarginPercent,
    decimal? EpsDiluted
);

public record IndiaAnalystResultDto(
    string Symbol,
    string NextResultsNote,
    bool ResultsImminent,
    IReadOnlyList<string> Changes,
    IReadOnlyList<IndiaQuarterlyResultDto> Quarters
);

public record IndiaEntryCheckDto(
    string Symbol,
    string Status,
    string Phase,
    string Reason,
    decimal? Level,
    decimal? LastClose,
    decimal? VolumeRatio,
    string SquareOffTime,
    string SessionCloseTime
);

public record IndiaTimeMachineDto(
    string Symbol,
    string Date,
    decimal Entry,
    decimal Stop,
    decimal Target,
    int Replays,
    decimal TargetFirstPercent,
    decimal StopFirstPercent,
    decimal NeitherPercent,
    decimal GreenPercent,
    decimal AvgRGross,
    decimal AvgRNet,
    decimal ChargesRoundTrip,
    string Verdict
);

public record NiftyRegimeDto(
    string Symbol,
    decimal Price,
    decimal PrevClose,
    decimal ChangePercent,
    decimal Ema21,
    string Regime, // BULLISH, NEUTRAL, BEARISH
    bool AllowIntradayLongs,
    string Summary,
    DateTime Timestamp
);

public record OptionChainGreeksDto(
    string Symbol,
    decimal SpotPrice,
    decimal AtmStrike,
    decimal? Pcr,
    decimal? CallOiWall,
    decimal? PutOiWall,
    decimal? MaxPain,
    decimal IvPercent,
    decimal Delta,
    decimal ThetaPerDay,
    decimal Vega,
    bool HasResistanceWall,
    string Source,
    DateTime Timestamp,
    long TotalCeChgOi = 0,
    long TotalPeChgOi = 0,
    decimal? ChgOiPcr = null,
    long AtmCeOi = 0,
    decimal? AtmCeSpreadPct = null,
    decimal? OptionLtp = null,
    bool BullishOiConfirmed = false,
    bool OptionLiquid = false,
    DateOnly? ExpiryDate = null
);

public record LiveMarketQuoteDto(
    string Symbol,
    string Name,
    decimal Price,
    decimal PrevClose,
    decimal ChangePercent,
    decimal Ema20,
    decimal Ema50,
    decimal Ema200,
    decimal Vwap,
    decimal Rsi14,
    long Volume,
    decimal VolumeRatio,
    DateTime Timestamp
);

public interface IIndiaDayTraderService
{
    Task<PreMarketScanResponse> ScanPreMarket21EmaAsync(
        decimal minGain = 1.0m,
        decimal maxGain = 2.5m,
        long minVolume = 20000,
        string? symbols = null,
        CancellationToken ct = default,
        decimal minPrice = 0m,
        bool foOnly = false,
        bool allowMockFallback = true,
        string side = "BULLISH");

    Task<IReadOnlyList<IndiaOrbHitDto>> ScanOrbBreakoutsAsync(
        string? symbols = null,
        int minPrice = 20,
        long minTurnover = 50000000,
        CancellationToken ct = default,
        string side = "BULLISH");

    Task<IReadOnlyList<IndiaInsiderDealDto>> GetInsiderDealsAsync(
        int limit = 20,
        string? symbol = null,
        CancellationToken ct = default);

    Task<IndiaNewsResponse> GetStockNewsAsync(
        string symbol,
        int hours = 48,
        CancellationToken ct = default);

    Task<IndiaAnalystResultDto> GetQuarterlyResultsAsync(
        string symbol,
        int quarters = 2,
        CancellationToken ct = default);

    Task<IndiaEntryCheckDto> CheckEntryConfirmationAsync(
        string symbol,
        decimal? level = null,
        decimal minVolumeX = 1.2m,
        CancellationToken ct = default);

    Task<IndiaTimeMachineDto> RunTimeMachineAsync(
        string symbol,
        decimal entry,
        decimal stop,
        decimal target,
        string? entryTime = null,
        CancellationToken ct = default);

    Task<NiftyRegimeDto> GetNiftyRegimeAsync(CancellationToken ct = default);

    Task<OptionChainGreeksDto> GetOptionChainGreeksAsync(
        string symbol,
        decimal spotPrice = 0m,
        CancellationToken ct = default,
        string optionType = "CE");

    Task<IReadOnlyDictionary<string, LiveMarketQuoteDto>> GetLiveQuotesAsync(
        IEnumerable<string> symbols,
        CancellationToken ct = default);

    Task<int> GetOptionLotSizeAsync(
        string underlyingSymbol,
        CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, decimal>> GetUpstoxLtpsAsync(
        IEnumerable<string> symbols,
        CancellationToken ct = default);
}
