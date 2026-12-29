#!/usr/bin/env python3
"""
Real 15-Minute Opening Range Breakout (ORB) Scanner for NSE F&O Stocks.
Builds 09:15-09:30 IST opening range from today's (or most recent trading day's)
5m bars and detects stocks whose latest completed 5m candle closed above ORB High.
Standard library only.
"""
import argparse
import concurrent.futures
import json
import os
import urllib.request
from datetime import datetime, timedelta, timezone

IST = timezone(timedelta(hours=5, minutes=30))


def load_fo_universe(limit=0):
    candidates = [
        os.path.join(os.path.dirname(__file__), "..", "trader-in", "fo_list.txt"),
        os.path.join(os.getcwd(), "src", "india-day-trader-skill", "trader-in", "fo_list.txt"),
    ]
    for path in candidates:
        if os.path.exists(path):
            with open(path, "r", encoding="utf-8") as f:
                syms = [line.strip().upper() for line in f if line.strip() and not line.startswith("#")]
            if syms:
                return syms[:limit] if limit and limit > 0 else syms
    return ["RELIANCE", "TCS", "INFY", "HDFCBANK", "ICICIBANK", "SBIN", "ABB", "LT", "AXISBANK", "BEL", "HAL"]


def compute_rsi(closes, period=14):
    if len(closes) < period + 1:
        return 50.0
    gains, losses = [], []
    for i in range(1, len(closes)):
        d = closes[i] - closes[i - 1]
        gains.append(max(d, 0.0))
        losses.append(max(-d, 0.0))
    ag = sum(gains[:period]) / period
    al = sum(losses[:period]) / period
    for i in range(period, len(gains)):
        ag = (ag * (period - 1) + gains[i]) / period
        al = (al * (period - 1) + losses[i]) / period
    if al == 0:
        return 70.0
    return round(100.0 - (100.0 / (1.0 + ag / al)), 1)


def scan_symbol_orb(args_tuple):
    sym, min_price, min_turnover, range_minutes, side = args_tuple
    is_bearish = str(side).strip().upper() == "BEARISH"
    opt_type = "PE" if is_bearish else "CE"
    try:
        bars = []
        prev_close = 0.0
        # Prefer Upstox live 5m intraday candles when UPSTOX_ACCESS_TOKEN is present
        try:
            import upstox_data as ud
            bars, prev_close = ud.fetch_5m_bars(sym, days_back=5)
        except Exception:
            bars, prev_close = [], 0.0

        meta = {}
        if not bars:
            headers = {"User-Agent": "Mozilla/5.0"}
            url = f"https://query1.finance.yahoo.com/v8/finance/chart/{sym}.NS?interval=5m&range=5d"
            req = urllib.request.Request(url, headers=headers)
            with urllib.request.urlopen(req, timeout=6) as resp:
                data = json.loads(resp.read().decode("utf-8"))
            chart = data.get("chart", {}).get("result", [])
            if not chart:
                return None
            meta = chart[0].get("meta", {})
            timestamps = chart[0].get("timestamp") or []
            q = chart[0].get("indicators", {}).get("quote", [{}])[0]
            opens = q.get("open") or []
            highs = q.get("high") or []
            lows = q.get("low") or []
            closes = q.get("close") or []
            vols = q.get("volume") or []

            for ts, o, h, l, c, v in zip(timestamps, opens, highs, lows, closes, vols):
                if None in (o, h, l, c):
                    continue
                dt_ist = datetime.fromtimestamp(int(ts), tz=IST)
                bars.append((dt_ist, float(o), float(h), float(l), float(c), int(v or 0)))

        if len(bars) < 10:
            return None

        latest_day = bars[-1][0].date()
        day_bars = [b for b in bars if b[0].date() == latest_day]
        # Opening Range: 09:15 to 09:15 + range_minutes (default 5m: 09:15-09:20 IST)
        or_end_min = 15 + range_minutes
        or_bars = [b for b in day_bars if (b[0].hour == 9 and 15 <= b[0].minute < or_end_min)]
        post_or_bars = [b for b in day_bars if (b[0].hour > 9 or (b[0].hour == 9 and b[0].minute >= or_end_min))]

        if not or_bars or len(post_or_bars) < 2:
            return None

        or_high = max(b[2] for b in or_bars)
        or_low = min(b[3] for b in or_bars)
        last_bar = post_or_bars[-1]
        price = round(last_bar[4], 2)
        if price < min_price:
            return None

        day_vol = sum(b[5] for b in day_bars)
        if price * day_vol < min_turnover:
            return None

        if prev_close <= 0:
            prior_bars = [b for b in bars if b[0].date() < latest_day]
            prior_close = prior_bars[-1][4] if prior_bars else 0.0
            prev_close = float(meta.get("previousClose") or prior_close or meta.get("chartPreviousClose") or day_bars[0][1])

        # Separate overnight Opening Gap vs First-5m Momentum (5m ORB only)
        if prev_close > 0:
            or_open = or_bars[0][1]
            or_close = or_bars[-1][4]
            opening_gap_pct = (or_open - prev_close) / prev_close
            opening_momentum_pct = (or_close - prev_close) / prev_close
            if abs(opening_gap_pct) > 0.02:
                return None
            if is_bearish:
                if not (-0.012 <= opening_momentum_pct <= -0.0027):
                    return None
            else:
                if not (0.0027 <= opening_momentum_pct <= 0.012):
                    return None

        # Compute intraday VWAP from today's 5m bars
        tpv = sum(((b[2] + b[3] + b[4]) / 3.0) * b[5] for b in day_bars if b[5] > 0)
        tot_v = sum(b[5] for b in day_bars if b[5] > 0)
        vwap = (tpv / tot_v) if tot_v > 0 else 0.0

        # Always use the latest COMPLETED 5m candle (never repaint on unclosed bar)
        trigger_bar = post_or_bars[-2]
        t_open, t_high, t_low, t_close, t_vol = trigger_bar[1], trigger_bar[2], trigger_bar[3], trigger_bar[4], trigger_bar[5]

        candle_range = max(t_high - t_low, 0.0)
        non_zero_vols = [b[5] for b in day_bars[-15:] if b[5] > 0]
        avg_5m_vol = (sum(non_zero_vols) / len(non_zero_vols)) if non_zero_vols else 0.0
        vol_surge_ok = avg_5m_vol <= 0 or t_vol >= (avg_5m_vol * 1.1)

        all_closes = [b[4] for b in bars[-40:]]
        rsi = compute_rsi(all_closes, 14)

        if is_bearish:
            lower_wick_ok = candle_range <= 0.0 or ((t_close - t_low) <= 0.35 * candle_range)
            ext_pct = ((or_low - price) / or_low) if or_low > 0 else 0.0
            vwap_ok = vwap <= 0 or price <= vwap
            if not (t_close < t_open and t_close < or_low and price < or_low and price < prev_close and lower_wick_ok and vol_surge_ok and vwap_ok):
                return None
            if ext_pct < 0.001 or ext_pct > 0.008:
                return None
        else:
            upper_wick_ok = candle_range <= 0.0 or ((t_high - t_close) <= 0.35 * candle_range)
            ext_pct = ((price - or_high) / or_high) if or_high > 0 else 0.0
            vwap_ok = vwap <= 0 or price >= vwap
            if not (t_close > t_open and t_close > or_high and price > or_high and price > prev_close and upper_wick_ok and vol_surge_ok and vwap_ok):
                return None
            if ext_pct < 0.001 or ext_pct > 0.008:
                return None

        # Best-value ATM Option pricing
        step = 5.0 if price < 250 else (10.0 if price < 500 else (20.0 if price < 1000 else (50.0 if price < 2500 else (100.0 if price < 5000 else 250.0))))
        strike = round(price / step) * step
        strike_int = int(strike) if float(strike).is_integer() else strike
        expiry_tag = datetime.now(timezone.utc).strftime("%y%b").upper()
        atm_label = f"{strike_int} {opt_type}"
        option_symbol = f"{sym}{expiry_tag}{strike_int}{opt_type}"
        option_ltp = round(max(price * 0.028, 5.0), 2)
        total_ce_chg_oi = 0
        total_pe_chg_oi = 0
        call_oi_wall = None
        bullish_oi_confirmed = False
        oi_source = "black-scholes-fallback"
        try:
            import option_chain as oc_mod
            oc_data = oc_mod.analyze(sym, price)
            iv_dec = max((oc_data.get("ivPercent") or 24.0) / 100.0, 0.12)
            strike_val = float(oc_data.get("atmStrike") or strike)
            bs = oc_mod.black_scholes_call(price, strike_val, 15.0 / 365.0, 0.065, iv_dec)
            if oc_data.get("optionLtp") and float(oc_data["optionLtp"]) > 1.0:
                option_ltp = round(float(oc_data["optionLtp"]), 2)
            elif bs.get("theoreticalPrice", 0) > 1.0:
                option_ltp = round(float(bs["theoreticalPrice"]), 2)
            s_int = int(strike_val) if float(strike_val).is_integer() else strike_val
            atm_label = f"{s_int} {opt_type} (Δ {oc_data.get('delta', 0.5):.2f})"
            option_symbol = f"{sym}{expiry_tag}{s_int}{opt_type}"
            total_ce_chg_oi = int(oc_data.get("totalCeChgOi") or 0)
            total_pe_chg_oi = int(oc_data.get("totalPeChgOi") or 0)
            call_oi_wall = oc_data.get("callOiWall")
            bullish_oi_confirmed = bool(oc_data.get("bullishOiConfirmed"))
            oi_source = oc_data.get("source") or "black-scholes-fallback"
        except Exception:
            pass

        return {
            "symbol": sym,
            "exchange": "NSE",
            "setups": [f"{range_minutes}m ORB < ₹{or_low:.2f} (PE)"] if is_bearish else [f"{range_minutes}m ORB > ₹{or_high:.2f}"],
            "or_high": round(or_high, 2),
            "or_low": round(or_low, 2),
            "price": price,
            "prev_close": round(prev_close, 2),
            "rsi": rsi,
            "volume": day_vol,
            "near_upper_circuit": False,
            "square_off": "15:12",
            "session_close": "15:15",
            "suggested_atm_option": atm_label,
            "option_symbol": option_symbol,
            "option_ltp": option_ltp,
            "option_sl": round(option_ltp * 0.90, 2),
            "option_target": round(option_ltp * 1.20, 2),
            "total_ce_chg_oi": total_ce_chg_oi,
            "total_pe_chg_oi": total_pe_chg_oi,
            "call_oi_wall": call_oi_wall,
            "bullish_oi_confirmed": bullish_oi_confirmed,
            "oi_source": oi_source,
            "timestamp": last_bar[0].astimezone(timezone.utc).isoformat(),
        }
    except Exception:
        return None


def main():
    ap = argparse.ArgumentParser(description="Real 5-Minute Opening Range Breakout Scanner")
    ap.add_argument("--symbols", type=str, default="")
    ap.add_argument("--min-price", type=int, default=300)
    ap.add_argument("--min-turnover", type=int, default=50000000)
    ap.add_argument("--range-minutes", type=int, default=5)
    ap.add_argument("--side", type=str, default="BULLISH", help="BULLISH (CE) or BEARISH (PE)")
    ap.add_argument("--json", action="store_true")
    args = ap.parse_args()

    syms = [s.strip().upper() for s in args.symbols.split(",") if s.strip()] if args.symbols else load_fo_universe(limit=0)
    hits = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=10) as pool:
        for res in pool.map(scan_symbol_orb, [(s, args.min_price, args.min_turnover, args.range_minutes, args.side) for s in syms]):
            if res is not None:
                hits.append(res)

    hits.sort(key=lambda x: x["rsi"], reverse=True)
    print(json.dumps({"hits": hits}, indent=2))


if __name__ == "__main__":
    main()
