# StrikeSutra — Architecture & Implementation Roadmap

**Baseline:** Commit `edd07d8` | **Audit Reference:** [STRATEGY_AUDIT.md](./STRATEGY_AUDIT.md)

> [!NOTE]
> All changes below are **proposed** and gated behind feature flags with **Paper Trading as the default**. Live trading behavior will not be modified until approved.

---

## Target Architecture (Unified Signal → Risk → Execution Pipeline)

```
Market Data & Calendar (Asia/Kolkata session, freshness <= 3s/5s/10s)
   ├── ORB5M Scanner (completed bars, gap vs momentum, ATR, TOD rel-vol)
   ├── EMA21 Scanner (daily regime, ATR distance, completed 5m confirmation)
   └── Momentum Confirmation (formerly STRONG_BUY; weighted score + RS)
          │
          ▼
Signal Normalization & Deduplication (direction, confidence, entry/SL/target)
          │
          ▼
Market Regime & Portfolio Risk Engine (per-account, capital/sector/loss limits)
          │
          ▼
Instrument Selection & OI Context (actual contract liquidity, bid/ask, DTE)
          │
          ▼
Single-Owner Approval & Execution State Machine (atomic claim, risk re-check, broker reconciliation)
```

---

## Prioritized Rollout Plan

### Phase A — Critical (`P0`) Safety, Calendar & Execution Fixes
1. **Single-Owner Atomic Approval Sweeper (`AUD-001`):**
   - Disable `ApprovalTimeoutHostedService` in API (keep `ApprovalTimeoutProcessor` in Worker only, or use atomic PostgreSQL `UPDATE ... RETURNING` claim) + unique index on `TradingOrders(PendingTradeApprovalId)`.
2. **Mandatory Risk & Staleness Gate in `AcceptApprovalAsync` (`AUD-002`):**
   - Enforce `ApprovalDeadlineUtc` and run `IRiskValidationService` before creating/submitting orders on manual accept.
3. **Fix Option Lot-Value & Risk Sizing (`AUD-003`):**
   - Check `optionLtp * lotSize <= IntradayMaxOrderValue` in `SelectBestInstrument` and skip (never force `Math.Max(1, ...)`) when `lotsByValue < 1` or `lotsByRisk < 1`.
4. **Separate Global Session Gate from Strategy Windows + `PollHotWatchlist` Guard (`AUD-004`):**
   - Global session `09:15–15:30 IST` + trading calendar; per-strategy windows (`ORB5M` `09:20–11:15`, `EMA21` `09:30–11:15` & `13:30–14:15`, `Momentum` `09:30–11:15` & `13:30–14:30`).
   - Enforce holiday, kill-switch, and window checks inside `PollHotWatchlistUntilNextScanAsync`.
5. **Database-Backed NSE Trading Calendar & Data Freshness (`AUD-005`):**
   - Replace 5-date hardcoded `IsNseHoliday` with `ExchangeTradingCalendar` (all 2026+ NSE equity/derivatives holidays, Muhurat, special sessions).
   - Fail closed (`DATA_UNAVAILABLE`) when quote age `> 3s`, NIFTY `> 5s`, or option chain `> 10s`.

### Phase B — High (`P1`) Strategy, OI, Risk & Backtesting Upgrades
1. **Multi-Account Support & Broker Reconciliation (`AUD-007`, `AUD-010`):**
   - Iterate all active `TradingEnabled` accounts; add `OrderStatus.Uncertain` and broker order-book reconciliation before any retry; fix cumulative `MaxCapitalAllocation` check and add consecutive-loss / sector exposure limits.
2. **HotWatchlist Completed-Candle Confirmation (`AUD-006`):**
   - Feature-flag `RequireCompletedCandleForHotWatch` (default `true` for Live) so 2-tick spikes don't trigger unconfirmed orders.
3. **ORB5M & EMA21 Quantitative Refinements (`AUD-009`, `AUD-012`):**
   - `ORB5M`: Separate `OpeningGap%` from `OpeningMomentum%`, require completed trigger candle (`len >= 2`), add ATR-normalized extension, lower-circuit check, and TOD relative volume.
   - `EMA21`: 4-state daily trend, `(Spot - EMA21) / ATR(14)` pullback distance, standardized volume confirmation, actual contract DTE.
4. **Contextual OI Classification & Contract Liquidity (`AUD-008`):**
   - Classify OI as `BullishConfirmation` / `BearishConfirmation` / `Neutral` / `Conflicting` / `UnavailableOrStale`; check liquidity on the actual `CE`/`PE` contract; fail closed when bid/ask spread is missing.
5. **Unified Backtesting & Walk-Forward Framework (Phase 7):**
   - Point-in-time F&O universe, realistic slippage + STT/brokerage/stamp duty, out-of-sample & walk-forward splits, capturing Win Rate, Expectancy, Profit Factor, Max Drawdown, Consecutive Losses, and Strategy Correlation.

### Phase C — Medium/Low (`P2`) Regime, Scoring & Telemetry
1. **NIFTY Regime Hysteresis & `NO_TRADE` State (`AUD-011`)**
2. **Momentum Confirmation (`STRONG_BUY`) Scoring & Relative Strength (`AUD-013`)**
3. **Notification Queue & Accurate Duration Logging (`AUD-014`)**

---

## Proposed Database & Configuration Changes

### Database Migrations (Additive, Backward-Compatible)
1. **`exchange_trading_calendar` table:** `(id, exchange, segment, trading_date, session_type, market_open_ist, market_close_ist, is_holiday, description)`.
2. **`pending_trade_approvals`:** Add `claimed_by`, `claimed_at_utc`, `row_version` (concurrency token) for atomic timeout processing.
3. **`trading_orders`:** Add unique filtered index on `pending_trade_approval_id` (`WHERE pending_trade_approval_id IS NOT NULL`) and `OrderStatus.Uncertain`.
4. **`account_configurations`:** Add `max_consecutive_losses`, `max_sector_exposure_percent`, `require_completed_candle_hot_watch`, `neutral_regime_policy`, and feature flags (`use_db_trading_calendar`, `enable_momentum_scoring`).
5. **`strategy_audit_logs` / `signal_evaluations`:** Persist rejected/skipped signals and regime/freshness snapshots for out-of-sample analysis.

### Migration Strategy
- **Step 1:** Deploy additive DB migrations + `exchange_trading_calendar` seed data with feature flags `false` (zero behavior change).
- **Step 2:** Enable `P0` safety flags (`AtomicApprovalClaim`, `AcceptRiskRevalidation`, `OptionLotBudgetGuard`, `DbTradingCalendar`, `FreshnessGate`) in **Paper mode** and verify for 3–5 sessions.
- **Step 3:** Roll out `P1` strategy/OI improvements behind per-strategy feature flags, benchmark against the backtester, and compare independent vs combined strategy expectancy before enabling any live auto-execution.
