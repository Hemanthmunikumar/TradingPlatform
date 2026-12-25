using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradingPlatform.Application.Common;
using TradingPlatform.Application.Interfaces.AI;
using TradingPlatform.Domain.Enums;
using TradingPlatform.Infrastructure.Persistence;

namespace TradingPlatform.Infrastructure.AI;

public class IndiaDayTraderService(
    IConfiguration configuration,
    IMemoryCache memoryCache,
    ILogger<IndiaDayTraderService> logger,
    IServiceScopeFactory? scopeFactory = null,
    IHttpClientFactory? httpClientFactory = null) : IIndiaDayTraderService
{
    private readonly string _skillsDirectory = ResolveSkillsDirectory();

    private static string ResolveSkillsDirectory()
    {
        // Try common relative paths
        var current = AppContext.BaseDirectory;
        for (int i = 0; i < 5; i++)
        {
            var candidate = Path.Combine(current, "src", "india-day-trader-skill");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
            var candidateDirect = Path.Combine(current, "india-day-trader-skill");
            if (Directory.Exists(candidateDirect))
            {
                return candidateDirect;
            }
            var parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
        }

        // Fallback to absolute project path if available
        var defaultPath = @"E:\Projects\TradingPlatform\src\india-day-trader-skill";
        return Directory.Exists(defaultPath) ? defaultPath : Path.Combine(AppContext.BaseDirectory, "india-day-trader-skill");
    }

    private string[] LoadAllFoSymbols()
    {
        var foPath = Path.Combine(_skillsDirectory, "trader-in", "fo_list.txt");
        if (File.Exists(foPath))
        {
            var syms = File.ReadAllLines(foPath)
                .Select(l => l.Trim().ToUpperInvariant())
                .Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('#'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (syms.Length > 0) return syms;
        }
        return [];
    }

    private static async Task<List<T>> RunBatchedChunksAsync<T>(
        IReadOnlyList<string> symbols,
        int chunkSize,
        int maxConcurrency,
        Func<string, Task<IReadOnlyList<T>>> runner,
        CancellationToken ct)
    {
        var chunks = symbols.Chunk(chunkSize).Select(c => string.Join(",", c)).ToList();
        using var sem = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var tasks = chunks.Select(async chunk =>
        {
            await sem.WaitAsync(ct);
            try { return await runner(chunk); }
            finally { sem.Release(); }
        });
        var batches = await Task.WhenAll(tasks);
        return batches.SelectMany(b => b).ToList();
    }

    public async Task<PreMarketScanResponse> ScanPreMarket21EmaAsync(
        decimal minGain = 1.0m,
        decimal maxGain = 2.5m,
        long minVolume = 20000,
        string? symbols = null,
        CancellationToken ct = default,
        decimal minPrice = 0m,
        bool foOnly = false,
        bool allowMockFallback = true,
        string side = "BULLISH")
    {
        if (string.IsNullOrWhiteSpace(symbols))
        {
            var allSyms = LoadAllFoSymbols();
            if (allSyms.Length > 50)
            {
                var merged = await RunBatchedChunksAsync(
                    allSyms, 50, 3,
                    async chunk => (await ScanPreMarket21EmaAsync(minGain, maxGain, minVolume, chunk, ct, minPrice, foOnly, false, side)).Signals,
                    ct);
                merged = merged
                    .OrderByDescending(s => s.Status is "ACTIVE_BUY_AT_21EMA" or "ACTIVE_PE_AT_21EMA")
                    .ThenByDescending(s => s.NewsSentiment == "POSITIVE")
                    .ToList();
                return new PreMarketScanResponse(
                    "Pre-Market F&O 21-EMA Pullback Options & Equity",
                    minGain, maxGain, minVolume, allSyms.Length, merged.Count, merged,
                    Side: string.Equals(side, "BEARISH", StringComparison.OrdinalIgnoreCase) ? "BEARISH" : "BULLISH");
            }
        }

        var normSide = string.Equals(side, "BEARISH", StringComparison.OrdinalIgnoreCase) ? "BEARISH" : "BULLISH";
        var optType = normSide == "BEARISH" ? "PE" : "CE";
        var scriptPath = Path.Combine(_skillsDirectory, "india-scanner", "premarket_ema21.py");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var mockFlag = allowMockFallback ? "--mock-fallback" : "--no-mock-fallback";
        var args = $"\"{scriptPath}\" --min-gain {minGain.ToString(inv)} --max-gain {maxGain.ToString(inv)} --min-volume {minVolume} --min-price {minPrice.ToString(inv)} --side {normSide} --json {mockFlag}";
        if (foOnly)
        {
            args += " --fo-only";
        }
        if (!string.IsNullOrWhiteSpace(symbols))
        {
            args += $" --symbols \"{symbols}\"";
        }

        try
        {
            var (exitCode, stdout, stderr) = await RunPythonProcessAsync(args, ct);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                var doc = JsonDocument.Parse(stdout);
                var root = doc.RootElement;

                var signalsList = new List<PreMarket21EmaSignalDto>();
                if (root.TryGetProperty("signals", out var signalsArr) && signalsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in signalsArr.EnumerateArray())
                    {
                        signalsList.Add(new PreMarket21EmaSignalDto(
                            s.GetProperty("symbol").GetString() ?? "",
                            s.GetProperty("name").GetString() ?? "",
                            s.GetProperty("spotPrice").GetDecimal(),
                            s.GetProperty("prevClose").GetDecimal(),
                            s.GetProperty("gainPercent").GetDecimal(),
                            s.GetProperty("volume").GetInt64(),
                            s.GetProperty("ema21").GetDecimal(),
                            s.GetProperty("distanceToEmaPercent").GetDecimal(),
                            s.GetProperty("status").GetString() ?? "MONITORING_PULLBACK",
                            s.GetProperty("suggestedAtmOption").GetString() ?? "",
                            s.GetProperty("stopLoss").GetDecimal(),
                            s.GetProperty("targetPrice").GetDecimal(),
                            s.GetProperty("strategy").GetString() ?? "Pre-Market F&O 21-EMA Pullback",
                            s.GetProperty("timeframe").GetString() ?? "5m / Pre-market",
                            s.TryGetProperty("timestamp", out var ts) ? ts.GetDateTime() : DateTime.UtcNow,
                            s.TryGetProperty("optionSymbol", out var optSym) ? optSym.GetString() ?? "" : "",
                            s.TryGetProperty("optionLtp", out var optLtp) ? optLtp.GetDecimal() : 0m,
                            s.TryGetProperty("optionEma21", out var optEma) ? optEma.GetDecimal() : 0m,
                            s.TryGetProperty("optionStopLoss", out var optSl) ? optSl.GetDecimal() : 0m,
                            s.TryGetProperty("optionTarget", out var optTgt) ? optTgt.GetDecimal() : 0m,
                            !s.TryGetProperty("uptrendConfirmed", out var up) || up.GetBoolean(),
                            s.TryGetProperty("newsSentiment", out var ns) ? ns.GetString() ?? "NEUTRAL" : "NEUTRAL",
                            s.TryGetProperty("newsHeadline", out var nh) ? nh.GetString() ?? "" : "",
                            s.TryGetProperty("totalCeChgOi", out var tce) && tce.TryGetInt64(out var tceVal) ? tceVal : 0,
                            s.TryGetProperty("totalPeChgOi", out var tpe) && tpe.TryGetInt64(out var tpeVal) ? tpeVal : 0,
                            GetNullableDecimal(s, "callOiWall"),
                            s.TryGetProperty("bullishOiConfirmed", out var boi) && boi.GetBoolean(),
                            s.TryGetProperty("oiSource", out var ois) ? ois.GetString() ?? "black-scholes-fallback" : "black-scholes-fallback"
                        ));
                    }
                }

                // Enrich with Upstox / Kite NFO live OI / Option LTP when NSE direct chain is blocked
                for (int i = 0; i < signalsList.Count; i++)
                {
                    var sig = signalsList[i];
                    if (!string.Equals(sig.OiSource, "nse-live", StringComparison.OrdinalIgnoreCase))
                    {
                        var oc = await GetOptionChainGreeksAsync(sig.Symbol, sig.SpotPrice, ct, optType);
                        if (string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(oc.Source, "kite-live", StringComparison.OrdinalIgnoreCase))
                        {
                            var optLtp = oc.OptionLtp ?? sig.OptionLtp;
                            var strikeStr = oc.AtmStrike > 0
                                ? (oc.AtmStrike == Math.Floor(oc.AtmStrike) ? ((int)oc.AtmStrike).ToString() : oc.AtmStrike.ToString("0.##"))
                                : "";
                            var expiryTag = (oc.ExpiryDate.HasValue
                                ? oc.ExpiryDate.Value.ToString("yyMMM", System.Globalization.CultureInfo.InvariantCulture)
                                : DateTime.UtcNow.ToString("yyMMM", System.Globalization.CultureInfo.InvariantCulture)).ToUpperInvariant();
                            var matchedOptSym = !string.IsNullOrEmpty(strikeStr) ? $"{sig.Symbol}{expiryTag}{strikeStr}{optType}" : sig.OptionSymbol;
                            var matchedLabel = !string.IsNullOrEmpty(strikeStr) ? $"{strikeStr} {optType} (Δ {oc.Delta:F2})" : sig.SuggestedAtmOption;

                            signalsList[i] = sig with
                            {
                                OptionSymbol = matchedOptSym,
                                SuggestedAtmOption = matchedLabel,
                                OptionLtp = optLtp,
                                OptionStopLoss = optLtp > 0 ? Math.Round(optLtp * 0.90m, 2) : sig.OptionStopLoss,
                                OptionTarget = optLtp > 0 ? Math.Round(optLtp * 1.20m, 2) : sig.OptionTarget,
                                TotalCeChgOi = oc.TotalCeChgOi,
                                TotalPeChgOi = oc.TotalPeChgOi,
                                CallOiWall = oc.CallOiWall,
                                BullishOiConfirmed = oc.BullishOiConfirmed,
                                OiSource = oc.Source
                            };
                        }
                    }
                }

                return new PreMarketScanResponse(
                    root.GetProperty("strategy").GetString() ?? "Pre-Market 21-EMA Pullback",
                    minGain,
                    maxGain,
                    minVolume,
                    root.TryGetProperty("totalScanned", out var tot) ? tot.GetInt32() : signalsList.Count,
                    signalsList.Count,
                    signalsList,
                    Side: normSide
                );
            }
            else
            {
                logger.LogWarning("Pre-market 21 EMA scanner exited with code {Code}: {Err}", exitCode, stderr);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed running Pre-Market 21 EMA scanner script.");
        }

        if (!allowMockFallback)
        {
            return new PreMarketScanResponse(
                "Pre-Market 21-EMA Pullback Options & Equity",
                minGain,
                maxGain,
                minVolume,
                0,
                0,
                []);
        }

        // Resilient fallback signal if script cannot be executed (Paper/Mock only)
        return new PreMarketScanResponse(
            "Pre-Market 21-EMA Pullback Options & Equity",
            minGain,
            maxGain,
            minVolume,
            2,
            1,
            [
                new PreMarket21EmaSignalDto(
                    "TATAMOTORS",
                    "Tata Motors Ltd",
                    998.15m,
                    980.00m,
                    1.85m,
                    450000,
                    996.10m,
                    0.20m,
                    "ACTIVE_BUY_AT_21EMA",
                    "1000 CE",
                    971.20m,
                    1097.97m,
                    "Pre-Market F&O 1-2.5% Uptrend + 21 EMA Pullback",
                    "5m / Pre-market",
                    DateTime.UtcNow,
                    "TATAMOTORS26NOV1000CE",
                    27.95m,
                    27.89m,
                    27.19m,
                    30.75m,
                    true,
                    "POSITIVE",
                    "Strong EV & commercial vehicle volume growth supports uptrend"
                )
            ]
        );
    }

    public async Task<IReadOnlyList<IndiaOrbHitDto>> ScanOrbBreakoutsAsync(
        string? symbols = null,
        int minPrice = 20,
        long minTurnover = 50000000,
        CancellationToken ct = default,
        string side = "BULLISH")
    {
        if (string.IsNullOrWhiteSpace(symbols))
        {
            var allSyms = LoadAllFoSymbols();
            if (allSyms.Length > 50)
            {
                var merged = await RunBatchedChunksAsync(
                    allSyms, 50, 3,
                    chunk => ScanOrbBreakoutsAsync(chunk, minPrice, minTurnover, ct, side),
                    ct);
                return merged.OrderByDescending(h => h.Rsi).ToList();
            }
        }

        var normSide = string.Equals(side, "BEARISH", StringComparison.OrdinalIgnoreCase) ? "BEARISH" : "BULLISH";
        var optType = normSide == "BEARISH" ? "PE" : "CE";
        var scriptPath = Path.Combine(_skillsDirectory, "india-scanner", "orb_15m.py");
        var args = $"\"{scriptPath}\" --min-price {minPrice} --min-turnover {minTurnover} --range-minutes 5 --side {normSide} --json";
        if (!string.IsNullOrWhiteSpace(symbols))
        {
            args += $" --symbols \"{symbols}\"";
        }

        var hits = new List<IndiaOrbHitDto>();
        try
        {
            var (exitCode, stdout, stderr) = await RunPythonProcessAsync(args, ct, 25);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.TryGetProperty("hits", out var hitsArr) && hitsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var h in hitsArr.EnumerateArray())
                    {
                        var setups = new List<string>();
                        if (h.TryGetProperty("setups", out var sArr))
                        {
                            foreach (var s in sArr.EnumerateArray()) setups.Add(s.GetString() ?? "");
                        }

                        hits.Add(new IndiaOrbHitDto(
                            h.GetProperty("symbol").GetString() ?? "",
                            h.TryGetProperty("exchange", out var ex) ? ex.GetString() ?? "NSE" : "NSE",
                            setups,
                            h.GetProperty("price").GetDecimal(),
                            h.TryGetProperty("prev_close", out var pc) && pc.ValueKind != JsonValueKind.Null ? pc.GetDecimal() : h.GetProperty("price").GetDecimal(),
                            h.TryGetProperty("rsi", out var rsi) && rsi.ValueKind != JsonValueKind.Null ? rsi.GetDecimal() : 50.0m,
                            h.TryGetProperty("volume", out var vol) && vol.ValueKind != JsonValueKind.Null ? vol.GetInt64() : 100000,
                            h.TryGetProperty("near_upper_circuit", out var nuc) && nuc.GetBoolean(),
                            h.TryGetProperty("square_off", out var sq) ? sq.GetString() ?? "15:12" : "15:12",
                            h.TryGetProperty("session_close", out var sc) ? sc.GetString() ?? "15:15" : "15:15",
                            h.TryGetProperty("timestamp", out var ts) ? ts.GetDateTime() : null,
                            h.TryGetProperty("suggested_atm_option", out var atmOpt) ? atmOpt.GetString() : null,
                            h.TryGetProperty("option_symbol", out var optSym) ? optSym.GetString() : null,
                            GetNullableDecimal(h, "option_ltp"),
                            GetNullableDecimal(h, "option_sl"),
                            GetNullableDecimal(h, "option_target"),
                            h.TryGetProperty("total_ce_chg_oi", out var tce) && tce.TryGetInt64(out var tceVal) ? tceVal : 0,
                            h.TryGetProperty("total_pe_chg_oi", out var tpe) && tpe.TryGetInt64(out var tpeVal) ? tpeVal : 0,
                            GetNullableDecimal(h, "call_oi_wall"),
                            h.TryGetProperty("bullish_oi_confirmed", out var boi) && boi.GetBoolean(),
                            h.TryGetProperty("oi_source", out var ois) ? ois.GetString() ?? "black-scholes-fallback" : "black-scholes-fallback"
                        ));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed scanning ORB breakouts.");
        }

        for (int i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            if (!string.Equals(hit.OiSource, "nse-live", StringComparison.OrdinalIgnoreCase))
            {
                var oc = await GetOptionChainGreeksAsync(hit.Symbol, hit.Price, ct, optType);
                if (string.Equals(oc.Source, "upstox-live", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(oc.Source, "kite-live", StringComparison.OrdinalIgnoreCase))
                {
                    var optLtp = oc.OptionLtp ?? hit.OptionLtp ?? 0m;
                    var strikeStr = oc.AtmStrike > 0
                        ? (oc.AtmStrike == Math.Floor(oc.AtmStrike) ? ((int)oc.AtmStrike).ToString() : oc.AtmStrike.ToString("0.##"))
                        : "";
                    var expiryTag = (oc.ExpiryDate.HasValue
                        ? oc.ExpiryDate.Value.ToString("yyMMM", System.Globalization.CultureInfo.InvariantCulture)
                        : DateTime.UtcNow.ToString("yyMMM", System.Globalization.CultureInfo.InvariantCulture)).ToUpperInvariant();
                    var matchedOptSym = !string.IsNullOrEmpty(strikeStr) ? $"{hit.Symbol}{expiryTag}{strikeStr}{optType}" : hit.OptionSymbol;
                    var matchedLabel = !string.IsNullOrEmpty(strikeStr) ? $"{strikeStr} {optType} (Δ {oc.Delta:F2})" : hit.SuggestedAtmOption;

                    hits[i] = hit with
                    {
                        OptionSymbol = matchedOptSym,
                        SuggestedAtmOption = matchedLabel,
                        OptionLtp = optLtp > 0 ? optLtp : hit.OptionLtp,
                        OptionStopLoss = optLtp > 0 ? Math.Round(optLtp * 0.90m, 2) : hit.OptionStopLoss,
                        OptionTarget = optLtp > 0 ? Math.Round(optLtp * 1.20m, 2) : hit.OptionTarget,
                        TotalCeChgOi = oc.TotalCeChgOi,
                        TotalPeChgOi = oc.TotalPeChgOi,
                        CallOiWall = oc.CallOiWall,
                        BullishOiConfirmed = oc.BullishOiConfirmed,
                        OiSource = oc.Source
                    };
                }
            }
        }

        return hits;
    }

    public async Task<IReadOnlyList<IndiaInsiderDealDto>> GetInsiderDealsAsync(
        int limit = 20,
        string? symbol = null,
        CancellationToken ct = default)
    {
        var scriptPath = Path.Combine(_skillsDirectory, "india-insiders", "insiders.py");
        var args = $"\"{scriptPath}\" deals --limit {limit} --json";
        if (!string.IsNullOrWhiteSpace(symbol))
        {
            args += $" --symbol \"{symbol}\"";
        }

        var results = new List<IndiaInsiderDealDto>();
        try
        {
            var (exitCode, stdout, stderr) = await RunPythonProcessAsync(args, ct);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.TryGetProperty("deals", out var dealsArr) && dealsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var d in dealsArr.EnumerateArray())
                    {
                        results.Add(new IndiaInsiderDealDto(
                            d.GetProperty("id").GetString() ?? Guid.NewGuid().ToString(),
                            d.GetProperty("kind").GetString() ?? "bulk",
                            d.GetProperty("date").GetString() ?? DateTime.UtcNow.ToString("yyyy-MM-dd"),
                            d.GetProperty("symbol").GetString() ?? "",
                            d.GetProperty("security").GetString() ?? "",
                            d.GetProperty("client").GetString() ?? "",
                            d.GetProperty("side").GetString() ?? "BUY",
                            d.GetProperty("action").GetString() ?? "buy",
                            d.GetProperty("shares").GetInt64(),
                            d.GetProperty("price").GetDecimal(),
                            d.GetProperty("value_inr").GetDecimal(),
                            d.TryGetProperty("same_day_both_sides", out var sd) && sd.GetBoolean()
                        ));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed fetching insider deals.");
        }

        return results;
    }

    public async Task<IndiaNewsResponse> GetStockNewsAsync(
        string symbol,
        int hours = 48,
        CancellationToken ct = default)
    {
        var cleanSymbol = SanitizeSymbol(symbol);
        var scriptPath = Path.Combine(_skillsDirectory, "india-news", "news.py");
        var args = $"\"{scriptPath}\" --symbols {cleanSymbol} --hours {Math.Clamp(hours, 1, 168)} --rss --dry-run --json";

        var items = new List<IndiaNewsItemDto>();
        decimal? price = null;
        decimal? pct = null;
        var redFlags = new List<string>();

        try
        {
            var (exitCode, stdout, _) = await RunPythonProcessAsync(args, ct, 20);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                using var doc = JsonDocument.Parse(stdout);
                var root = doc.RootElement;

                if (root.TryGetProperty("moves", out var moves) && moves.ValueKind == JsonValueKind.Array && moves.GetArrayLength() > 0)
                {
                    var m = moves[0];
                    if (m.TryGetProperty("price", out var p) && p.ValueKind == JsonValueKind.Number) price = p.GetDecimal();
                    if (m.TryGetProperty("pct", out var c) && c.ValueKind == JsonValueKind.Number) pct = c.GetDecimal();
                }

                if (root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in arr.EnumerateArray().Take(15))
                    {
                        var title = it.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                        var tags = new List<string>();
                        if (it.TryGetProperty("tags", out var tagArr) && tagArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var tg in tagArr.EnumerateArray())
                            {
                                var val = tg.GetString();
                                if (!string.IsNullOrWhiteSpace(val)) tags.Add(val);
                            }
                        }

                        var isRedFlag = IsNewsRedFlag(title, tags);
                        if (isRedFlag && !string.IsNullOrWhiteSpace(title))
                            redFlags.Add(title);

                        items.Add(new IndiaNewsItemDto(
                            it.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "",
                            it.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "",
                            cleanSymbol,
                            title,
                            it.TryGetProperty("publisher", out var pub) ? pub.GetString() ?? "" : "",
                            it.TryGetProperty("link", out var lnk) ? lnk.GetString() ?? "" : "",
                            it.TryGetProperty("time_ist", out var ti) ? ti.GetString() ?? "" : "",
                            tags,
                            isRedFlag
                        ));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "india-news check failed for {Symbol}", cleanSymbol);
        }

        return new IndiaNewsResponse(
            cleanSymbol,
            price,
            pct,
            redFlags.Count > 0,
            redFlags.FirstOrDefault() ?? "",
            items
        );
    }

    public async Task<IndiaAnalystResultDto> GetQuarterlyResultsAsync(
        string symbol,
        int quarters = 2,
        CancellationToken ct = default)
    {
        var cleanSymbol = SanitizeSymbol(symbol);
        var scriptPath = Path.Combine(_skillsDirectory, "india-analyst", "results.py");
        var args = $"\"{scriptPath}\" {cleanSymbol} --quarters {Math.Clamp(quarters, 1, 4)} --json";

        var changes = new List<string>();
        var qList = new List<IndiaQuarterlyResultDto>();
        var nextNote = "";
        var imminent = false;

        try
        {
            var (exitCode, stdout, _) = await RunPythonProcessAsync(args, ct, 25);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                using var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                {
                    var item = doc.RootElement[0];
                    if (item.TryGetProperty("changes", out var chArr) && chArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var c in chArr.EnumerateArray())
                        {
                            var line = c.GetString();
                            if (!string.IsNullOrWhiteSpace(line)) changes.Add(line);
                        }
                    }

                    if (item.TryGetProperty("notes", out var nArr) && nArr.ValueKind == JsonValueKind.Array)
                    {
                        var notes = nArr.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
                        nextNote = string.Join(" | ", notes);
                        imminent = notes.Any(n => n.Contains("board meeting", StringComparison.OrdinalIgnoreCase)
                                               || n.Contains("this week", StringComparison.OrdinalIgnoreCase)
                                               || n.Contains("today", StringComparison.OrdinalIgnoreCase));
                    }

                    if (item.TryGetProperty("results", out var resObj) &&
                        resObj.TryGetProperty("quarters", out var qArr) &&
                        qArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var q in qArr.EnumerateArray())
                        {
                            decimal? rev = GetNullableDecimal(q, "revenue");
                            decimal? np = GetNullableDecimal(q, "net_profit");
                            qList.Add(new IndiaQuarterlyResultDto(
                                q.TryGetProperty("fiscal", out var f) ? f.GetString() ?? "" : "",
                                q.TryGetProperty("end", out var e) ? e.GetString() ?? "" : "",
                                rev.HasValue ? Math.Round(rev.Value / 10_000_000m, 2) : null,
                                np.HasValue ? Math.Round(np.Value / 10_000_000m, 2) : null,
                                GetNullableDecimal(q, "revenue_yoy"),
                                GetNullableDecimal(q, "net_profit_yoy"),
                                GetNullableDecimal(q, "ebitda_margin"),
                                GetNullableDecimal(q, "net_margin"),
                                GetNullableDecimal(q, "eps_diluted")
                            ));
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "india-analyst results check failed for {Symbol}", cleanSymbol);
        }

        return new IndiaAnalystResultDto(cleanSymbol, nextNote, imminent, changes, qList);
    }

    public async Task<IndiaEntryCheckDto> CheckEntryConfirmationAsync(
        string symbol,
        decimal? level = null,
        decimal minVolumeX = 1.2m,
        CancellationToken ct = default)
    {
        var cleanSymbol = SanitizeSymbol(symbol);
        var scriptPath = Path.Combine(_skillsDirectory, "india-entry", "entry.py");
        var args = level.HasValue && level.Value > 0
            ? $"\"{scriptPath}\" check {cleanSymbol} --setup level --level {level.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)} --min-volume-x {minVolumeX.ToString(System.Globalization.CultureInfo.InvariantCulture)} --json"
            : $"\"{scriptPath}\" check {cleanSymbol} --min-volume-x {minVolumeX.ToString(System.Globalization.CultureInfo.InvariantCulture)} --json";

        try
        {
            var (exitCode, stdout, _) = await RunPythonProcessAsync(args, ct, 15);
            if (!string.IsNullOrWhiteSpace(stdout))
            {
                using var doc = JsonDocument.Parse(stdout);
                var r = doc.RootElement;
                decimal? lastClose = null;
                decimal? volRatio = null;
                if (r.TryGetProperty("last", out var lastObj) && lastObj.ValueKind == JsonValueKind.Object)
                {
                    lastClose = GetNullableDecimal(lastObj, "close");
                    volRatio = GetNullableDecimal(lastObj, "volume_x");
                }

                return new IndiaEntryCheckDto(
                    cleanSymbol,
                    r.TryGetProperty("status", out var st) ? st.GetString() ?? "no-data" : "no-data",
                    r.TryGetProperty("phase", out var ph) ? ph.GetString() ?? "" : "",
                    r.TryGetProperty("reason", out var rs) ? rs.GetString() ?? "" : "",
                    GetNullableDecimal(r, "level") ?? level,
                    lastClose,
                    volRatio,
                    r.TryGetProperty("square_off", out var sq) ? sq.GetString() ?? "15:12" : "15:12",
                    r.TryGetProperty("session_close", out var sc) ? sc.GetString() ?? "15:15" : "15:15"
                );
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "india-entry check failed for {Symbol}", cleanSymbol);
        }

        return new IndiaEntryCheckDto(cleanSymbol, "no-data", "unknown", "Entry check unavailable", level, null, null, "15:12", "15:15");
    }

    public async Task<IndiaTimeMachineDto> RunTimeMachineAsync(
        string symbol,
        decimal entry,
        decimal stop,
        decimal target,
        string? entryTime = null,
        CancellationToken ct = default)
    {
        var cleanSymbol = SanitizeSymbol(symbol);
        var istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "India Standard Time" : "Asia/Kolkata"));
        var tradeDate = istNow.DayOfWeek switch
        {
            DayOfWeek.Saturday => istNow.AddDays(-1).ToString("yyyy-MM-dd"),
            DayOfWeek.Sunday => istNow.AddDays(-2).ToString("yyyy-MM-dd"),
            _ => istNow.Hour < 9 || (istNow.Hour == 9 && istNow.Minute < 30)
                ? (istNow.DayOfWeek == DayOfWeek.Monday ? istNow.AddDays(-3) : istNow.AddDays(-1)).ToString("yyyy-MM-dd")
                : istNow.ToString("yyyy-MM-dd")
        };
        var effectiveTime = string.IsNullOrWhiteSpace(entryTime) ? "09:30" : entryTime.Trim();
        var scriptPath = Path.Combine(_skillsDirectory, "india-timemachine", "timemachine.py");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var args = $"\"{scriptPath}\" run --symbol {cleanSymbol} --date {tradeDate} --entry {entry.ToString(inv)} --stop {stop.ToString(inv)} --target {target.ToString(inv)} --entry-time {effectiveTime} --json";

        try
        {
            var (exitCode, stdout, _) = await RunPythonProcessAsync(args, ct, 25);
            if (!string.IsNullOrWhiteSpace(stdout))
            {
                using var doc = JsonDocument.Parse(stdout);
                var r = doc.RootElement;
                if (r.TryGetProperty("mc", out var mc) && mc.ValueKind == JsonValueKind.Object)
                {
                    return new IndiaTimeMachineDto(
                        cleanSymbol,
                        tradeDate,
                        entry,
                        stop,
                        target,
                        mc.TryGetProperty("replays", out var rep) ? rep.GetInt32() : 10000,
                        Math.Round((GetNullableDecimal(mc, "p_target") ?? 0m) * 100m, 1),
                        Math.Round((GetNullableDecimal(mc, "p_stop") ?? 0m) * 100m, 1),
                        Math.Round((GetNullableDecimal(mc, "p_neither") ?? 0m) * 100m, 1),
                        Math.Round((GetNullableDecimal(mc, "p_green") ?? 0m) * 100m, 1),
                        GetNullableDecimal(mc, "avg_R") ?? 0m,
                        GetNullableDecimal(mc, "avg_R_net") ?? 0m,
                        GetNullableDecimal(mc, "charges_round_trip") ?? 0m,
                        r.TryGetProperty("verdict", out var vd) ? vd.GetString() ?? "" : ""
                    );
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "india-timemachine replay failed for {Symbol}", cleanSymbol);
        }

        return new IndiaTimeMachineDto(cleanSymbol, tradeDate, entry, stop, target, 0, 0, 0, 0, 0, 0, 0, 0, "Replay unavailable for this setup.");
    }

    public async Task<NiftyRegimeDto> GetNiftyRegimeAsync(CancellationToken ct = default)
    {
        const string cacheKey = "skills:nifty-regime";
        if (memoryCache.TryGetValue(cacheKey, out NiftyRegimeDto? cached) && cached != null)
            return cached;

        var scriptPath = Path.Combine(_skillsDirectory, "india-scanner", "nifty_regime.py");
        var args = $"\"{scriptPath}\" --json";
        try
        {
            var (exitCode, stdout, _) = await RunPythonProcessAsync(args, ct, 15);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                using var doc = JsonDocument.Parse(stdout);
                var r = doc.RootElement;
                var dto = new NiftyRegimeDto(
                    r.TryGetProperty("symbol", out var s) ? s.GetString() ?? "NIFTY 50" : "NIFTY 50",
                    GetNullableDecimal(r, "price") ?? 0m,
                    GetNullableDecimal(r, "prevClose") ?? 0m,
                    GetNullableDecimal(r, "changePercent") ?? 0m,
                    GetNullableDecimal(r, "ema21") ?? 0m,
                    r.TryGetProperty("regime", out var reg) ? reg.GetString() ?? "NEUTRAL" : "NEUTRAL",
                    !r.TryGetProperty("allowIntradayLongs", out var allow) || allow.GetBoolean(),
                    r.TryGetProperty("summary", out var sum) ? sum.GetString() ?? "" : "",
                    r.TryGetProperty("timestamp", out var ts) ? ts.GetDateTime() : DateTime.UtcNow
                );
                memoryCache.Set(cacheKey, dto, TimeSpan.FromSeconds(30));
                return dto;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "nifty_regime.py check failed");
        }

        return new NiftyRegimeDto("NIFTY 50", 0m, 0m, 0m, 0m, "NEUTRAL", true, "NIFTY regime unavailable; defaulting to Neutral.", DateTime.UtcNow);
    }

    public async Task<OptionChainGreeksDto> GetOptionChainGreeksAsync(
        string symbol,
        decimal spotPrice = 0m,
        CancellationToken ct = default,
        string optionType = "CE")
    {
        var normOptType = string.Equals(optionType, "PE", StringComparison.OrdinalIgnoreCase) ? "PE" : "CE";
        var cleanSymbol = SanitizeSymbol(symbol);
        var cacheKey = $"skills:oc:{cleanSymbol}:{normOptType}";
        if (memoryCache.TryGetValue(cacheKey, out OptionChainGreeksDto? cached) && cached != null)
            return cached;

        var scriptPath = Path.Combine(_skillsDirectory, "india-scanner", "option_chain.py");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var args = spotPrice > 0
            ? $"\"{scriptPath}\" {cleanSymbol} --spot {spotPrice.ToString(inv)} --json"
            : $"\"{scriptPath}\" {cleanSymbol} --json";

        try
        {
            var (exitCode, stdout, _) = await RunPythonProcessAsync(args, ct, 15);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                using var doc = JsonDocument.Parse(stdout);
                var r = doc.RootElement;
                var dto = new OptionChainGreeksDto(
                    cleanSymbol,
                    GetNullableDecimal(r, "spotPrice") ?? spotPrice,
                    GetNullableDecimal(r, "atmStrike") ?? spotPrice,
                    GetNullableDecimal(r, "pcr"),
                    GetNullableDecimal(r, "callOiWall"),
                    GetNullableDecimal(r, "putOiWall"),
                    GetNullableDecimal(r, "maxPain"),
                    GetNullableDecimal(r, "ivPercent") ?? 25m,
                    GetNullableDecimal(r, "delta") ?? 0.5m,
                    GetNullableDecimal(r, "thetaPerDay") ?? 0m,
                    GetNullableDecimal(r, "vega") ?? 0m,
                    r.TryGetProperty("hasResistanceWall", out var hw) && hw.GetBoolean(),
                    r.TryGetProperty("source", out var src) ? src.GetString() ?? "black-scholes-fallback" : "black-scholes-fallback",
                    r.TryGetProperty("timestamp", out var ts) ? ts.GetDateTime() : DateTime.UtcNow,
                    r.TryGetProperty("totalCeChgOi", out var tce) && tce.TryGetInt64(out var tceVal) ? tceVal : 0,
                    r.TryGetProperty("totalPeChgOi", out var tpe) && tpe.TryGetInt64(out var tpeVal) ? tpeVal : 0,
                    GetNullableDecimal(r, "chgOiPcr"),
                    r.TryGetProperty("atmCeOi", out var ace) && ace.TryGetInt64(out var aceVal) ? aceVal : 0,
                    GetNullableDecimal(r, "atmCeSpreadPct"),
                    GetNullableDecimal(r, "optionLtp"),
                    r.TryGetProperty("bullishOiConfirmed", out var boi) && boi.GetBoolean(),
                    r.TryGetProperty("optionLiquid", out var olq) && olq.GetBoolean()
                );

                if (!string.Equals(dto.Source, "nse-live", StringComparison.OrdinalIgnoreCase))
                {
                    var liveDto = await TryFetchUpstoxOptionChainAsync(cleanSymbol, dto.SpotPrice > 0 ? dto.SpotPrice : spotPrice, dto, ct, normOptType)
                                  ?? await TryFetchKiteOptionChainAsync(cleanSymbol, dto.SpotPrice > 0 ? dto.SpotPrice : spotPrice, dto, ct);
                    if (liveDto != null) dto = liveDto;
                }

                memoryCache.Set(cacheKey, dto, TimeSpan.FromSeconds(30));
                return dto;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "option_chain.py check failed for {Symbol}", cleanSymbol);
        }

        var fallback = new OptionChainGreeksDto(cleanSymbol, spotPrice, spotPrice, null, null, null, null, 25m, 0.5m, 0m, 0m, false, "unavailable", DateTime.UtcNow);
        return await TryFetchUpstoxOptionChainAsync(cleanSymbol, spotPrice, fallback, ct, normOptType)
               ?? await TryFetchKiteOptionChainAsync(cleanSymbol, spotPrice, fallback, ct)
               ?? fallback;
    }

    public async Task<IReadOnlyDictionary<string, LiveMarketQuoteDto>> GetLiveQuotesAsync(
        IEnumerable<string> symbols,
        CancellationToken ct = default)
    {
        var cleanList = symbols.Select(SanitizeSymbol).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToList();
        var dict = new Dictionary<string, LiveMarketQuoteDto>(StringComparer.OrdinalIgnoreCase);
        if (cleanList.Count == 0) return dict;

        var cacheKey = $"skills:liveq:{string.Join(",", cleanList)}";
        if (memoryCache.TryGetValue(cacheKey, out IReadOnlyDictionary<string, LiveMarketQuoteDto>? cached) && cached != null)
            return cached;

        if (cleanList.Count > 50)
        {
            var mergedQuotes = await RunBatchedChunksAsync<LiveMarketQuoteDto>(
                cleanList, 50, 3,
                async chunk => (await GetLiveQuotesAsync(chunk.Split(','), ct)).Values.ToList(),
                ct);
            foreach (var q in mergedQuotes)
                dict[q.Symbol] = q;
            if (dict.Count > 0)
                memoryCache.Set<IReadOnlyDictionary<string, LiveMarketQuoteDto>>(cacheKey, dict, TimeSpan.FromSeconds(20));
            return dict;
        }

        var scriptPath = Path.Combine(_skillsDirectory, "india-scanner", "live_quotes.py");
        var args = $"\"{scriptPath}\" --symbols \"{string.Join(",", cleanList)}\" --json";
        try
        {
            var (exitCode, stdout, _) = await RunPythonProcessAsync(args, ct, 25);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                using var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in arr.EnumerateArray())
                    {
                        var sym = it.TryGetProperty("symbol", out var s) ? s.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(sym)) continue;
                        dict[sym] = new LiveMarketQuoteDto(
                            sym,
                            it.TryGetProperty("name", out var n) ? n.GetString() ?? sym : sym,
                            GetNullableDecimal(it, "price") ?? 0m,
                            GetNullableDecimal(it, "prevClose") ?? 0m,
                            GetNullableDecimal(it, "changePercent") ?? 0m,
                            GetNullableDecimal(it, "ema20") ?? 0m,
                            GetNullableDecimal(it, "ema50") ?? 0m,
                            GetNullableDecimal(it, "ema200") ?? 0m,
                            GetNullableDecimal(it, "vwap") ?? 0m,
                            GetNullableDecimal(it, "rsi14") ?? 50m,
                            it.TryGetProperty("volume", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0L,
                            GetNullableDecimal(it, "volumeRatio") ?? 1m,
                            it.TryGetProperty("timestamp", out var ts) ? ts.GetDateTime() : DateTime.UtcNow
                        );
                    }
                }
                if (dict.Count > 0)
                {
                    await TryEnrichLiveQuotesFromUpstoxAsync(dict, ct);
                    memoryCache.Set<IReadOnlyDictionary<string, LiveMarketQuoteDto>>(cacheKey, dict, TimeSpan.FromSeconds(20));
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "live_quotes.py failed");
        }

        return dict;
    }

    private async Task TryEnrichLiveQuotesFromUpstoxAsync(Dictionary<string, LiveMarketQuoteDto> quotes, CancellationToken ct)
    {
        if (scopeFactory == null || httpClientFactory == null || quotes.Count == 0)
            return;

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TradingDbContext>();
            var encryption = scope.ServiceProvider.GetRequiredService<ICredentialEncryptionService>();

            var conn = await db.BrokerConnections
                .AsNoTracking()
                .Include(b => b.BrokerProvider)
                .Where(b => b.IsActive && b.IsAuthenticated && b.BrokerProvider.Code == BrokerCode.Upstox && !string.IsNullOrWhiteSpace(b.EncryptedAccessToken))
                .FirstOrDefaultAsync(ct);

            if (conn == null || (conn.TokenExpiresAtUtc.HasValue && conn.TokenExpiresAtUtc.Value <= DateTime.UtcNow))
                return;

            var accessToken = encryption.Decrypt(conn.EncryptedAccessToken!);
            if (string.IsNullOrWhiteSpace(accessToken))
                return;

            var client = httpClientFactory.CreateClient();
            var metaMap = await GetUpstoxOptionMetaAsync(client, ct);
            var keyToSymbol = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sym in quotes.Keys)
            {
                if (metaMap.TryGetValue(sym, out var meta) && !string.IsNullOrWhiteSpace(meta.UnderlyingKey))
                    keyToSymbol[meta.UnderlyingKey] = sym;
            }
            if (keyToSymbol.Count == 0)
                return;

            var joinedKeys = string.Join(",", keyToSymbol.Keys.Take(50));
            var url = $"https://api.upstox.com/v2/market-quote/quotes?instrument_key={Uri.EscapeDataString(joinedKeys)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {accessToken}");

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                return;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("data", out var dataObj) || dataObj.ValueKind != JsonValueKind.Object)
                return;

            foreach (var prop in dataObj.EnumerateObject())
            {
                var qEl = prop.Value;
                var instToken = qEl.TryGetProperty("instrument_token", out var itEl) ? itEl.GetString() : null;
                var tradingSym = qEl.TryGetProperty("symbol", out var syEl) ? syEl.GetString() : null;
                string? matchedSym = null;
                if (!string.IsNullOrWhiteSpace(instToken) && keyToSymbol.TryGetValue(instToken, out var m1))
                    matchedSym = m1;
                else if (!string.IsNullOrWhiteSpace(tradingSym) && quotes.ContainsKey(tradingSym))
                    matchedSym = tradingSym;

                if (matchedSym == null || !quotes.TryGetValue(matchedSym, out var existing))
                    continue;

                var ltp = qEl.TryGetProperty("last_price", out var lpEl) && lpEl.TryGetDecimal(out var lpVal) ? lpVal : existing.Price;
                var vol = qEl.TryGetProperty("volume", out var vEl) && vEl.TryGetInt64(out var vVal) ? vVal : existing.Volume;
                var prevClose = existing.PrevClose;
                if (qEl.TryGetProperty("ohlc", out var ohlc) && ohlc.TryGetProperty("close", out var clEl) && clEl.TryGetDecimal(out var clVal) && clVal > 0)
                    prevClose = clVal;
                var chgPct = prevClose > 0 ? Math.Round(((ltp - prevClose) / prevClose) * 100m, 2) : existing.ChangePercent;

                quotes[matchedSym] = existing with
                {
                    Price = ltp > 0 ? ltp : existing.Price,
                    PrevClose = prevClose,
                    ChangePercent = chgPct,
                    Volume = vol > 0 ? vol : existing.Volume,
                    Timestamp = DateTime.UtcNow
                };
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Upstox live quote enrichment skipped");
        }
    }

    private static string SanitizeSymbol(string symbol)
    {
        var chars = (symbol ?? "").Trim().ToUpperInvariant().Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '&').ToArray();
        return chars.Length > 0 ? new string(chars) : "RELIANCE";
    }

    private static decimal? GetNullableDecimal(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Number)
            return val.GetDecimal();
        return null;
    }

    private static bool IsNewsRedFlag(string title, IReadOnlyList<string> tags)
    {
        if (tags.Any(t => t.Equals("regulatory", StringComparison.OrdinalIgnoreCase)
                       || t.Equals("rating", StringComparison.OrdinalIgnoreCase)
                       || t.Equals("management", StringComparison.OrdinalIgnoreCase)))
        {
            if (title.Contains("resign", StringComparison.OrdinalIgnoreCase)
                || title.Contains("sebi", StringComparison.OrdinalIgnoreCase)
                || title.Contains("penalty", StringComparison.OrdinalIgnoreCase)
                || title.Contains("downgrade", StringComparison.OrdinalIgnoreCase)
                || title.Contains("fraud", StringComparison.OrdinalIgnoreCase)
                || title.Contains("default", StringComparison.OrdinalIgnoreCase)
                || title.Contains("probe", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private async Task<string?> TryGetCachedUpstoxAccessTokenAsync(CancellationToken ct)
    {
        if (scopeFactory == null) return null;
        const string key = "upstox:access_token:cached";
        if (memoryCache.TryGetValue(key, out string? cached))
            return cached;

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TradingDbContext>();
            var encryption = scope.ServiceProvider.GetRequiredService<ICredentialEncryptionService>();
            var conn = await db.BrokerConnections
                .AsNoTracking()
                .Include(b => b.BrokerProvider)
                .Where(b => b.IsActive && b.IsAuthenticated && b.BrokerProvider.Code == BrokerCode.Upstox && !string.IsNullOrWhiteSpace(b.EncryptedAccessToken))
                .FirstOrDefaultAsync(ct);

            if (conn == null || (conn.TokenExpiresAtUtc.HasValue && conn.TokenExpiresAtUtc.Value <= DateTime.UtcNow))
            {
                memoryCache.Set<string?>(key, null, TimeSpan.FromMinutes(1));
                return null;
            }

            var token = encryption.Decrypt(conn.EncryptedAccessToken!);
            if (!string.IsNullOrWhiteSpace(token))
            {
                memoryCache.Set(key, token, TimeSpan.FromMinutes(2));
                return token;
            }
        }
        catch { }
        return null;
    }

    private async Task<(int ExitCode, string StdOut, string StdErr)> RunPythonProcessAsync(string arguments, CancellationToken ct, int timeoutSeconds = 30)
    {
        var upstoxToken = await TryGetCachedUpstoxAccessTokenAsync(ct);
        var psi = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "python" : "python3",
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrWhiteSpace(upstoxToken))
        {
            psi.Environment["UPSTOX_ACCESS_TOKEN"] = upstoxToken;
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return (-1, string.Empty, "Python skill timed out.");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        return (process.ExitCode, stdout, stderr);
    }

    private static long GetJsonLong(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val)) return 0L;
        if (val.ValueKind == JsonValueKind.Number)
        {
            if (val.TryGetInt64(out var l)) return l;
            if (val.TryGetDecimal(out var d)) return (long)Math.Round(d);
        }
        return 0L;
    }

    private sealed record UpstoxUnderlyingOptionMeta(string UnderlyingKey, List<DateOnly> Expiries, int LotSize = 1);

    public async Task<int> GetOptionLotSizeAsync(string underlyingSymbol, CancellationToken ct = default)
    {
        if (httpClientFactory == null || string.IsNullOrWhiteSpace(underlyingSymbol))
            return 1;
        try
        {
            var client = httpClientFactory.CreateClient();
            var metaMap = await GetUpstoxOptionMetaAsync(client, ct);
            if (metaMap.TryGetValue(underlyingSymbol.Trim().ToUpperInvariant(), out var meta) && meta.LotSize > 1)
                return meta.LotSize;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "GetOptionLotSizeAsync failed for {Symbol}", underlyingSymbol);
        }
        return 1;
    }

    public async Task<IReadOnlyDictionary<string, decimal>> GetUpstoxLtpsAsync(
        IEnumerable<string> symbols,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var cleanList = symbols
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(SanitizeSymbol)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(50)
            .ToList();

        if (cleanList.Count == 0 || scopeFactory == null || httpClientFactory == null)
            return result;

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TradingDbContext>();
            var encryption = scope.ServiceProvider.GetRequiredService<ICredentialEncryptionService>();

            var conn = await db.BrokerConnections
                .AsNoTracking()
                .Include(b => b.BrokerProvider)
                .Where(b => b.IsActive && b.IsAuthenticated && b.BrokerProvider.Code == BrokerCode.Upstox && !string.IsNullOrWhiteSpace(b.EncryptedAccessToken))
                .FirstOrDefaultAsync(ct);

            if (conn == null || (conn.TokenExpiresAtUtc.HasValue && conn.TokenExpiresAtUtc.Value <= DateTime.UtcNow))
                return result;

            var accessToken = encryption.Decrypt(conn.EncryptedAccessToken!);
            if (string.IsNullOrWhiteSpace(accessToken))
                return result;

            var client = httpClientFactory.CreateClient();
            var metaMap = await GetUpstoxOptionMetaAsync(client, ct);
            var keyToSymbol = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sym in cleanList)
            {
                if (metaMap.TryGetValue(sym, out var meta) && !string.IsNullOrWhiteSpace(meta.UnderlyingKey))
                    keyToSymbol[meta.UnderlyingKey] = sym;
            }
            if (keyToSymbol.Count == 0)
                return result;

            var joinedKeys = string.Join(",", keyToSymbol.Keys);
            var url = $"https://api.upstox.com/v2/market-quote/ltp?instrument_key={Uri.EscapeDataString(joinedKeys)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {accessToken}");

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                return result;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("data", out var dataObj) || dataObj.ValueKind != JsonValueKind.Object)
                return result;

            foreach (var prop in dataObj.EnumerateObject())
            {
                var qEl = prop.Value;
                var instToken = qEl.TryGetProperty("instrument_token", out var itEl) ? itEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(instToken) || !keyToSymbol.TryGetValue(instToken, out var sym))
                    continue;
                if (qEl.TryGetProperty("last_price", out var lpEl) && lpEl.TryGetDecimal(out var lpVal) && lpVal > 0)
                    result[sym] = lpVal;
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "GetUpstoxLtpsAsync failed");
        }

        return result;
    }

    private async Task<OptionChainGreeksDto?> TryFetchUpstoxOptionChainAsync(
        string symbol,
        decimal spotPrice,
        OptionChainGreeksDto baseDto,
        CancellationToken ct,
        string optionType = "CE")
    {
        if (scopeFactory == null || httpClientFactory == null)
            return null;

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TradingDbContext>();
            var encryption = scope.ServiceProvider.GetRequiredService<ICredentialEncryptionService>();

            var conn = await db.BrokerConnections
                .AsNoTracking()
                .Include(b => b.BrokerProvider)
                .Where(b => b.IsActive && b.IsAuthenticated && b.BrokerProvider.Code == BrokerCode.Upstox && !string.IsNullOrWhiteSpace(b.EncryptedAccessToken))
                .FirstOrDefaultAsync(ct);

            if (conn == null)
            {
                logger.LogWarning("Upstox option/chain skipped for {Symbol}: no active authenticated Upstox BrokerConnection found.", symbol);
                return null;
            }
            if (conn.TokenExpiresAtUtc.HasValue && conn.TokenExpiresAtUtc.Value <= DateTime.UtcNow)
            {
                logger.LogWarning("Upstox option/chain skipped for {Symbol}: token expired at {Expiry}", symbol, conn.TokenExpiresAtUtc);
                return null;
            }

            var accessToken = encryption.Decrypt(conn.EncryptedAccessToken!);
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                logger.LogWarning("Upstox option/chain skipped for {Symbol}: decrypted access token is empty.", symbol);
                return null;
            }

            var client = httpClientFactory.CreateClient();

            var metaMap = await GetUpstoxOptionMetaAsync(client, ct);
            if (!metaMap.TryGetValue(symbol, out var meta) || meta.Expiries.Count == 0)
            {
                logger.LogWarning("Upstox option/chain skipped for {Symbol}: symbol not found in NSE.json.gz meta (count={Count}).", symbol, metaMap.Count);
                return null;
            }

            var istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(
                OperatingSystem.IsWindows() ? "India Standard Time" : "Asia/Kolkata"));
            var todayIst = DateOnly.FromDateTime(istNow);
            var nearestExpiry = meta.Expiries.Where(d => d >= todayIst).OrderBy(d => d).FirstOrDefault();
            if (nearestExpiry == default)
            {
                logger.LogWarning("Upstox option/chain skipped for {Symbol}: no expiry >= {Today}.", symbol, todayIst);
                return null;
            }

            var url = $"https://api.upstox.com/v2/option/chain?instrument_key={Uri.EscapeDataString(meta.UnderlyingKey)}&expiry_date={nearestExpiry:yyyy-MM-dd}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {accessToken}");

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Upstox option/chain failed for {Symbol} ({Status}): {Body}", symbol, resp.StatusCode, err);
                return null;
            }

            var rawBody = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(rawBody);
            if (!doc.RootElement.TryGetProperty("data", out var dataArr) || dataArr.ValueKind != JsonValueKind.Array || dataArr.GetArrayLength() == 0)
            {
                logger.LogWarning("Upstox option/chain returned empty data for {Symbol} ({Key} {Expiry}): {Body}",
                    symbol, meta.UnderlyingKey, nearestExpiry, rawBody.Length > 300 ? rawBody[..300] : rawBody);
                return null;
            }

            long totalCeOi = 0, totalPeOi = 0, totalCeChg = 0, totalPeChg = 0;
            long bestCeOi = -1, bestCeChg = 0, bestPeOi = -1, bestPeChg = 0;
            decimal? callWall = null, putWall = null;
            var isPut = string.Equals(optionType, "PE", StringComparison.OrdinalIgnoreCase);
            decimal liveSpot = spotPrice;
            decimal? chainPcr = null;
            var strikeRows = new List<(decimal Strike, JsonElement Row)>();

            foreach (var row in dataArr.EnumerateArray())
            {
                var strike = row.TryGetProperty("strike_price", out var stEl) && stEl.TryGetDecimal(out var stVal) ? stVal : 0m;
                if (strike <= 0) continue;
                if (liveSpot <= 0 && row.TryGetProperty("underlying_spot_price", out var spEl) && spEl.TryGetDecimal(out var spVal))
                    liveSpot = spVal;
                if (!chainPcr.HasValue && row.TryGetProperty("pcr", out var pcrEl) && pcrEl.TryGetDecimal(out var pcrVal) && pcrVal > 0 && pcrVal < 20)
                    chainPcr = Math.Round(pcrVal, 2);

                strikeRows.Add((strike, row));

                if (row.TryGetProperty("call_options", out var ceObj) && ceObj.TryGetProperty("market_data", out var ceMd))
                {
                    var oi = GetJsonLong(ceMd, "oi");
                    var prevOi = ceMd.TryGetProperty("prev_oi", out _) ? GetJsonLong(ceMd, "prev_oi") : oi;
                    var chg = oi - prevOi;
                    totalCeOi += oi;
                    totalCeChg += chg;
                    if (strike >= liveSpot && oi > bestCeOi)
                    {
                        bestCeOi = oi;
                        bestCeChg = chg;
                        callWall = strike;
                    }
                }

                if (row.TryGetProperty("put_options", out var peObj) && peObj.TryGetProperty("market_data", out var peMd))
                {
                    var oi = GetJsonLong(peMd, "oi");
                    var prevOi = peMd.TryGetProperty("prev_oi", out _) ? GetJsonLong(peMd, "prev_oi") : oi;
                    var pChg = oi - prevOi;
                    totalPeOi += oi;
                    totalPeChg += pChg;
                    if (strike <= liveSpot && oi > bestPeOi)
                    {
                        bestPeOi = oi;
                        bestPeChg = pChg;
                        putWall = strike;
                    }
                }
            }

            if (totalCeOi <= 0 && totalPeOi <= 0)
            {
                logger.LogWarning("Upstox option/chain parsed 0 total OI for {Symbol} ({Rows} rows)", symbol, strikeRows.Count);
                return null;
            }

            var atmRow = strikeRows.MinBy(r => Math.Abs(r.Strike - liveSpot));
            decimal atmStrike = atmRow.Strike > 0 ? atmRow.Strike : baseDto.AtmStrike;
            long atmCeOi = 0, atmCeVol = 0;
            decimal? atmCeLtp = null, atmCeSpreadPct = null;
            decimal ivPct = baseDto.IvPercent, delta = baseDto.Delta, theta = baseDto.ThetaPerDay, vega = baseDto.Vega;

            var optPropName = isPut ? "put_options" : "call_options";
            if (atmRow.Strike > 0 && atmRow.Row.TryGetProperty(optPropName, out var atmOpt))
            {
                if (atmOpt.TryGetProperty("market_data", out var md))
                {
                    atmCeOi = GetJsonLong(md, "oi");
                    atmCeVol = GetJsonLong(md, "volume");
                    atmCeLtp = md.TryGetProperty("ltp", out var lEl) && lEl.TryGetDecimal(out var lVal) ? lVal : null;
                    var bid = md.TryGetProperty("bid_price", out var bEl) && bEl.TryGetDecimal(out var bVal) ? bVal : 0m;
                    var ask = md.TryGetProperty("ask_price", out var aEl) && aEl.TryGetDecimal(out var aVal) ? aVal : 0m;
                    if (ask > 0 && bid > 0 && ask >= bid)
                        atmCeSpreadPct = Math.Round(((ask - bid) / ask) * 100m, 2);
                }
                if (atmOpt.TryGetProperty("option_greeks", out var gr))
                {
                    if (gr.TryGetProperty("iv", out var ivEl) && ivEl.TryGetDecimal(out var ivVal) && ivVal > 0) ivPct = Math.Round(ivVal, 2);
                    if (gr.TryGetProperty("delta", out var dEl) && dEl.TryGetDecimal(out var dVal) && dVal != 0) delta = Math.Round(Math.Abs(dVal), 3);
                    if (gr.TryGetProperty("theta", out var tEl) && tEl.TryGetDecimal(out var tVal)) theta = Math.Round(tVal, 2);
                    if (gr.TryGetProperty("vega", out var vgEl) && vgEl.TryGetDecimal(out var vgVal)) vega = Math.Round(vgVal, 2);
                }
            }

            decimal? pcr = totalCeOi > 0 ? Math.Round((decimal)totalPeOi / totalCeOi, 2) : chainPcr;
            decimal? chgOiPcr = totalCeChg > 0 ? Math.Round((decimal)totalPeChg / totalCeChg, 2) : null;
            var oiConfirmed = isPut
                ? ((totalCeChg > 0 && totalPeChg <= 0) || (totalCeChg > 0 && totalPeChg > 0 && totalCeChg >= totalPeChg * 1.25m))
                : ((totalPeChg > 0 && totalCeChg <= 0) || (totalPeChg > 0 && totalCeChg > 0 && totalPeChg >= totalCeChg * 1.25m));
            var hasWall = isPut
                ? (putWall.HasValue && liveSpot > 0 && ((liveSpot - putWall.Value) / liveSpot) <= 0.006m && bestPeOi > bestCeOi * 1.8m && bestPeChg >= 0)
                : (callWall.HasValue && liveSpot > 0 && ((callWall.Value - liveSpot) / liveSpot) <= 0.006m && bestCeOi > bestPeOi * 1.8m && bestCeChg >= 0);
            var optionLiquid = atmCeOi >= 500 && atmCeVol >= 50 && (!atmCeSpreadPct.HasValue || atmCeSpreadPct.Value <= 2.5m);

            return baseDto with
            {
                SpotPrice = liveSpot,
                AtmStrike = atmStrike,
                Pcr = pcr ?? baseDto.Pcr,
                CallOiWall = callWall ?? baseDto.CallOiWall,
                PutOiWall = putWall ?? baseDto.PutOiWall,
                IvPercent = ivPct,
                Delta = delta,
                ThetaPerDay = theta,
                Vega = vega,
                HasResistanceWall = hasWall,
                Source = "upstox-live",
                Timestamp = DateTime.UtcNow,
                TotalCeChgOi = totalCeChg,
                TotalPeChgOi = totalPeChg,
                ChgOiPcr = chgOiPcr,
                AtmCeOi = atmCeOi,
                AtmCeSpreadPct = atmCeSpreadPct,
                OptionLtp = atmCeLtp is > 0 ? atmCeLtp : baseDto.OptionLtp,
                BullishOiConfirmed = oiConfirmed,
                OptionLiquid = optionLiquid,
                ExpiryDate = nearestExpiry
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Upstox Option Chain fetch failed for {Symbol}", symbol);
            return null;
        }
    }

    private async Task<Dictionary<string, UpstoxUnderlyingOptionMeta>> GetUpstoxOptionMetaAsync(HttpClient client, CancellationToken ct)
    {
        var istZone = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "India Standard Time" : "Asia/Kolkata");
        var istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, istZone);
        var cacheKey = $"upstox:nse:meta:{istNow:yyyyMMdd}";
        if (memoryCache.TryGetValue(cacheKey, out Dictionary<string, UpstoxUnderlyingOptionMeta>? cached) && cached != null)
            return cached;

        var map = new Dictionary<string, (string? Key, HashSet<DateOnly> Expiries, int LotSize)>(StringComparer.OrdinalIgnoreCase);
        using var metaReq = new HttpRequestMessage(HttpMethod.Get, "https://assets.upstox.com/market-quote/instruments/exchange/NSE.json.gz");
        metaReq.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; StrikeSutra/1.0)");
        using var resp = await client.SendAsync(metaReq, ct);
        if (!resp.IsSuccessStatusCode)
        {
            logger.LogWarning("Upstox NSE.json.gz download failed with status {StatusCode}", resp.StatusCode);
            return new Dictionary<string, UpstoxUnderlyingOptionMeta>();
        }

        await using var rawStream = await resp.Content.ReadAsStreamAsync(ct);
        await using var gz = new System.IO.Compression.GZipStream(rawStream, System.IO.Compression.CompressionMode.Decompress);
        using var doc = await JsonDocument.ParseAsync(gz, cancellationToken: ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return new Dictionary<string, UpstoxUnderlyingOptionMeta>();

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var seg = item.TryGetProperty("segment", out var sEl) ? sEl.GetString() : null;
            if (seg != "NSE_FO") continue;
            var instType = item.TryGetProperty("instrument_type", out var itEl) ? itEl.GetString() : null;
            if (instType != "CE" && instType != "PE") continue;

            var assetSym = item.TryGetProperty("asset_symbol", out var asEl) ? asEl.GetString() : null;
            var uKey = item.TryGetProperty("underlying_key", out var ukEl) ? ukEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(assetSym) || string.IsNullOrWhiteSpace(uKey)) continue;
            if (!item.TryGetProperty("expiry", out var expEl) || !expEl.TryGetInt64(out var expMs)) continue;

            var lotSize = (int)Math.Max(1L, GetJsonLong(item, "lot_size"));
            var expIst = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTimeOffset.FromUnixTimeMilliseconds(expMs).UtcDateTime, istZone));
            if (!map.TryGetValue(assetSym, out var entry))
                entry = (uKey, [], lotSize);
            else if (entry.LotSize <= 1 && lotSize > 1)
                entry = (entry.Key, entry.Expiries, lotSize);
            entry.Expiries.Add(expIst);
            map[assetSym] = entry;
        }

        var result = map
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value.Key))
            .ToDictionary(
                kv => kv.Key,
                kv => new UpstoxUnderlyingOptionMeta(kv.Value.Key!, kv.Value.Expiries.OrderBy(d => d).ToList(), kv.Value.LotSize),
                StringComparer.OrdinalIgnoreCase);

        if (result.Count > 0)
            memoryCache.Set(cacheKey, result, TimeSpan.FromHours(12));
        return result;
    }

    private sealed record KiteNfoOptionContract(string TradingSymbol, string Underlying, DateOnly Expiry, decimal Strike, string InstrumentType);

    private async Task<OptionChainGreeksDto?> TryFetchKiteOptionChainAsync(
        string symbol,
        decimal spotPrice,
        OptionChainGreeksDto baseDto,
        CancellationToken ct)
    {
        if (scopeFactory == null || httpClientFactory == null || spotPrice <= 0)
            return null;

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TradingDbContext>();
            var encryption = scope.ServiceProvider.GetRequiredService<ICredentialEncryptionService>();

            var conn = await db.BrokerConnections
                .AsNoTracking()
                .Include(b => b.BrokerProvider)
                .Where(b => b.IsActive && b.IsAuthenticated && b.BrokerProvider.Code == BrokerCode.Zerodha && !string.IsNullOrWhiteSpace(b.EncryptedAccessToken))
                .FirstOrDefaultAsync(ct);

            if (conn == null || (conn.TokenExpiresAtUtc.HasValue && conn.TokenExpiresAtUtc.Value <= DateTime.UtcNow))
                return null;

            var apiKey = encryption.Decrypt(conn.EncryptedApiKey);
            var accessToken = encryption.Decrypt(conn.EncryptedAccessToken!);
            var client = httpClientFactory.CreateClient();

            var nfoByUnderlying = await GetKiteNfoInstrumentsAsync(client, apiKey, accessToken, ct);
            if (!nfoByUnderlying.TryGetValue(symbol, out var contracts) || contracts.Count == 0)
                return null;

            var istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(
                OperatingSystem.IsWindows() ? "India Standard Time" : "Asia/Kolkata"));
            var todayIst = DateOnly.FromDateTime(istNow);

            var nearestExpiry = contracts.Where(c => c.Expiry >= todayIst).MinBy(c => c.Expiry)?.Expiry;
            if (nearestExpiry == null) return null;

            var expiryContracts = contracts.Where(c => c.Expiry == nearestExpiry).ToList();
            var strikes = expiryContracts.Select(c => c.Strike).Distinct().OrderBy(s => s).ToList();
            if (strikes.Count == 0) return null;

            var atmStrike = strikes.MinBy(s => Math.Abs(s - spotPrice));
            var atmIdx = strikes.IndexOf(atmStrike);
            var selectedStrikes = strikes.Skip(Math.Max(0, atmIdx - 4)).Take(9).ToHashSet();

            var selectedContracts = expiryContracts.Where(c => selectedStrikes.Contains(c.Strike)).ToList();
            if (selectedContracts.Count == 0) return null;

            var queryParams = string.Join("&", selectedContracts.Select(c => $"i=NFO:{Uri.EscapeDataString(c.TradingSymbol)}"));
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.kite.trade/quote?{queryParams}");
            req.Headers.TryAddWithoutValidation("X-Kite-Version", "3");
            req.Headers.TryAddWithoutValidation("Authorization", $"token {apiKey}:{accessToken}");

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync(ct);
                logger.LogWarning("Kite /quote failed for {Symbol} ({Status}): {Body}", symbol, resp.StatusCode, errBody);
                return null;
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("data", out var dataEl) || dataEl.ValueKind != JsonValueKind.Object)
                return null;

            long totalCeOi = 0, totalPeOi = 0, totalCeChg = 0, totalPeChg = 0;
            long bestCeOi = -1, bestCeChg = 0, bestPeOi = -1;
            decimal? callWall = null, putWall = null;
            long atmCeOi = 0, atmCeVol = 0;
            decimal? atmCeLtp = null, atmCeSpreadPct = null;

            foreach (var c in selectedContracts)
            {
                if (!dataEl.TryGetProperty($"NFO:{c.TradingSymbol}", out var qEl))
                    continue;

                var oi = qEl.TryGetProperty("oi", out var oiEl) && oiEl.TryGetInt64(out var oiVal) ? oiVal : 0L;
                var oiLow = qEl.TryGetProperty("oi_day_low", out var oilEl) && oilEl.TryGetInt64(out var oilVal) ? oilVal : oi;
                var baseKey = $"kite:oi:base:{todayIst:yyyyMMdd}:{c.TradingSymbol}";
                if (!memoryCache.TryGetValue(baseKey, out long baselineOi))
                {
                    baselineOi = oiLow > 0 && oiLow <= oi ? oiLow : oi;
                    memoryCache.Set(baseKey, baselineOi, TimeSpan.FromHours(14));
                }
                var chgOi = oi - baselineOi;

                if (c.InstrumentType == "CE")
                {
                    totalCeOi += oi;
                    totalCeChg += chgOi;
                    if (c.Strike >= spotPrice && oi > bestCeOi)
                    {
                        bestCeOi = oi;
                        bestCeChg = chgOi;
                        callWall = c.Strike;
                    }
                    if (c.Strike == atmStrike)
                    {
                        atmCeOi = oi;
                        atmCeVol = qEl.TryGetProperty("volume", out var vEl) && vEl.TryGetInt64(out var vVal) ? vVal : 0L;
                        atmCeLtp = qEl.TryGetProperty("last_price", out var lpEl) && lpEl.TryGetDecimal(out var lpVal) ? lpVal : null;
                        if (qEl.TryGetProperty("depth", out var depthEl))
                        {
                            decimal bid = 0m, ask = 0m;
                            if (depthEl.TryGetProperty("buy", out var bArr) && bArr.ValueKind == JsonValueKind.Array && bArr.GetArrayLength() > 0)
                                bid = bArr[0].TryGetProperty("price", out var bp) && bp.TryGetDecimal(out var bpv) ? bpv : 0m;
                            if (depthEl.TryGetProperty("sell", out var sArr) && sArr.ValueKind == JsonValueKind.Array && sArr.GetArrayLength() > 0)
                                ask = sArr[0].TryGetProperty("price", out var sp) && sp.TryGetDecimal(out var spv) ? spv : 0m;
                            if (ask > 0 && bid > 0 && ask >= bid)
                                atmCeSpreadPct = Math.Round(((ask - bid) / ask) * 100m, 2);
                        }
                    }
                }
                else
                {
                    totalPeOi += oi;
                    totalPeChg += chgOi;
                    if (c.Strike <= spotPrice && oi > bestPeOi)
                    {
                        bestPeOi = oi;
                        putWall = c.Strike;
                    }
                }
            }

            if (totalCeOi <= 0 && totalPeOi <= 0)
                return null;

            decimal? pcr = totalCeOi > 0 ? Math.Round((decimal)totalPeOi / totalCeOi, 2) : null;
            decimal? chgOiPcr = totalCeChg > 0 ? Math.Round((decimal)totalPeChg / totalCeChg, 2) : null;
            var bullishOi = (totalPeChg > 0 && totalCeChg <= 0) || (totalPeChg > 0 && totalCeChg > 0 && totalPeChg >= totalCeChg);
            var hasWall = callWall.HasValue && spotPrice > 0 && ((callWall.Value - spotPrice) / spotPrice) <= 0.006m && bestCeOi > bestPeOi * 1.8m && bestCeChg >= 0;
            var optionLiquid = atmCeOi >= 500 && atmCeVol >= 50 && (!atmCeSpreadPct.HasValue || atmCeSpreadPct.Value <= 2.5m);

            return baseDto with
            {
                SpotPrice = spotPrice,
                AtmStrike = atmStrike,
                Pcr = pcr ?? baseDto.Pcr,
                CallOiWall = callWall ?? baseDto.CallOiWall,
                PutOiWall = putWall ?? baseDto.PutOiWall,
                HasResistanceWall = hasWall,
                Source = "kite-live",
                Timestamp = DateTime.UtcNow,
                TotalCeChgOi = totalCeChg,
                TotalPeChgOi = totalPeChg,
                ChgOiPcr = chgOiPcr,
                AtmCeOi = atmCeOi,
                AtmCeSpreadPct = atmCeSpreadPct,
                OptionLtp = atmCeLtp is > 0 ? atmCeLtp : baseDto.OptionLtp,
                BullishOiConfirmed = bullishOi,
                OptionLiquid = optionLiquid,
                ExpiryDate = nearestExpiry
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Zerodha Kite NFO Option Chain fetch failed for {Symbol}", symbol);
            return null;
        }
    }

    private async Task<Dictionary<string, List<KiteNfoOptionContract>>> GetKiteNfoInstrumentsAsync(
        HttpClient client,
        string apiKey,
        string accessToken,
        CancellationToken ct)
    {
        var istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "India Standard Time" : "Asia/Kolkata"));
        var cacheKey = $"kite:nfo:instruments:{istNow:yyyyMMdd}";
        if (memoryCache.TryGetValue(cacheKey, out Dictionary<string, List<KiteNfoOptionContract>>? cached) && cached != null)
            return cached;

        var map = new Dictionary<string, List<KiteNfoOptionContract>>(StringComparer.OrdinalIgnoreCase);
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.kite.trade/instruments/NFO");
        req.Headers.TryAddWithoutValidation("X-Kite-Version", "3");
        req.Headers.TryAddWithoutValidation("Authorization", $"token {apiKey}:{accessToken}");

        using var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var errBody = await resp.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Kite /instruments/NFO failed ({Status}): {Body}", resp.StatusCode, errBody);
            return map;
        }

        await using var rawStream = await resp.Content.ReadAsStreamAsync(ct);
        Stream readStream = rawStream;
        if (resp.Content.Headers.ContentEncoding.Contains("gzip", StringComparer.OrdinalIgnoreCase))
        {
            readStream = new System.IO.Compression.GZipStream(rawStream, System.IO.Compression.CompressionMode.Decompress);
        }
        using var reader = new StreamReader(readStream);
        _ = await reader.ReadLineAsync(ct);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            var cols = line.Split(',');
            if (cols.Length < 10) continue;
            var instType = cols[9].Trim().Trim('"');
            if (instType != "CE" && instType != "PE") continue;
            var underlying = cols[3].Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(underlying)) continue;
            if (!DateOnly.TryParse(cols[5].Trim().Trim('"'), CultureInfo.InvariantCulture, DateTimeStyles.None, out var expiry)) continue;
            if (!decimal.TryParse(cols[6].Trim().Trim('"'), NumberStyles.Any, CultureInfo.InvariantCulture, out var strike)) continue;

            var item = new KiteNfoOptionContract(cols[2].Trim().Trim('"'), underlying, expiry, strike, instType);
            if (!map.TryGetValue(underlying, out var list))
            {
                list = [];
                map[underlying] = list;
            }
            list.Add(item);
        }

        if (map.Count > 0)
            memoryCache.Set(cacheKey, map, TimeSpan.FromHours(12));
        else
            logger.LogWarning("Kite /instruments/NFO parsed 0 option contracts.");
        return map;
    }
}
