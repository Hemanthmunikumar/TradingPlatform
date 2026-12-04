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


def load_fo_universe(limit=50):
    candidates = [
        os.path.join(os.path.dirname(__file__), "..", "trader-in", "fo_list.txt"),
        os.path.join(os.getcwd(), "src", "india-day-trader-skill", "trader-in", "fo_list.txt"),
    ]
    for path in candidates:
        if os.path.exists(path):
            with open(path, "r", encoding="utf-8") as f:
                syms = [line.strip().upper() for line in f if line.strip() and not line.startswith("#")]
            if syms:
                return syms[:limit]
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
    sym, min_price, min_turnover, range_minutes = args_tuple
    headers = {"User-Agent": "Mozilla/5.0"}
    url = f"https://query1.finance.yahoo.com/v8/finance/chart/{sym}.NS?interval=5m&range=5d"
    try:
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

        bars = []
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

        if not or_bars or not post_or_bars:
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

        prev_close = float(meta.get("chartPreviousClose") or meta.get("previousClose") or day_bars[0][1])
        # True ORB breakout: price holding above OR High with recent 5m bar closing above OR High AND green on day
        recent_closed_above = any(b[4] > or_high for b in post_or_bars[-2:])
        if not (recent_closed_above and price > or_high and price > prev_close):
            return None

        all_closes = [b[4] for b in bars[-40:]]
        rsi = compute_rsi(all_closes, 14)
        if rsi < 52.0 or rsi > 78.0:
            return None

        return {
            "symbol": sym,
            "exchange": "NSE",
            "setups": [f"{range_minutes}m ORB > ₹{or_high:.2f}"],
            "or_high": round(or_high, 2),
            "or_low": round(or_low, 2),
            "price": price,
            "prev_close": round(prev_close, 2),
            "rsi": rsi,
            "volume": day_vol,
            "near_upper_circuit": False,
            "square_off": "15:12",
            "session_close": "15:15",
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
    ap.add_argument("--json", action="store_true")
    args = ap.parse_args()

    syms = [s.strip().upper() for s in args.symbols.split(",") if s.strip()] if args.symbols else load_fo_universe(limit=50)
    hits = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=10) as pool:
        for res in pool.map(scan_symbol_orb, [(s, args.min_price, args.min_turnover, args.range_minutes) for s in syms]):
            if res is not None:
                hits.append(res)

    hits.sort(key=lambda x: x["rsi"], reverse=True)
    print(json.dumps({"hits": hits}, indent=2))


if __name__ == "__main__":
    main()
