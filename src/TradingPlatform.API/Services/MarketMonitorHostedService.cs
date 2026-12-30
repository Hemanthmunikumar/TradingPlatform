using Microsoft.EntityFrameworkCore;
using TradingPlatform.Application.Interfaces.AI;
using TradingPlatform.Application.Interfaces.Approvals;
using TradingPlatform.Contracts.Approvals;
using TradingPlatform.Domain.Enums;
using TradingPlatform.Infrastructure.Persistence;

namespace TradingPlatform.API.Services;

/// <summary>
/// Background market monitor that scans NSE F&O stocks during market hours (09:00-15:25 IST, Mon-Fri)
/// and raises Pending Trade Approvals + SignalR notifications.
/// Orders only auto-execute if AutoExecuteOnTimeout is explicitly enabled in account configuration.
/// </summary>
public class MarketMonitorHostedService(
    IServiceProvider serviceProvider,
    ILogger<MarketMonitorHostedService> logger) : BackgroundService
{
    private static readonly TimeZoneInfo IstZone = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "India Standard Time" : "Asia/Kolkata");

    private readonly HashSet<string> _alertedToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HotWatchItem> _hotWatchlist = new(StringComparer.OrdinalIgnoreCase);
    private DateOnly _lastAlertDate = DateOnly.MinValue;

    private sealed record HotWatchItem(
        string Symbol,
        string Name,
        string StrategyTag,
        decimal TriggerPrice,
        decimal MaxChasePrice,
        decimal ReferenceEma21,
        decimal GainPercent,
        string? OptionSymbol,
        string? SuggestedAtmOption,
        decimal OptionLtp,
        decimal OptionSl,
        decimal OptionTgt,
        string OptionType = "CE",
        DateTime ExpiresAtUtc = default,
        int ConfirmHits = 0);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("MarketMonitorHostedService started (Tier 1: 5m candle-close +5s, Tier 2: 2.5s Upstox Hot Watchlist)");

        try
        {
            using var cmdScope = serviceProvider.CreateScope();
            var tg = cmdScope.ServiceProvider.GetService<TradingPlatform.Application.Interfaces.Notifications.ITelegramAlertService>();
            if (tg != null) await tg.RegisterBotCommandsAsync(stoppingToken);
        }
        catch { }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var delay = GetDelayToNextScan(DateTime.UtcNow);
                await PollHotWatchlistUntilNextScanAsync(delay, stoppingToken);

                var istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, IstZone);
                var today = DateOnly.FromDateTime(istNow);
                if (today != _lastAlertDate)
                {
                    _alertedToday.Clear();
                    _hotWatchlist.Clear();
                    _lastAlertDate = today;

                    // Daily 10-day purge of resolved PendingTradeApprovals (safe FK unlink on TradingOrders first)
                    try
                    {
                        using var purgeScope = serviceProvider.CreateScope();
                        var purgeDb = purgeScope.ServiceProvider.GetRequiredService<TradingDbContext>();
                        var cutoffUtc = DateTime.UtcNow.AddDays(-10);

                        var oldIds = await purgeDb.PendingTradeApprovals
                            .Where(p => p.CreatedAtUtc < cutoffUtc && p.Status != TradingPlatform.Domain.Enums.ApprovalStatus.Pending)
                            .Select(p => p.Id)
                            .ToListAsync(stoppingToken);

                        if (oldIds.Count > 0)
                        {
                            await purgeDb.TradingOrders
                                .Where(o => o.PendingTradeApprovalId != null && oldIds.Contains(o.PendingTradeApprovalId.Value))
                                .ExecuteUpdateAsync(s => s.SetProperty(o => o.PendingTradeApprovalId, (Guid?)null), stoppingToken);

                            var deleted = await purgeDb.PendingTradeApprovals
                                .Where(p => oldIds.Contains(p.Id))
                                .ExecuteDeleteAsync(stoppingToken);

                            logger.LogInformation("Purged {Count} PendingTradeApprovals older than 10 days (before {Cutoff:yyyy-MM-dd}).", deleted, cutoffUtc);
                        }
                    }
                    catch (Exception purgeEx)
                    {
                        logger.LogWarning(purgeEx, "Failed running 10-day PendingTradeApprovals purge");
                    }
                }

                // Run only on weekdays and non-holidays
                if (istNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || IsNseHoliday(today))
                    continue;

                var time = TimeOnly.FromDateTime(istNow);

                // Morning 06:05-08:55 IST reminder if Zerodha daily token expired at 06:00 IST
                if (time >= new TimeOnly(6, 5) && time < new TimeOnly(9, 0))
                {
                    var remKey = $"ZREM:{today:yyyyMMdd}";
                    if (_alertedToday.Add(remKey))
                    {
                        using var remScope = serviceProvider.CreateScope();
                        var remDb = remScope.ServiceProvider.GetRequiredService<TradingDbContext>();
                        var notifier = remScope.ServiceProvider.GetRequiredService<TradingPlatform.Application.Interfaces.Notifications.ITradingNotificationService>();
                        var expiredZerodhas = await remDb.BrokerConnections
                            .Include(bc => bc.BrokerProvider)
                            .Where(bc => bc.IsActive
                                && bc.BrokerProvider.Code == BrokerCode.Zerodha
                                && (!bc.IsAuthenticated || !bc.TokenExpiresAtUtc.HasValue || bc.TokenExpiresAtUtc.Value <= DateTime.UtcNow))
                            .ToListAsync(stoppingToken);

                        if (expiredZerodhas.Count > 0)
                        {
                            await notifier.PublishSystemAlertAsync(
                                new TradingPlatform.Contracts.Notifications.SystemAlertNotificationDto(
                                    Level: "Warning",
                                    Title: "Zerodha Daily Session Expired (06:00 IST)",
                                    Message: "Zerodha invalidates Kite access tokens daily at 06:00 IST. Open Brokers & Accounts and click Re-authenticate before 09:00 IST.",
                                    TimestampUtc: DateTime.UtcNow),
                                stoppingToken);

                            var telegram = remScope.ServiceProvider.GetService<TradingPlatform.Application.Interfaces.Notifications.ITelegramAlertService>();
                            if (telegram != null)
                            {
                                foreach (var userId in expiredZerodhas.Select(z => z.UserId).Distinct())
                                {
                                    await telegram.SendToUserAsync(
                                        userId,
                                        "🔑 <b>Zerodha Daily Session Expired (06:00 IST)</b>\nRe-authenticate before 09:00 IST:\nhttps://strikesutra.duckdns.org/brokers",
                                        stoppingToken);
                                }
                            }
                        }
                    }
                    continue;
                }

                // 15:35 IST End-of-Day Telegram Summary
                if (time >= new TimeOnly(15, 35) && time <= new TimeOnly(15, 50))
                {
                    var eodKey = $"EOD:{today:yyyyMMdd}";
                    if (_alertedToday.Add(eodKey))
                    {
                        using var eodScope = serviceProvider.CreateScope();
                        var eodDb = eodScope.ServiceProvider.GetRequiredService<TradingDbContext>();
                        var tg = eodScope.ServiceProvider.GetService<TradingPlatform.Application.Interfaces.Notifications.ITelegramAlertService>();
                        if (tg != null)
                        {
                            var eodTodayStartUtc = TimeZoneInfo.ConvertTimeToUtc(istNow.Date, IstZone);
                            var activeAccounts = await eodDb.TradingAccounts
                                .AsNoTracking()
                                .Include(a => a.BrokerConnection)
                                .Where(a => a.IsActive && a.BrokerConnection.IsActive)
                                .OrderByDescending(a => a.TradingMode == Domain.Enums.TradingMode.Live)
                                .ToListAsync(stoppingToken);

                            foreach (var userGroup in activeAccounts.GroupBy(a => a.UserId))
                            {
                                var sb = new System.Text.StringBuilder();
                                sb.AppendLine($"📈 <b>StrikeSutra EOD Summary ({today:dd MMM yyyy})</b>");
                                foreach (var activeAcc in userGroup)
                                {
                                    var ordersToday = await eodDb.TradingOrders
                                        .CountAsync(o => o.TradingAccountId == activeAcc.Id && o.TradingMode == activeAcc.TradingMode && o.SubmittedAtUtc >= eodTodayStartUtc, stoppingToken);
                                    var openPos = await eodDb.Positions
                                        .AsNoTracking()
                                        .Where(p => p.TradingAccountId == activeAcc.Id && p.TradingMode == activeAcc.TradingMode && p.IsOpen)
                                        .ToListAsync(stoppingToken);
                                    var unrealized = openPos.Sum(p => (p.CurrentPrice - p.AverageBuyPrice) * p.Quantity);
                                    var realized = openPos.Sum(p => p.RealizedNetPnL);

                                    sb.AppendLine($"\n🏦 <b>{activeAcc.BrokerConnection.DisplayName}</b> ({activeAcc.TradingMode})");
                                    sb.AppendLine($"• Orders: <b>{ordersToday}</b> | Open: <b>{openPos.Count}</b> | Realized: <b>₹{realized:+N2;-N2;0.00}</b> | Unrealized: <b>₹{unrealized:+N2;-N2;0.00}</b>");
                                }
                                await tg.SendToUserAsync(userGroup.Key, sb.ToString().TrimEnd(), stoppingToken);
                            }
                        }
                    }
                }

                if (time < new TimeOnly(9, 0) || time > new TimeOnly(15, 25))
                    continue;

                using var scope = serviceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<TradingDbContext>();
                var scanner = scope.ServiceProvider.GetRequiredService<IIndiaDayTraderService>();
                var approvals = scope.ServiceProvider.GetRequiredService<ITradeApprovalService>();

                var activeAccount = await db.TradingAccounts
                    .Include(a => a.BrokerConnection)
                    .Include(a => a.Configuration)
                    .Where(a => a.IsActive && a.TradingEnabled && a.BrokerConnection.IsActive)
                    .OrderByDescending(a => a.BrokerConnection.BrokerProvider.Code == BrokerCode.Zerodha)
                    .FirstOrDefaultAsync(stoppingToken);

                if (activeAccount == null || (activeAccount.Configuration?.KillSwitchActive ?? false))
                    continue;

                // Strategy eligibility windows (global session is 09:15-15:25 IST; each strategy has its own window)
                var timeWindowEnabled = activeAccount.Configuration?.IntradayTimeWindowEnabled ?? true;
                var inEma21Window = !timeWindowEnabled
                    || (time >= new TimeOnly(9, 30) && time <= new TimeOnly(11, 15))
                    || (time >= new TimeOnly(13, 30) && time <= new TimeOnly(14, 0));
                var inOrbWindow = !timeWindowEnabled
                    ? (time >= new TimeOnly(9, 20) && time <= new TimeOnly(11, 30))
                    : (time >= new TimeOnly(9, 20) && time <= new TimeOnly(11, 15));
                var inStrongBuyWindow = !timeWindowEnabled
                    ? (time >= new TimeOnly(9, 25) && time <= new TimeOnly(14, 45))
                    : ((time >= new TimeOnly(9, 30) && time <= new TimeOnly(11, 15))
                        || (time >= new TimeOnly(13, 30) && time <= new TimeOnly(14, 30)));

                // Always-on NIFTY 50 Market-Regime Gate for Intraday longs
                var niftyRegime = await scanner.GetNiftyRegimeAsync(stoppingToken);
                if (time >= new TimeOnly(9, 20) && niftyRegime.Price > 0)
                {
                    var niftyUtc = niftyRegime.Timestamp.Kind switch
                    {
                        DateTimeKind.Utc => niftyRegime.Timestamp,
                        DateTimeKind.Local => niftyRegime.Timestamp.ToUniversalTime(),
                        _ => DateTime.SpecifyKind(niftyRegime.Timestamp, DateTimeKind.Utc)
                    };
                    var niftyIstDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(niftyUtc, IstZone));
                    if (niftyIstDate < today)
                    {
                        if (_alertedToday.Add($"HOLIDAY:{today:yyyyMMdd}"))
                            logger.LogInformation("MarketMonitor: NSE appears closed today ({Today}; NIFTY last bar {BarDate}). Skipping intraday scans.", today, niftyIstDate);
                        continue;
                    }
                }
                var tgBroadcast = scope.ServiceProvider.GetService<TradingPlatform.Application.Interfaces.Notifications.ITelegramAlertService>();
                var regimeKey = $"{today:yyyyMMdd}:REGIME:{niftyRegime.Regime}";
                if (tgBroadcast != null && _alertedToday.Add(regimeKey))
                {
                    await tgBroadcast.SendToGroupAsync(
                        $"📊 <b>NIFTY 50 Regime Update: {niftyRegime.Regime}</b>\n" +
                        $"Level: <b>{niftyRegime.Price:N2}</b> ({niftyRegime.ChangePercent:+0.00;-0.00}%)\n" +
                        $"{niftyRegime.Summary}",
                        stoppingToken);
                }

                var isBearish = !niftyRegime.AllowIntradayLongs;
                var scanSide = isBearish ? "BEARISH" : "BULLISH";
                var optType = isBearish ? "PE" : "CE";
                var modeBadge = isBearish ? "🔴📉 PUT (PE)" : "🟢📈 CALL (CE)";

                var minVol = activeAccount.Configuration?.IntradayMinVolume > 0
                    ? activeAccount.Configuration.IntradayMinVolume
                    : 20000;
                var minPrice = activeAccount.Configuration?.IntradayMinPrice ?? 300m;
                var foOnly = activeAccount.Configuration?.IntradayFoOnly ?? true;
                var duration = activeAccount.Configuration?.ApprovalDurationSeconds > 0
                    ? activeAccount.Configuration.ApprovalDurationSeconds
                    : 60;

                var slPct = activeAccount.Configuration?.IntradayStopLossPercent > 0
                    ? activeAccount.Configuration.IntradayStopLossPercent
                    : 1.5m;
                var tgtPct = activeAccount.Configuration?.IntradayTargetPercent > 0
                    ? activeAccount.Configuration.IntradayTargetPercent
                    : 3.0m;
                var slFactor = 1m - (slPct / 100m);
                var tgtFactor = 1m + (tgtPct / 100m);
                var monitorTodayStartUtc = TimeZoneInfo.ConvertTimeToUtc(istNow.Date, IstZone);

                var allowMock = activeAccount.TradingMode != TradingMode.Live;
                if (inEma21Window)
                {
                var scan = await scanner.ScanPreMarket21EmaAsync(1.0m, 2.5m, minVol, null, stoppingToken, minPrice, foOnly, allowMock, scanSide);

                // Stage A: READY_AT_21EMA / READY_BEAR_AT_21EMA (watch/alert only + enroll into 2.5s Tier-2 Hot Watchlist)
                var readyStatus = isBearish ? "READY_BEAR_AT_21EMA" : "READY_AT_21EMA";
                foreach (var ready in scan.Signals.Where(s => s.Status == readyStatus))
                {
                    var activeKey = $"{today:yyyyMMdd}:EMA21:{ready.Symbol}";
                    if (!_alertedToday.Contains(activeKey))
                    {
                        var buffer = Math.Max(0.25m, Math.Round(ready.SpotPrice * 0.0015m, 2));
                        var trigger = isBearish
                            ? Math.Round(Math.Min(ready.SpotPrice, ready.Ema21) - buffer, 2)
                            : Math.Round(Math.Max(ready.SpotPrice, ready.Ema21) + buffer, 2);
                        var maxChase = isBearish
                            ? Math.Round(trigger * 0.9935m, 2)
                            : Math.Round(trigger * 1.0065m, 2);

                        _hotWatchlist[ready.Symbol] = new HotWatchItem(
                            Symbol: ready.Symbol,
                            Name: ready.Name,
                            StrategyTag: "EMA21",
                            TriggerPrice: trigger,
                            MaxChasePrice: maxChase,
                            ReferenceEma21: ready.Ema21,
                            GainPercent: ready.GainPercent,
                            OptionSymbol: ready.OptionSymbol,
                            SuggestedAtmOption: ready.SuggestedAtmOption,
                            OptionLtp: ready.OptionLtp,
                            OptionSl: ready.OptionStopLoss,
                            OptionTgt: ready.OptionTarget,
                            OptionType: optType,
                            ExpiresAtUtc: DateTime.UtcNow.AddMinutes(25));
                    }

                    var readyKey = $"GRP:{today:yyyyMMdd}:EMA21_READY:{optType}:{ready.Symbol}";
                    if (tgBroadcast != null && _alertedToday.Add(readyKey))
                    {
                        var dirTxt = isBearish ? "breakdown below" : "trigger above";
                        await tgBroadcast.SendToGroupAsync(
                            $"👀 {(isBearish ? "🔴" : "🟢")} <b>READY AT 21-EMA [{optType} Watch — No Order Yet]</b>\n" +
                            $"<b>{ready.Symbol}</b> @ ₹{ready.SpotPrice:F2} (21-EMA: ₹{ready.Ema21:F2}, {ready.GainPercent:+0.00;-0.00}%)\n" +
                            $"Watching every 2.5s for {dirTxt} ₹{_hotWatchlist[ready.Symbol].TriggerPrice:F2}.\n" +
                            $"ATM {optType}: {ready.SuggestedAtmOption} (Est. LTP ₹{ready.OptionLtp:F2})",
                            stoppingToken);
                    }
                }

                // Stage B: ACTIVE_BUY_AT_21EMA / ACTIVE_PE_AT_21EMA
                var activeStatus = isBearish ? "ACTIVE_PE_AT_21EMA" : "ACTIVE_BUY_AT_21EMA";
                foreach (var sig in scan.Signals.Where(s => s.Status == activeStatus))
                {
                    var key = $"{today:yyyyMMdd}:EMA21:{sig.Symbol}";
                    if (_alertedToday.Contains(key))
                        continue;

                    // Max chase guard: never chase >0.65% past 21-EMA
                    if ((!isBearish && sig.DistanceToEmaPercent > 0.65m) || (isBearish && sig.DistanceToEmaPercent < -0.65m))
                    {
                        logger.LogInformation("MarketMonitor skipped {Symbol}: extended {Dist}% from 21-EMA (max 0.65% chase guard)", sig.Symbol, sig.DistanceToEmaPercent);
                        continue;
                    }

                    var news = await scanner.GetStockNewsAsync(sig.Symbol, 24, stoppingToken);
                    if (!isBearish && news.HasRedFlag)
                    {
                        _alertedToday.Add(key);
                        logger.LogWarning("MarketMonitor skipped {Symbol} due to news red-flag: {Reason}", sig.Symbol, news.RedFlagReason);
                        continue;
                    }

                    var oc = await scanner.GetOptionChainGreeksAsync(sig.Symbol, sig.SpotPrice, stoppingToken, optType);
                    if (oc.HasResistanceWall)
                    {
                        _alertedToday.Add(key);
                        var wallVal = isBearish ? oc.PutOiWall : oc.CallOiWall;
                        logger.LogWarning("MarketMonitor skipped {Symbol} ({OptType}): heavy OI wall at ₹{Wall} near spot ₹{Spot}", sig.Symbol, optType, wallVal, sig.SpotPrice);
                        continue;
                    }
                    if (string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase) && !oc.BullishOiConfirmed)
                    {
                        _alertedToday.Add(key);
                        logger.LogInformation("MarketMonitor skipped {Symbol} ({OptType}): OI not confirming direction (CE Chg: {Ce}, PE Chg: {Pe})", sig.Symbol, optType, oc.TotalCeChgOi, oc.TotalPeChgOi);
                        continue;
                    }

                    _alertedToday.Add(key);
                    var topHeadline = news.Items.FirstOrDefault()?.Title;
                    var newsTag = !string.IsNullOrWhiteSpace(topHeadline) ? $" | News: {topHeadline}" : $" | News: {sig.NewsSentiment}";
                    var ocTag = oc.Pcr.HasValue ? $" | PCR: {oc.Pcr:F2}, Δ: {oc.Delta:F2}" : $" | ATM Δ: {oc.Delta:F2}";
                    var entryTag = isBearish ? "Bearish 21-EMA Reject (PE)" : "5m Bounce Confirmed (CE)";

                    var slPrice = Math.Round(sig.SpotPrice * slFactor, 2);
                    var rawTgt = Math.Round(sig.SpotPrice * tgtFactor, 2);
                    var tgtPrice = oc.CallOiWall.HasValue && oc.CallOiWall.Value > sig.SpotPrice
                        ? Math.Min(rawTgt, oc.CallOiWall.Value)
                        : rawTgt;

                    var modeToUse = isBearish ? "Option" : (activeAccount.Configuration?.IntradayInstrumentMode ?? "Auto");
                    var optLotSize = await scanner.GetOptionLotSizeAsync(sig.Symbol, stoppingToken);
                    var pick = SelectBestInstrument(
                        modeToUse,
                        time, activeAccount.Configuration?.IntradayMaxOrderValue ?? 40000m,
                        sig.Symbol, sig.SpotPrice, slPrice, tgtPrice,
                        sig.OptionSymbol, oc.OptionLtp ?? sig.OptionLtp, sig.OptionStopLoss, sig.OptionTarget, oc, optLotSize);
                    if (pick.Label == "SKIP")
                    {
                        logger.LogInformation("MarketMonitor skipped {Symbol} ({OptType}): {Reason}", sig.Symbol, optType, pick.Why);
                        continue;
                    }

                    var oiTag = FormatOiChgTag(oc, optType);
                    var relevantWall = isBearish ? oc.PutOiWall : oc.CallOiWall;
                    var wallTag = relevantWall.HasValue ? $" | {(isBearish ? "Put Support" : "Call Wall")}: ₹{relevantWall.Value:N0}" : "";
                    var labelTag = isBearish ? "PUT (PE)" : $"CALL (CE) • {pick.Label}";

                    var (created, skipNote) = await TryCreateStrategyApprovalAsync(
                        db, approvals, scanner, activeAccount, monitorTodayStartUtc,
                        strategyTag: "EMA21",
                        enabled: activeAccount.Configuration?.EnableEma21AutoOrders ?? true,
                        maxPerDay: activeAccount.Configuration?.Ema21MaxOrdersPerDay ?? 3,
                        underlyingSymbol: sig.Symbol,
                        symbol: pick.TargetSymbol,
                        exchange: pick.Exchange,
                        companyName: sig.Name,
                        entryPrice: pick.Entry,
                        stopLoss: pick.Sl,
                        target: pick.Tgt,
                        reason: $"[{labelTag} • {entryTag}] {pick.TargetSymbol} @ ₹{pick.Entry:F2} (Spot: {sig.Symbol} ₹{sig.SpotPrice:F2}, {sig.GainPercent:+0.00;-0.00}%). {pick.Why}{ocTag}{oiTag}{wallTag}{newsTag}",
                        durationSeconds: duration,
                        ct: stoppingToken);

                    if (tgBroadcast != null && _alertedToday.Add($"GRP:{key}"))
                    {
                        await tgBroadcast.SendToGroupAsync(
                            $"{modeBadge} <b>StrikeSutra Signal [{entryTag}]</b>\n" +
                            $"<b>{pick.TargetSymbol}</b> @ ₹{pick.Entry:F2} (Spot: {sig.Symbol} ₹{sig.SpotPrice:F2}, {sig.GainPercent:+0.00;-0.00}%)\n" +
                            $"Setup: {entryTag} | 21-EMA: ₹{sig.Ema21:F2}\n" +
                            $"Ref SL: ₹{pick.Sl:F2} | Ref Target: ₹{pick.Tgt:F2}\n" +
                            $"ATM {optType}: {sig.SuggestedAtmOption} (LTP ₹{(oc.OptionLtp ?? sig.OptionLtp):F2}){ocTag}{oiTag}{wallTag}\n" +
                            $"<i>{pick.Why}</i>" +
                            (created ? "" : $"\n<i>{skipNote}</i>"),
                            stoppingToken);
                    }
                }
                }

                // 5-min ORB Breakouts/Breakdowns (09:20 - 11:15 IST when window enabled)
                if (inOrbWindow)
                {
                    var orbHits = await scanner.ScanOrbBreakoutsAsync(null, (int)Math.Max(20, minPrice), 50000000, stoppingToken, scanSide);
                    foreach (var hit in orbHits.Where(h => !h.NearUpperCircuit && h.Setups.Count > 0))
                    {
                        var orbKey = $"{today:yyyyMMdd}:ORB5M:{hit.Symbol}";
                        if (_alertedToday.Contains(orbKey))
                            continue;

                        var news = await scanner.GetStockNewsAsync(hit.Symbol, 24, stoppingToken);
                        if (!isBearish && news.HasRedFlag)
                        {
                            _alertedToday.Add(orbKey);
                            logger.LogWarning("MarketMonitor 5m ORB skipped {Symbol} due to news red-flag: {Reason}", hit.Symbol, news.RedFlagReason);
                            continue;
                        }

                        var oc = await scanner.GetOptionChainGreeksAsync(hit.Symbol, hit.Price, stoppingToken, optType);
                        if (oc.HasResistanceWall)
                        {
                            _alertedToday.Add(orbKey);
                            var wallVal = isBearish ? oc.PutOiWall : oc.CallOiWall;
                            logger.LogWarning("MarketMonitor 5m ORB skipped {Symbol} ({OptType}): heavy OI wall at ₹{Wall} near spot ₹{Spot}", hit.Symbol, optType, wallVal, hit.Price);
                            continue;
                        }
                        if (string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase) && !oc.BullishOiConfirmed)
                        {
                            _alertedToday.Add(orbKey);
                            logger.LogInformation("MarketMonitor 5m ORB skipped {Symbol} ({OptType}): OI not confirming direction (CE Chg: {Ce}, PE Chg: {Pe})", hit.Symbol, optType, oc.TotalCeChgOi, oc.TotalPeChgOi);
                            continue;
                        }

                        _alertedToday.Add(orbKey);
                        var slPrice = Math.Round(hit.Price * slFactor, 2);
                        var rawTgt = Math.Round(hit.Price * tgtFactor, 2);
                        var tgtPrice = oc.CallOiWall.HasValue && oc.CallOiWall.Value > hit.Price
                            ? Math.Min(rawTgt, oc.CallOiWall.Value)
                            : rawTgt;

                        var modeToUse = isBearish ? "Option" : (activeAccount.Configuration?.IntradayInstrumentMode ?? "Auto");
                        var optLotSize = await scanner.GetOptionLotSizeAsync(hit.Symbol, stoppingToken);
                        var pick = SelectBestInstrument(
                            modeToUse,
                            time, activeAccount.Configuration?.IntradayMaxOrderValue ?? 40000m,
                            hit.Symbol, hit.Price, slPrice, tgtPrice,
                            hit.OptionSymbol, oc.OptionLtp ?? hit.OptionLtp ?? 0m, hit.OptionStopLoss ?? 0m, hit.OptionTarget ?? 0m, oc, optLotSize);
                        if (pick.Label == "SKIP")
                        {
                            logger.LogInformation("MarketMonitor 5m ORB skipped {Symbol} ({OptType}): {Reason}", hit.Symbol, optType, pick.Why);
                            continue;
                        }

                        var oiTag = FormatOiChgTag(oc, optType);
                        var relevantWall = isBearish ? oc.PutOiWall : oc.CallOiWall;
                        var wallTag = relevantWall.HasValue ? $" | {(isBearish ? "Put Support" : "Call Wall")}: ₹{relevantWall.Value:N0}" : "";
                        var labelTag = isBearish ? "PUT (PE) • Bearish 5m ORB" : $"CALL (CE) • {pick.Label} • 5m ORB";

                        var (created, skipNote) = await TryCreateStrategyApprovalAsync(
                            db, approvals, scanner, activeAccount, monitorTodayStartUtc,
                            strategyTag: "ORB5M",
                            enabled: activeAccount.Configuration?.EnableOrb5mAutoOrders ?? true,
                            maxPerDay: activeAccount.Configuration?.Orb5mMaxOrdersPerDay ?? 4,
                            underlyingSymbol: hit.Symbol,
                            symbol: pick.TargetSymbol,
                            exchange: pick.Exchange,
                            companyName: hit.Symbol,
                            entryPrice: pick.Entry,
                            stopLoss: pick.Sl,
                            target: pick.Tgt,
                            reason: $"[{labelTag}] {pick.TargetSymbol} @ ₹{pick.Entry:F2} ({string.Join(", ", hit.Setups)}, RSI {hit.Rsi}). {pick.Why}{oiTag}{wallTag}",
                            durationSeconds: duration,
                            ct: stoppingToken);

                        if (tgBroadcast != null && _alertedToday.Add($"GRP:{orbKey}"))
                        {
                            await tgBroadcast.SendToGroupAsync(
                                $"{modeBadge} <b>StrikeSutra Signal [5m ORB]</b>\n" +
                                $"<b>{pick.TargetSymbol}</b> @ ₹{pick.Entry:F2} (Spot: {hit.Symbol} ₹{hit.Price:F2}, RSI {hit.Rsi})\n" +
                                $"Setups: {string.Join(", ", hit.Setups)}\n" +
                                $"Ref SL: ₹{pick.Sl:F2} | Ref Target: ₹{pick.Tgt:F2}" +
                                (!string.IsNullOrWhiteSpace(hit.SuggestedAtmOption)
                                    ? $"\nATM {optType}: {hit.SuggestedAtmOption} (LTP ₹{(oc.OptionLtp ?? hit.OptionLtp ?? 0m):F2}, Δ {oc.Delta:F2}){oiTag}{wallTag}"
                                    : "") +
                                $"\n<i>{pick.Why}</i>" +
                                (created ? "" : $"\n<i>{skipNote}</i>"),
                                stoppingToken);
                        }
                    }
                }

                // AI Strong Buy Background Scan (every 10-min bucket inside StrongBuy window across F&O universe)
                if (inStrongBuyWindow)
                {
                    var sbSlot = $"{today:yyyyMMdd}:SB_SLOT:{istNow.Hour:D2}{istNow.Minute / 10}";
                    if (_alertedToday.Add(sbSlot))
                    {
                        var sbUniverse = LoadFoUniverse(int.MaxValue);
                        var quotes = await scanner.GetLiveQuotesAsync(sbUniverse, stoppingToken);
                        foreach (var kv in quotes)
                        {
                            var q = kv.Value;
                            var dirOk = isBearish
                                ? (q.ChangePercent <= -1.0m && q.ChangePercent >= -4.5m)
                                : (q.ChangePercent >= 1.0m && q.ChangePercent <= 4.5m);
                            var vwapOk = q.Vwap <= 0 || (isBearish ? q.Price <= q.Vwap : q.Price >= q.Vwap);
                            var rsiOk = q.Rsi14 <= 0 || (isBearish ? (q.Rsi14 >= 28m && q.Rsi14 <= 48m) : (q.Rsi14 >= 52m && q.Rsi14 <= 72m));
                            if (q.Price < minPrice || !dirOk || q.Volume < minVol || !vwapOk || !rsiOk)
                                continue;

                            var sbKey = $"{today:yyyyMMdd}:STRONG_BUY:{q.Symbol}";
                            if (_alertedToday.Contains(sbKey))
                                continue;

                            var news = await scanner.GetStockNewsAsync(q.Symbol, 24, stoppingToken);
                            if (!isBearish && news.HasRedFlag)
                            {
                                _alertedToday.Add(sbKey);
                                continue;
                            }

                            var oc = await scanner.GetOptionChainGreeksAsync(q.Symbol, q.Price, stoppingToken, optType);
                            if (oc.HasResistanceWall)
                            {
                                _alertedToday.Add(sbKey);
                                var wallVal = isBearish ? oc.PutOiWall : oc.CallOiWall;
                                logger.LogWarning("MarketMonitor STRONG_BUY skipped {Symbol} ({OptType}): heavy OI wall at ₹{Wall}", q.Symbol, optType, wallVal);
                                continue;
                            }
                            if (!string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase) || !oc.BullishOiConfirmed)
                            {
                                logger.LogInformation("MarketMonitor STRONG_BUY skipped {Symbol} ({OptType}): requires live Upstox F&O option chain with confirming OI (source={Source})", q.Symbol, optType, oc.Source);
                                continue;
                            }

                            _alertedToday.Add(sbKey);
                            var slPrice = Math.Round(q.Price * slFactor, 2);
                            var tgtPrice = Math.Round(q.Price * tgtFactor, 2);

                            var strikeStr = oc.AtmStrike > 0
                                ? (oc.AtmStrike == Math.Floor(oc.AtmStrike) ? ((int)oc.AtmStrike).ToString() : oc.AtmStrike.ToString("0.##"))
                                : "";
                            var expiryTag = (oc.ExpiryDate.HasValue
                                ? oc.ExpiryDate.Value.ToString("yyMMM", System.Globalization.CultureInfo.InvariantCulture)
                                : DateTime.UtcNow.ToString("yyMMM", System.Globalization.CultureInfo.InvariantCulture)).ToUpperInvariant();
                            var optSym = !string.IsNullOrEmpty(strikeStr) ? $"{q.Symbol}{expiryTag}{strikeStr}{optType}" : null;

                            var oiTag = FormatOiChgTag(oc, optType);
                            var targetSym = isBearish && !string.IsNullOrEmpty(optSym) && oc.OptionLtp is > 0 ? optSym : q.Symbol;
                            var targetExch = isBearish && !string.IsNullOrEmpty(optSym) && oc.OptionLtp is > 0 ? "NFO" : "NSE";
                            var entryPx = targetExch == "NFO" ? oc.OptionLtp!.Value : q.Price;
                            var finalSl = targetExch == "NFO" ? Math.Round(entryPx * 0.90m, 2) : slPrice;
                            var finalTgt = targetExch == "NFO" ? Math.Round(entryPx * 1.20m, 2) : tgtPrice;
                            var labelTag = isBearish ? "PUT (PE) • Bearish Momentum" : "CALL (CE) • AI STRONG BUY";

                            var (created, skipNote) = await TryCreateStrategyApprovalAsync(
                                db, approvals, scanner, activeAccount, monitorTodayStartUtc,
                                strategyTag: "STRONG_BUY",
                                enabled: activeAccount.Configuration?.EnableStrongBuyAutoOrders ?? true,
                                maxPerDay: activeAccount.Configuration?.StrongBuyMaxOrdersPerDay ?? 2,
                                underlyingSymbol: q.Symbol,
                                symbol: targetSym,
                                exchange: targetExch,
                                companyName: q.Symbol,
                                entryPrice: entryPx,
                                stopLoss: finalSl,
                                target: finalTgt,
                                reason: $"[{labelTag}] {targetSym} @ ₹{entryPx:F2} (Spot: {q.Symbol} ₹{q.Price:F2}, {q.ChangePercent:+0.00;-0.00}%, Δ {oc.Delta:F2}){oiTag}.",
                                durationSeconds: duration,
                                ct: stoppingToken);

                            if (tgBroadcast != null && _alertedToday.Add($"GRP:{sbKey}"))
                            {
                                await tgBroadcast.SendToGroupAsync(
                                    $"{modeBadge} <b>StrikeSutra AI Momentum [{optType}]</b>\n" +
                                    $"<b>{targetSym}</b> @ ₹{entryPx:F2} (Spot: {q.Symbol} ₹{q.Price:F2}, {q.ChangePercent:+0.00;-0.00}%)\n" +
                                    $"Ref SL: ₹{finalSl:F2} | Ref Target: ₹{finalTgt:F2} | ATM Δ: {oc.Delta:F2}{oiTag}" +
                                    (created ? "" : $"\n<i>{skipNote}</i>"),
                                    stoppingToken);
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error inside MarketMonitorHostedService");
            }
        }
    }

    private async Task PollHotWatchlistUntilNextScanAsync(TimeSpan totalWait, CancellationToken stoppingToken)
    {
        var deadlineUtc = DateTime.UtcNow.Add(totalWait);
        while (!stoppingToken.IsCancellationRequested)
        {
            var remaining = deadlineUtc - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;

            var sleep = remaining < TimeSpan.FromMilliseconds(2500) ? remaining : TimeSpan.FromMilliseconds(2500);
            await Task.Delay(sleep, stoppingToken);

            var istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, IstZone);
            var istDate = DateOnly.FromDateTime(istNow);
            var time = TimeOnly.FromDateTime(istNow);
            if (istNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
                || IsNseHoliday(istDate)
                || time < new TimeOnly(9, 15)
                || time > new TimeOnly(15, 20)
                || _hotWatchlist.Count == 0)
            {
                continue;
            }

            // Purge expired watch items
            var nowUtc = DateTime.UtcNow;
            foreach (var expKey in _hotWatchlist.Where(kv => kv.Value.ExpiresAtUtc <= nowUtc).Select(kv => kv.Key).ToList())
                _hotWatchlist.Remove(expKey);

            if (_hotWatchlist.Count == 0)
                continue;

            try
            {
                using var scope = serviceProvider.CreateScope();
                var scanner = scope.ServiceProvider.GetRequiredService<IIndiaDayTraderService>();
                var ltps = await scanner.GetUpstoxLtpsAsync(_hotWatchlist.Keys, stoppingToken);
                if (ltps.Count == 0)
                    continue;

                var triggered = new List<(HotWatchItem Item, decimal Ltp)>();
                foreach (var (sym, ltp) in ltps)
                {
                    if (!_hotWatchlist.TryGetValue(sym, out var item))
                        continue;
                    var isPut = string.Equals(item.OptionType, "PE", StringComparison.OrdinalIgnoreCase);
                    var inTriggerZone = isPut
                        ? (ltp <= item.TriggerPrice && ltp >= item.MaxChasePrice)
                        : (ltp >= item.TriggerPrice && ltp <= item.MaxChasePrice);
                    var overChased = isPut ? (ltp < item.MaxChasePrice) : (ltp > item.MaxChasePrice);

                    if (inTriggerZone)
                    {
                        var hits = item.ConfirmHits + 1;
                        if (hits >= 2)
                            triggered.Add((item with { ConfirmHits = hits }, ltp));
                        else
                            _hotWatchlist[sym] = item with { ConfirmHits = hits };
                    }
                    else if (overChased)
                    {
                        _hotWatchlist.Remove(sym); // already ran too far, drop chase
                    }
                    else if (item.ConfirmHits > 0)
                    {
                        _hotWatchlist[sym] = item with { ConfirmHits = 0 }; // fell back outside trigger
                    }
                }

                if (triggered.Count == 0)
                    continue;

                var regime = await scanner.GetNiftyRegimeAsync(stoppingToken);
                var db = scope.ServiceProvider.GetRequiredService<TradingDbContext>();
                var approvals = scope.ServiceProvider.GetRequiredService<ITradeApprovalService>();
                var tgBroadcast = scope.ServiceProvider.GetService<TradingPlatform.Application.Interfaces.Notifications.ITelegramAlertService>();

                var activeAccount = await db.TradingAccounts
                    .Include(a => a.Configuration)
                    .Include(a => a.BrokerConnection).ThenInclude(b => b.BrokerProvider)
                    .Where(a => a.IsActive && a.BrokerConnection.IsActive)
                    .OrderByDescending(a => a.TradingMode == TradingMode.Live)
                    .ThenByDescending(a => a.BrokerConnection.BrokerProvider != null && a.BrokerConnection.BrokerProvider.Code == BrokerCode.Zerodha)
                    .FirstOrDefaultAsync(stoppingToken);

                if (activeAccount == null || activeAccount.Configuration?.KillSwitchActive == true)
                    continue;

                var hwTimeWindowEnabled = activeAccount.Configuration?.IntradayTimeWindowEnabled ?? true;
                var hwInWindow = !hwTimeWindowEnabled
                    || (time >= new TimeOnly(9, 30) && time <= new TimeOnly(11, 15))
                    || (time >= new TimeOnly(13, 30) && time <= new TimeOnly(14, 0));
                if (!hwInWindow)
                    continue;

                var today = DateOnly.FromDateTime(istNow);
                var monitorTodayStartUtc = TimeZoneInfo.ConvertTimeToUtc(istNow.Date, IstZone);
                var duration = activeAccount.Configuration?.ApprovalDurationSeconds > 0
                    ? activeAccount.Configuration.ApprovalDurationSeconds
                    : 60;
                var slPct = activeAccount.Configuration?.IntradayStopLossPercent > 0
                    ? activeAccount.Configuration.IntradayStopLossPercent
                    : 1.5m;
                var tgtPct = activeAccount.Configuration?.IntradayTargetPercent > 0
                    ? activeAccount.Configuration.IntradayTargetPercent
                    : 3.0m;

                foreach (var (item, ltp) in triggered)
                {
                    var isPut = string.Equals(item.OptionType, "PE", StringComparison.OrdinalIgnoreCase);
                    if (isPut && regime.AllowIntradayLongs)
                        continue; // Regime flipped bullish, skip stale PE watch
                    if (!isPut && !regime.AllowIntradayLongs)
                        continue; // Regime flipped bearish, skip stale CE watch

                    _hotWatchlist.Remove(item.Symbol);
                    var key = $"{today:yyyyMMdd}:{item.StrategyTag}:{item.Symbol}";
                    if (_alertedToday.Contains(key))
                        continue;

                    var oc = await scanner.GetOptionChainGreeksAsync(item.Symbol, ltp, stoppingToken, item.OptionType);
                    if (oc.HasResistanceWall)
                    {
                        _alertedToday.Add(key);
                        var wallVal = isPut ? oc.PutOiWall : oc.CallOiWall;
                        logger.LogWarning("HotWatch skipped {Symbol} ({OptType}): heavy OI wall at ₹{Wall}", item.Symbol, item.OptionType, wallVal);
                        continue;
                    }
                    if (string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase) && !oc.BullishOiConfirmed)
                    {
                        logger.LogInformation("HotWatch deferred {Symbol} ({OptType}): live Option Chain OI not confirming", item.Symbol, item.OptionType);
                        continue;
                    }

                    _alertedToday.Add(key);
                    var slPrice = Math.Round(ltp * (1m - (slPct / 100m)), 2);
                    var rawTgt = Math.Round(ltp * (1m + (tgtPct / 100m)), 2);
                    var tgtPrice = oc.CallOiWall.HasValue && oc.CallOiWall.Value > ltp
                        ? Math.Min(rawTgt, oc.CallOiWall.Value)
                        : rawTgt;

                    var liveOptLtp = oc.OptionLtp is > 0 ? oc.OptionLtp.Value : item.OptionLtp;
                    var isLiveOc = (string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(oc.Source, "kite-live", StringComparison.OrdinalIgnoreCase))
                        && oc.AtmStrike > 0;
                    var strikeStr = isLiveOc
                        ? (oc.AtmStrike == Math.Floor(oc.AtmStrike) ? ((int)oc.AtmStrike).ToString() : oc.AtmStrike.ToString("0.##"))
                        : "";
                    var expiryTag = (oc.ExpiryDate.HasValue
                        ? oc.ExpiryDate.Value.ToString("yyMMM", System.Globalization.CultureInfo.InvariantCulture)
                        : DateTime.UtcNow.ToString("yyMMM", System.Globalization.CultureInfo.InvariantCulture)).ToUpperInvariant();
                    var matchedOptSym = !string.IsNullOrEmpty(strikeStr) ? $"{item.Symbol}{expiryTag}{strikeStr}{item.OptionType}" : item.OptionSymbol;

                    var modeToUse = isPut ? "Option" : (activeAccount.Configuration?.IntradayInstrumentMode ?? "Auto");
                    var optLotSize = await scanner.GetOptionLotSizeAsync(item.Symbol, stoppingToken);
                    var pick = SelectBestInstrument(
                        modeToUse,
                        time, activeAccount.Configuration?.IntradayMaxOrderValue ?? 40000m,
                        item.Symbol, ltp, slPrice, tgtPrice,
                        matchedOptSym, liveOptLtp, 0m, 0m, oc, optLotSize);
                    if (pick.Label == "SKIP")
                    {
                        logger.LogInformation("HotWatch skipped {Symbol} ({OptType}): {Reason}", item.Symbol, item.OptionType, pick.Why);
                        continue;
                    }

                    var oiTag = FormatOiChgTag(oc, item.OptionType);
                    var relevantWall = isPut ? oc.PutOiWall : oc.CallOiWall;
                    var wallTag = relevantWall.HasValue ? $" | {(isPut ? "Put Support" : "Call Wall")}: ₹{relevantWall.Value:N0}" : "";
                    var stratLabel = item.StrategyTag == "ORB5M" ? "5m ORB" : "21-EMA";
                    var labelTag = isPut ? $"PUT (PE) • {stratLabel} • Instant 2.5s Breakdown" : $"CALL (CE) • {stratLabel} • {pick.Label} • Instant 2.5s Bounce";
                    var modeBadge = isPut ? "🔴📉 PUT (PE)" : "🟢📈 CALL (CE)";

                    var (created, skipNote) = await TryCreateStrategyApprovalAsync(
                        db, approvals, scanner, activeAccount, monitorTodayStartUtc,
                        strategyTag: item.StrategyTag,
                        enabled: activeAccount.Configuration?.EnableEma21AutoOrders ?? true,
                        maxPerDay: activeAccount.Configuration?.Ema21MaxOrdersPerDay ?? 3,
                        underlyingSymbol: item.Symbol,
                        symbol: pick.TargetSymbol,
                        exchange: pick.Exchange,
                        companyName: item.Name,
                        entryPrice: pick.Entry,
                        stopLoss: pick.Sl,
                        target: pick.Tgt,
                        reason: $"[{labelTag}] {pick.TargetSymbol} @ ₹{pick.Entry:F2} (Spot: {item.Symbol} ₹{ltp:F2}, crossed ₹{item.TriggerPrice:F2}). {pick.Why}{oiTag}{wallTag}",
                        durationSeconds: duration,
                        ct: stoppingToken);

                    if (tgBroadcast != null && _alertedToday.Add($"GRP:{key}"))
                    {
                        await tgBroadcast.SendToGroupAsync(
                            $"⚡ {modeBadge} <b>Instant Trigger [{item.StrategyTag}]</b>\n" +
                            $"<b>{pick.TargetSymbol}</b> @ ₹{pick.Entry:F2} (Spot: {item.Symbol} ₹{ltp:F2}, crossed ₹{item.TriggerPrice:F2})\n" +
                            $"Ref SL: ₹{pick.Sl:F2} | Ref Target: ₹{pick.Tgt:F2}{oiTag}{wallTag}\n" +
                            $"<i>{pick.Why}</i>" +
                            (created ? "" : $"\n<i>{skipNote}</i>"),
                            stoppingToken);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "HotWatch 2.5s poll error");
            }
        }
    }

    private static bool IsNseHoliday(DateOnly d) =>
        // Official NSE Equity/Derivatives weekday holidays (2026+)
        (d.Month == 1 && (d.Day == 15 || d.Day == 26))
        || (d.Month == 3 && (d.Day == 3 || d.Day == 26 || d.Day == 31))
        || (d.Month == 4 && (d.Day == 3 || d.Day == 14))
        || (d.Month == 5 && (d.Day == 1 || d.Day == 28))
        || (d.Month == 6 && d.Day == 26)
        || (d.Month == 8 && d.Day == 15)
        || (d.Month == 9 && d.Day == 14)
        || (d.Month == 10 && (d.Day == 2 || d.Day == 20))
        || (d.Month == 11 && (d.Day == 10 || d.Day == 24))
        || (d.Month == 12 && d.Day == 25);

    private static string[] LoadFoUniverse(int limit)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "src", "india-day-trader-skill", "trader-in", "fo_list.txt"),
            Path.Combine(Directory.GetCurrentDirectory(), "src", "india-day-trader-skill", "trader-in", "fo_list.txt"),
            Path.Combine(Directory.GetCurrentDirectory(), "trader-in", "fo_list.txt"),
        };
        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            var syms = File.ReadAllLines(path)
                .Select(l => l.Trim().ToUpperInvariant())
                .Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('#'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .ToArray();
            if (syms.Length > 0) return syms;
        }
        return ["RELIANCE", "TCS", "INFY", "HDFCBANK", "ICICIBANK", "SBIN", "LT", "AXISBANK", "BEL", "HAL", "BAJFINANCE", "BAJAJFINSV", "MARUTI", "CIPLA", "DIVISLAB", "CDSL", "ANGELONE"];
    }

    private static TimeSpan GetDelayToNextScan(DateTime utcNow)
    {
        var istNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, IstZone);
        var time = TimeOnly.FromDateTime(istNow);
        if (istNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
            || time < new TimeOnly(9, 15)
            || time > new TimeOnly(15, 25))
        {
            return TimeSpan.FromMinutes(2);
        }

        // Align to exact 5-minute candle close + 5 seconds (e.g. 09:20:05, 09:25:05, 09:30:05...)
        var secondsInto5m = ((istNow.Minute % 5) * 60) + istNow.Second;
        var targetOffsetSec = 5; // 5 seconds after 5m bar closes so Yahoo/Upstox bar is finalized
        var waitSec = (300 - secondsInto5m) + targetOffsetSec;
        if (waitSec > 305) waitSec -= 300;
        if (waitSec < 10) waitSec += 300;
        return TimeSpan.FromSeconds(waitSec);
    }

    private static string FormatOiChgTag(OptionChainGreeksDto oc, string optionType = "CE")
    {
        var isLive = string.Equals(oc.Source, "nse-live", StringComparison.OrdinalIgnoreCase)
            || string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase)
            || string.Equals(oc.Source, "kite-live", StringComparison.OrdinalIgnoreCase);
        if (!isLive)
            return " | OI Chg: Live feed pending (Auth Upstox/Zerodha)";

        var ceL = oc.TotalCeChgOi / 100000m;
        var peL = oc.TotalPeChgOi / 100000m;
        var badge = oc.BullishOiConfirmed ? (string.Equals(optionType, "PE", StringComparison.OrdinalIgnoreCase) ? " ✅ PE Bearish OI" : " ✅ CE Bullish OI") : "";
        return $" | CE Chg: {ceL:+0.00;-0.00;0.00}L / PE Chg: {peL:+0.00;-0.00;0.00}L{badge}";
    }

    private static decimal? ParseOrbHigh(IReadOnlyList<string> setups)
    {
        foreach (var s in setups)
        {
            var idx = s.IndexOf('₹');
            if (idx >= 0 && decimal.TryParse(s[(idx + 1)..].Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var val))
                return val;
        }
        return null;
    }

    private static (string Label, string TargetSymbol, string Exchange, decimal Entry, decimal Sl, decimal Tgt, string Why) SelectBestInstrument(
        string mode,
        TimeOnly time,
        decimal maxOrderVal,
        string equitySymbol,
        decimal spotPrice,
        decimal eqSl,
        decimal eqTgt,
        string? optionSymbol,
        decimal optionLtp,
        decimal optionSl,
        decimal optionTgt,
        OptionChainGreeksDto oc,
        int optionLotSize = 1)
    {
        var hasOption = !string.IsNullOrWhiteSpace(optionSymbol) && optionLtp > 0;
        var normMode = (mode ?? "Auto").Trim();

        if (normMode.Equals("Equity", StringComparison.OrdinalIgnoreCase) || !hasOption)
            return ("EQUITY", equitySymbol, "NSE", spotPrice, eqSl, eqTgt, "Routed to Equity MIS.");

        // Always derive Option SL (-10%) & Target (+20%) from the matched live optionLtp
        var optSl = Math.Round(optionLtp * 0.90m, 2);
        var optTgt = Math.Round(optionLtp * 1.20m, 2);

        var isLiveOi = string.Equals(oc.Source, "nse-live", StringComparison.OrdinalIgnoreCase)
            || string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase)
            || string.Equals(oc.Source, "kite-live", StringComparison.OrdinalIgnoreCase);

        if (normMode.Equals("Option", StringComparison.OrdinalIgnoreCase))
        {
            if (isLiveOi && (!oc.OptionLiquid || oc.IvPercent > 40m))
            {
                var skipReason = !oc.OptionLiquid ? "Option illiquid / wide spread" : $"High IV ({oc.IvPercent:F1}%)";
                return ("SKIP", optionSymbol!, "NFO", optionLtp, optSl, optTgt, skipReason);
            }
            return ("OPTION", optionSymbol!, "NFO", optionLtp, optSl, optTgt, "Options Only mode selected.");
        }

        // Auto-Select Best: check OI/Chg-OI confirmation, liquidity/spread, IV, time, and lot-level budget
        var timeOk = time < new TimeOnly(14, 30);
        var ivOk = oc.IvPercent <= 40m;
        var oiOk = oc.BullishOiConfirmed || !isLiveOi;
        var spreadOk = oc.OptionLiquid || !isLiveOi;
        var lotCost = optionLtp * Math.Max(1, optionLotSize);
        var budgetOk = lotCost <= maxOrderVal;

        if (timeOk && ivOk && oiOk && spreadOk && budgetOk && oc.Delta >= 0.42m && oc.Delta <= 0.65m)
            return ("OPTION", optionSymbol!, "NFO", optionLtp, optSl, optTgt,
                $"Auto-selected Option (Δ {oc.Delta:F2}, IV {oc.IvPercent:F1}%{(oc.BullishOiConfirmed ? ", Bullish Chg-OI" : "")}).");

        var reason = !budgetOk ? "Option lot exceeds budget"
            : !ivOk ? $"High IV ({oc.IvPercent:F1}%)"
            : !timeOk ? "Late session (>14:30 IST)"
            : !spreadOk ? "Wide option spread / low OI"
            : "Mixed Chg-OI";
        return ("EQUITY", equitySymbol, "NSE", spotPrice, eqSl, eqTgt, $"Auto-selected Equity ({reason}).");
    }

    private async Task<(bool Created, string? SkipNote)> TryCreateStrategyApprovalAsync(
        TradingDbContext db,
        ITradeApprovalService approvals,
        IIndiaDayTraderService scanner,
        Domain.Entities.TradingAccount account,
        DateTime todayStartUtc,
        string strategyTag,
        bool enabled,
        int maxPerDay,
        string underlyingSymbol,
        string symbol,
        string exchange,
        string companyName,
        decimal entryPrice,
        decimal stopLoss,
        decimal target,
        string reason,
        int durationSeconds,
        CancellationToken ct)
    {
        if (!enabled)
            return (false, $"ℹ️ Alert Only — {strategyTag} auto-orders are disabled in Risk & Strategy.");

        // Never double-order the same underlying stock/option while an approval is Pending or Approved today
        var alreadyPendingOrActive = await db.PendingTradeApprovals.AnyAsync(
            p => p.TradingAccountId == account.Id
                 && p.TradingMode == account.TradingMode
                 && p.CreatedAtUtc >= todayStartUtc
                 && (p.Status == ApprovalStatus.Pending || p.Status == ApprovalStatus.Approved)
                 && (p.Symbol == underlyingSymbol || p.Symbol == symbol || p.Symbol.StartsWith(underlyingSymbol + "2")),
            ct);
        if (alreadyPendingOrActive)
            return (false, $"ℹ️ Alert Only — Active/existing order already exists for {underlyingSymbol} today.");

        var hasOpenPos = await db.Positions.AnyAsync(
            p => p.TradingAccountId == account.Id
                 && p.TradingMode == account.TradingMode
                 && p.IsOpen
                 && (p.Instrument.TradingSymbol == underlyingSymbol || p.Instrument.TradingSymbol == symbol),
            ct);
        if (hasOpenPos)
            return (false, $"ℹ️ Alert Only — Open position already exists for {underlyingSymbol}.");

        var todayCount = await db.PendingTradeApprovals.CountAsync(
            p => p.TradingAccountId == account.Id
                 && p.TradingMode == account.TradingMode
                 && p.StrategyTag == strategyTag
                 && p.CreatedAtUtc >= todayStartUtc
                 && p.Status != ApprovalStatus.Rejected,
            ct);

        if (todayCount >= maxPerDay)
            return (false, $"ℹ️ Alert Only — Daily {strategyTag} order limit ({todayCount}/{maxPerDay}) reached.");

        var isOption = string.Equals(exchange, "NFO", StringComparison.OrdinalIgnoreCase);
        var lotSize = isOption ? await scanner.GetOptionLotSizeAsync(underlyingSymbol, ct) : 1;
        if (lotSize < 1) lotSize = 1;

        var inst = await db.Instruments.FirstOrDefaultAsync(i => i.TradingSymbol == symbol, ct);
        if (inst == null)
        {
            inst = new Domain.Entities.Instrument
            {
                TradingSymbol = symbol,
                Exchange = exchange,
                CompanyName = companyName,
                LotSize = lotSize,
                TickSize = 0.05m
            };
            db.Instruments.Add(inst);
            await db.SaveChangesAsync(ct);
        }
        else if (isOption && lotSize > 1 && inst.LotSize <= 1)
        {
            inst.LotSize = lotSize;
            await db.SaveChangesAsync(ct);
        }

        // Risk-based dynamic quantity sizing (whole F&O lot multiples for NFO options)
        var maxOrderVal = account.Configuration?.IntradayMaxOrderValue > 0
            ? account.Configuration.IntradayMaxOrderValue
            : (account.Configuration?.MaxOrderValue > 0 ? account.Configuration.MaxOrderValue : 40000m);
        var capital = account.Configuration?.IntradayMaxCapitalAllocation > 0
            ? account.Configuration.IntradayMaxCapitalAllocation
            : 200000m;
        var riskPct = account.Configuration?.MaxRiskPerTradePercent > 0
            ? account.Configuration.MaxRiskPerTradePercent
            : 1.0m;
        var maxRiskAmt = capital * (riskPct / 100m);
        var riskPerShare = Math.Max(0.5m, Math.Abs(entryPrice - stopLoss));

        int qty;
        if (isOption && lotSize > 1)
        {
            var lotCost = entryPrice * lotSize;
            var riskPerLot = riskPerShare * lotSize;
            var lotsByValue = (int)Math.Floor(maxOrderVal / Math.Max(1m, lotCost));
            var lotsByRisk = (int)Math.Floor(maxRiskAmt / Math.Max(1m, riskPerLot));
            var lots = Math.Min(lotsByValue, lotsByRisk);
            if (lots < 1)
            {
                return (false, $"ℹ️ Alert Only — 1 lot of {symbol} (cost ₹{lotCost:N0}, risk ₹{riskPerLot:N0}) exceeds max order value (₹{maxOrderVal:N0}) or risk budget (₹{maxRiskAmt:N0}).");
            }
            qty = lots * lotSize;
        }
        else
        {
            var qtyByValue = (int)Math.Floor(maxOrderVal / Math.Max(1m, entryPrice));
            var qtyByRisk = (int)Math.Floor(maxRiskAmt / riskPerShare);
            qty = Math.Min(qtyByValue, qtyByRisk);
            if (qty < 1)
            {
                return (false, $"ℹ️ Alert Only — 1 share of {symbol} (₹{entryPrice:N0}) exceeds max order value (₹{maxOrderVal:N0}) or risk budget (₹{maxRiskAmt:N0}).");
            }
        }

        await approvals.CreateApprovalAsync(new CreateTradeApprovalRequest(
            TradingAccountId: account.Id,
            InstrumentId: inst.Id,
            TradingSignalId: null,
            Symbol: symbol,
            CompanyName: companyName,
            Side: "Buy",
            Quantity: qty,
            IndicativePrice: entryPrice,
            StopLoss: stopLoss,
            Target: target,
            RiskAmount: Math.Round(riskPerShare * qty, 2),
            Reason: reason,
            ApprovalDurationSeconds: durationSeconds,
            StrategyTag: strategyTag
        ), ct);

        logger.LogInformation("MarketMonitor raised {Duration}s {Tag} BUY approval for {Symbol} x {Qty}",
            durationSeconds, strategyTag, symbol, qty);
        return (true, null);
    }
}
