# StrikeSutra — Quantitative Strategy & Execution Audit (`edd07d8`)

**Audit Date:** 2026-12-29  
**Baseline Commit:** `edd07d8`  
**Scope:** End-to-end inspection of `MarketMonitorHostedService.cs`, `IndiaDayTraderService.cs`, `TradeApprovalService.cs`, `RiskValidationService.cs`, `OrderService.cs`, `ApprovalTimeoutHostedService.cs`, `ApprovalTimeoutProcessor.cs`, `orb_15m.py`, `premarket_ema21.py`, `nifty_regime.py`, `option_chain.py`, and `news.py`.

> [!IMPORTANT]
> This is a read-only audit of commit `edd07d8`. **No live trading behavior has been modified.** Production unattended live auto-execution should remain disabled until **Critical (`P0`)** issues are resolved.

---

## Severity Summary

| Severity | Count | Issue IDs |
|---|---:|---|
| **Critical** | 5 | `AUD-001`, `AUD-002`, `AUD-003`, `AUD-004`, `AUD-005` |
| **High** | 5 | `AUD-006`, `AUD-007`, `AUD-008`, `AUD-009`, `AUD-010` |
| **Medium** | 3 | `AUD-011`, `AUD-012`, `AUD-013` |
| **Low** | 1 | `AUD-014` |

---

## Critical Issues

### `AUD-001` — Dual Unsynchronized Approval Timeout Processors (`API` + `Worker`) Can Place Duplicate Live Orders
- **File & Method:**
  - `src/TradingPlatform.API/Services/ApprovalTimeoutHostedService.cs` (`ExecuteAsync`, 250 ms loop)
  - `src/TradingPlatform.Worker/ApprovalTimeoutProcessor.cs` (`ExecuteAsync`, 200 ms loop)
  - `src/TradingPlatform.Infrastructure/Approvals/TradeApprovalService.cs` (`ProcessExpiredApprovalsAsync`)
- **Existing Behaviour:** Both the API container and the Worker container run `ProcessExpiredApprovalsAsync` concurrently every 200–250 ms. The method queries `PendingTradeApprovals.Where(p => p.Status == ApprovalStatus.Pending && p.ApprovalDeadlineUtc <= now).ToListAsync()` without row-level locking, optimistic concurrency tokens, or an atomic database claim.
- **Why Problematic:** When `AutoExecuteOnTimeout = true`, both processes can read the same expired `Pending` record within the same 200 ms window and submit **two separate live broker orders** for the same signal.
- **Recommended Correction:**
  1. Run timeout sweeping in **one** designated host (Worker only) or use an atomic claim query (`UPDATE pending_trade_approvals SET status = 'Processing' WHERE id = ... AND status = 'Pending' RETURNING ...` or `xmin`/row-version concurrency token).
  2. Enforce a unique database constraint on `TradingOrders.PendingTradeApprovalId` (where non-null).
- **Severity:** **Critical**
- **Required Tests:** Concurrency integration test launching two parallel `ProcessExpiredApprovalsAsync` tasks on the same expired approval and asserting exactly 1 order is created.

---

### `AUD-002` — Manual `AcceptApprovalAsync` Bypasses `IRiskValidationService` and Deadline Checks
- **File & Method:** `src/TradingPlatform.Infrastructure/Approvals/TradeApprovalService.cs` (`AcceptApprovalAsync`)
- **Existing Behaviour:** `AcceptApprovalAsync` transitions status to `Approved` and calls `orderService.CreateOrderAsync` + `SubmitOrderAsync` directly without calling `riskService.ValidateOrderAsync` and without checking `DateTime.UtcNow > approval.ApprovalDeadlineUtc`.
- **Why Problematic:** A user clicking **Accept** on a stale signal after `ApprovalDeadlineUtc`, after `KillSwitchActive` is engaged, after `DailyLossLimit` is breached, after account disablement, or after `IntradaySquareOffTime` (`15:15 IST`) will still dispatch a live broker order.
- **Recommended Correction:**
  1. Reject stale approvals (`DateTime.UtcNow > approval.ApprovalDeadlineUtc`) unless explicitly configured as an extended manual window.
  2. Always run mandatory account/safety/risk checks (`KillSwitchActive`, `SystemKillSwitchActive`, `IsActive`, `DailyLossLimit`, `AvailableFunds`, `IntradaySquareOffTime`, quote staleness) inside `AcceptApprovalAsync` before creating/submitting an order. (Only strategy-toggle auto-order flags should be bypassed by manual accept, never hard risk/kill-switch limits.)
- **Severity:** **Critical**
- **Required Tests:** Unit tests verifying `AcceptApprovalAsync` fails when `KillSwitchActive = true`, when `DailyLossLimit` is breached, or after `ApprovalDeadlineUtc`.

---

### `AUD-003` — Option Budget & Risk-Sizing Math Violates `MaxOrderValue` and `MaxRiskPerTradePercent`
- **File & Method:**
  - `src/TradingPlatform.API/Services/MarketMonitorHostedService.cs` (`SelectBestInstrument`, `TryCreateStrategyApprovalAsync`)
- **Existing Behaviour:**
  1. `SelectBestInstrument` checks `var budgetOk = optionLtp <= maxOrderVal;` — comparing **1 unit** of option LTP (`₹111.20`) against `IntradayMaxOrderValue` (`₹40,000`) instead of **`optionLtp * lotSize`** (`₹111.20 × 500 = ₹55,600`).
  2. `TryCreateStrategyApprovalAsync` computes `var lots = Math.Max(1, Math.Min(lotsByValue, lotsByRisk));` — forcing `lots = 1` even when `lotsByValue == 0` or `lotsByRisk == 0`.
- **Why Problematic:** High-lot-value options (such as `BOSCHLTD26DEC2950PE` at `₹55,600/lot`) pass `SelectBestInstrument` and force a 1-lot order that breaches `IntradayMaxOrderValue` (`₹40,000`) and `MaxRiskPerTradePercent` (`1%`).
- **Recommended Correction:**
  1. Pass `lotSize` into `SelectBestInstrument` and check `optionLtp * lotSize <= maxOrderVal`.
  2. In `TryCreateStrategyApprovalAsync`, if `lotsByValue < 1` or `lotsByRisk < 1`, **skip order creation** (or fall back to Equity in `Auto` mode) instead of forcing `Math.Max(1, ...)`.
- **Severity:** **Critical**
- **Required Tests:** Unit tests for `SelectBestInstrument` and sizing where `optionLtp * lotSize > maxOrderVal` and where `riskPerLot > maxRiskAmt`.

---

### `AUD-004` — Global Time-of-Day Gate Conflicts with Strategy Windows & `PollHotWatchlist` Bypasses Holiday/Session Gates
- **File & Method:** `src/TradingPlatform.API/Services/MarketMonitorHostedService.cs` (`ExecuteAsync`, `PollHotWatchlistUntilNextScanAsync`)
- **Existing Behaviour:**
  1. The outer `IntradayTimeWindowEnabled` gate (`09:30–11:15` & `13:30–14:00 IST`) runs before strategy-specific windows, silently truncating `ORB5M` (`09:25–11:30` → effective `09:30–11:15`, missing the critical `09:25–09:30` candle) and `STRONG_BUY` (`09:25–14:45` → effective `09:30–11:15` & `13:30–14:00`).
  2. `PollHotWatchlistUntilNextScanAsync` only checks `Saturday/Sunday` and `09:15–15:20 IST`; it does **not** check `IsNseHoliday`, `IntradayTimeWindowEnabled`, or `KillSwitchActive` before polling/triggering.
- **Why Problematic:** `ORB5M` loses its intended opening window, and stale hot-watchlist items could poll or trigger on holidays or outside configured momentum windows.
- **Recommended Correction:** Separate the **global exchange session gate** (`09:15–15:30 IST`, trading calendar) from **per-strategy eligibility windows**, and enforce the same holiday/kill-switch/window checks inside `PollHotWatchlistUntilNextScanAsync`.
- **Severity:** **Critical**
- **Required Tests:** Unit tests for window boundary evaluation across `09:20`, `09:30`, `11:15`, `13:30`, `14:00`, and holidays.

---

### `AUD-005` — Incomplete NSE Holiday Calendar & Missing Market-Data Freshness Enforcement
- **File & Method:**
  - `src/TradingPlatform.API/Services/MarketMonitorHostedService.cs` (`IsNseHoliday`, `ExecuteAsync`)
  - `src/TradingPlatform.Infrastructure/Risk/RiskValidationService.cs` (`ValidateOrderAsync` line 191 `catch { }`)
- **Existing Behaviour:**
  1. `IsNseHoliday` hardcodes only 5 fixed dates (`Jan 26`, `May 1`, `Aug 15`, `Oct 2`, `Dec 25`), missing 12+ official NSE weekday holidays (e.g., Holi, Good Friday, Diwali, Eid, etc.), special sessions, Muhurat trading, and segment-specific hours.
  2. Freshness only checks whether NIFTY's latest bar **date** `< today`; a feed frozen for 20+ minutes mid-session still passes.
  3. `RiskValidationService` swallows `marketDataService.GetQuoteAsync` exceptions (`catch { }`), allowing orders to proceed without price reasonableness validation.
- **Why Problematic:** Risks trading on unscheduled/missed holidays, acting on stale/frozen quotes, and bypassing price-deviation protection when the market-data feed fails.
- **Recommended Correction:** Move the NSE calendar to a database-backed `ExchangeTradingCalendar` table, enforce explicit max-age thresholds (quote `<= 3s`, NIFTY `<= 5s`, OC `<= 10s`, completed 5m bars), and fail closed (`DATA_UNAVAILABLE`) when critical feeds are stale or unreachable.
- **Severity:** **Critical**
- **Required Tests:** Integration tests for holiday lookup, stale-quote rejection (`> 3s`), and fail-closed risk validation on quote fetch failure.

---

## High Issues

### `AUD-006` — `PollHotWatchlistUntilNextScanAsync` Triggers Live Trades on 2 LTP Ticks Without Candle Confirmation or Re-Checks
- **File & Method:** `src/TradingPlatform.API/Services/MarketMonitorHostedService.cs` (`PollHotWatchlistUntilNextScanAsync`)
- **Existing Behaviour:** Fires an `Instant 2.5s` buy approval as soon as 2 consecutive 2.5s LTP polls fall in `[TriggerPrice, MaxChasePrice]`, without waiting for a completed 5m candle close, without re-checking news, and without re-verifying `21-EMA` slope/VWAP.
- **Why Problematic:** A brief 5-second wick spike can trigger an entry and immediately reverse inside the same 5m bar.
- **Recommended Correction:** Require either completed 5m candle confirmation (or configurable opt-in flag for instant-tick mode in Paper only), validate quote age `<= 3s`, and re-check max chase + VWAP before order creation.
- **Severity:** **High**
- **Required Tests:** Unit tests verifying a transient 2-tick spike does not trigger when completed-candle confirmation is required.

---

### `AUD-007` — Single-Account Hardcoding in `MarketMonitorHostedService`
- **File & Method:** `src/TradingPlatform.API/Services/MarketMonitorHostedService.cs` (`ExecuteAsync`, `PollHotWatchlistUntilNextScanAsync`)
- **Existing Behaviour:** Uses `.OrderByDescending(...Zerodha).FirstOrDefaultAsync()`, monitoring only **one** active `TradingAccount` across all users/brokers.
- **Why Problematic:** Multi-user or multi-broker setups (e.g., Upstox + Zerodha, or Paper + Live) are silently ignored by the background monitor.
- **Recommended Correction:** Separate **signal generation** (market-wide, once per scan cycle) from **per-account risk/sizing/approval dispatch** across all active accounts with `TradingEnabled = true`.
- **Severity:** **High**
- **Required Tests:** Integration test with 2 active accounts verifying independent risk limits and approval creation per account.

---

### `AUD-008` — Uncontextualized OI Confirmation & Missing Liquidity/Spread Fail-Closed Checks
- **File & Method:**
  - `src/TradingPlatform.Infrastructure/AI/IndiaDayTraderService.cs` (`TryFetchUpstoxOptionChainAsync`, `TryFetchKiteOptionChainAsync`)
  - `src/india-day-trader-skill/india-scanner/option_chain.py` (`analyze`)
- **Existing Behaviour:**
  1. Classifies `PE Chg >= 1.25 * CE Chg` across all strikes as `BullishOiConfirmed` (and vice-versa for `PE`) without distinguishing long buildup from short covering/writing using price + OI + premium.
  2. `OptionLiquid` uses `atmCeOi >= 500 && atmCeVol >= 50` even for `PE` contracts, and passes when `atmCeSpreadPct == null` (`!atmCeSpreadPct.HasValue || ... <= 2.5m`).
- **Why Problematic:** Missing bid/ask quotes or wrong-side CE liquidity checks can allow illiquid PE options to pass.
- **Recommended Correction:** Classify OI into `BullishConfirmation`, `BearishConfirmation`, `Neutral`, `Conflicting`, or `UnavailableOrStale`; validate `CE` vs `PE` liquidity on the **actual selected contract**; and fail closed when bid/ask is missing or spread exceeds threshold.
- **Severity:** **High**
- **Required Tests:** Unit tests for OI classification states and PE liquidity/null-spread rejection.

---

### `AUD-009` — `ORB5M` Opening Gap vs Momentum Conflation, 15-Bar Volume Bias, and Incomplete Trigger Bar Fallback
- **File & Method:** `src/india-day-trader-skill/india-scanner/orb_15m.py` (`scan_symbol_orb`)
- **Existing Behaviour:**
  1. `or_gap_pct = (or_close - prev_close) / prev_close` conflates overnight gap (`(or_open - prev_close) / prev_close`) with first-5m momentum.
  2. `trigger_bar = post_or_bars[-2] if len(post_or_bars) >= 2 else post_or_bars[-1]` uses an **unclosed/incomplete** bar when `len(post_or_bars) == 1`.
  3. `avg_5m_vol` uses the trailing 15 bars (skewed by `09:15` spike) and has no ATR-normalized breakout distance or lower-circuit check.
- **Why Problematic:** Look-ahead/repainting risk on `post_or_bars[-1]` at `09:20–09:25`, hidden gap-and-fade setups, and no lower-circuit guard for `PE` entries.
- **Recommended Correction:** Require `len(post_or_bars) >= 2` (completed trigger candle only), track `opening_gap_pct` separately from `opening_momentum_pct`, add ATR-normalized extension + lower-circuit check, and support time-of-day relative volume.
- **Severity:** **High**
- **Required Tests:** Unit tests for incomplete-bar rejection (`len == 1`), gap vs momentum separation, and lower-circuit rejection.

---

### `AUD-010` — Risk & Execution Gaps: Capital Allocation Bug, Missing Portfolio Limits, No Broker Reconciliation, and Overbroad Duplicate Filter
- **File & Method:**
  - `src/TradingPlatform.Infrastructure/Risk/RiskValidationService.cs` (`ValidateOrderAsync`)
  - `src/TradingPlatform.Infrastructure/Orders/OrderService.cs` (`SubmitOrderAsync`)
  - `src/TradingPlatform.API/Services/MarketMonitorHostedService.cs` (`TryCreateStrategyApprovalAsync`)
- **Existing Behaviour:**
  1. `MaxCapitalAllocation` check (`orderValue > config.MaxCapitalAllocation`) ignores already-open deployed capital.
  2. Missing sector exposure, correlation exposure, and consecutive-loss limits.
  3. `OrderService.SubmitOrderAsync` catches broker dispatch exceptions and marks the order `OrderStatus.Error` without reconciling with the broker's order book first.
  4. `TryCreateStrategyApprovalAsync` blocks all strategies on `underlyingSymbol` if an earlier approval is `Expired` (`Status != Rejected`) and uses `p.Symbol.StartsWith(underlyingSymbol)` which collides on prefix symbols (e.g., `BAJAJ` / `BAJAJFINSV`).
- **Why Problematic:** Total deployed capital can exceed `MaxCapitalAllocation`, network timeouts can cause orphan positions or unsafe retries, and expired/prefix approvals suppress valid independent setups.
- **Recommended Correction:** Sum open exposure + `orderValue` against `MaxCapitalAllocation`, add consecutive-loss/sector/correlation checks, add `OrderStatus.Uncertain` + broker reconciliation before retry, and scope duplicate checks to active/open exposure per account without prefix collisions.
- **Severity:** **High**
- **Required Tests:** Unit/integration tests for cumulative capital check, uncertain-order reconciliation, and expired-approval cooldowns.

---

## Medium Issues

### `AUD-011` — `NIFTY` Regime `NEUTRAL` Forces `CE`-Only & Lacks Hysteresis / `NO_TRADE` State
- **File & Method:** `src/india-day-trader-skill/india-scanner/nifty_regime.py` (`fetch_nifty_regime`)
- **Existing Behaviour:** `NEUTRAL` (and feed-unavailable fallback!) sets `allowIntradayLongs = true`, forcing `CE`-only scanning even in sideways/choppy markets or when NIFTY data fails.
- **Recommended Correction:** Add `NO_TRADE` regime on unreliable/abnormal data, neutral two-way/stricter-confirmation handling, and hysteresis band to prevent rapid regime flipping.
- **Severity:** **Medium**
- **Required Tests:** Unit tests for `NO_TRADE` fallback and hysteresis transitions.

---

### `AUD-012` — `EMA21` Daily Trend Tolerance, Percentage vs ATR Distance, and Hardcoded `15/365` Expiry
- **File & Method:**
  - `src/india-day-trader-skill/india-scanner/premarket_ema21.py` (`check_uptrend`, `main`)
  - `src/india-day-trader-skill/india-scanner/option_chain.py` (`analyze`)
- **Existing Behaviour:** `d_ema21 >= d_ema50 * 0.995` permits bearish-crossed EMAs; pullback uses fixed `%` rather than ATR distance; `volume_bounce` mixes two non-equivalent averages; `option_chain.py` hardcodes `15.0 / 365.0` DTE.
- **Recommended Correction:** Separate `StrongBullish`/`MildBullish`/`Neutral`/`Bearish` daily regimes, add `(Spot - EMA21) / ATR(14)`, standardize volume confirmation, and use actual contract DTE.
- **Severity:** **Medium**
- **Required Tests:** Unit tests for ATR-normalized pullback distance and daily regime classification.

---

### `AUD-013` — `STRONG_BUY` Lacks Relative Strength, Max Extension Guard, and Scoring Framework
- **File & Method:** `src/TradingPlatform.API/Services/MarketMonitorHostedService.cs` (`ExecuteAsync` lines 492–560)
- **Existing Behaviour:** Uses binary thresholds (`1.0%–4.5%`, `VWAP`, `RSI`) without checking ATR/VWAP extension, relative strength vs NIFTY/sector, or overlap with `ORB5M`/`EMA21`.
- **Recommended Correction:** Refactor into a weighted scoring framework (`Momentum Confirmation Strategy`) with max VWAP/ATR extension guards and overlap telemetry.
- **Severity:** **Medium**
- **Required Tests:** Unit tests for scoring weights, extension rejection, and relative-strength calculation.

---

## Low Issues

### `AUD-014` — Stale `"2-second"` Log/Error Strings & Unobserved `Task.Run` Telegram Dispatches
- **File & Method:** `ApprovalTimeoutHostedService.cs`, `TradeApprovalService.cs`, `OrderService.cs`
- **Existing Behaviour:** Logs and error messages hardcode `"2-second"` even when `ApprovalDurationSeconds = 60`, and Telegram notifications use fire-and-forget `Task.Run` without audit/retry persistence.
- **Recommended Correction:** Parameterize log messages with actual configured duration and route notifications through a bounded background channel with failure logging.
- **Severity:** **Low**
- **Required Tests:** Unit test verifying notification queue/dispatch error logging.
