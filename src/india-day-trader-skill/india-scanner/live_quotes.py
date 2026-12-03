#!/usr/bin/env python3
"""
Real-time NSE Quote & Technical Indicator Fetcher (Yahoo Finance v8).
Replaces hardcoded BaseStockPrices for AI Multi-Model analysis.
Standard library only.
"""
import argparse
import concurrent.futures
import json
import math
import urllib.request
from datetime import datetime, timezone


def compute_ema(values, period):
    if not values:
        return 0.0
    k = 2.0 / (period + 1)
    ema = values[0]
    for v in values[1:]:
        ema = v * k + ema * (1.0 - k)
    return ema


def compute_rsi(closes, period=14):
    if len(closes) < period + 1:
        return 50.0
    gains, losses = [], []
    for i in range(1, len(closes)):
        diff = closes[i] - closes[i - 1]
        gains.append(max(diff, 0.0))
        losses.append(max(-diff, 0.0))
    avg_gain = sum(gains[:period]) / period
    avg_loss = sum(losses[:period]) / period
    for i in range(period, len(gains)):
        avg_gain = (avg_gain * (period - 1) + gains[i]) / period
        avg_loss = (avg_loss * (period - 1) + losses[i]) / period
    if avg_loss == 0:
        return 75.0 if avg_gain > 0 else 50.0
    rs = avg_gain / avg_loss
    return round(100.0 - (100.0 / (1.0 + rs)), 2)


def fetch_symbol_metrics(symbol):
    sym = symbol.strip().upper()
    headers = {"User-Agent": "Mozilla/5.0"}
    try:
        # Daily 1y bars for EMA20, EMA50, EMA200, RSI14, avg volume
        url_1d = f"https://query1.finance.yahoo.com/v8/finance/chart/{sym}.NS?interval=1d&range=1y"
        req = urllib.request.Request(url_1d, headers=headers)
        with urllib.request.urlopen(req, timeout=7) as resp:
            data = json.loads(resp.read().decode("utf-8"))
        chart = data.get("chart", {}).get("result", [])
        if not chart:
            return None
        meta = chart[0].get("meta", {})
        price = float(meta.get("regularMarketPrice") or 0.0)
        q = chart[0].get("indicators", {}).get("quote", [{}])[0]
        closes = [float(c) for c in (q.get("close") or []) if c is not None]
        vols = [int(v) for v in (q.get("volume") or []) if v is not None]
        vol = int(meta.get("regularMarketVolume") or (vols[-1] if vols else 0))
        if price <= 0 and closes:
            price = closes[-1]
        prev_close = float(closes[-2]) if len(closes) >= 2 else float(meta.get("previousClose") or price)
        chg_pct = round(((price - prev_close) / prev_close) * 100.0, 2) if prev_close > 0 else 0.0

        ema20 = round(compute_ema(closes[-60:], 20), 2) if closes else price
        ema50 = round(compute_ema(closes[-120:], 50), 2) if closes else price
        ema200 = round(compute_ema(closes, 200), 2) if closes else price
        rsi14 = compute_rsi(closes[-60:], 14) if closes else 50.0
        avg_vol = sum(vols[-21:-1]) / max(1, len(vols[-21:-1])) if len(vols) >= 5 else max(1, vol)
        vol_ratio = round(vol / max(1.0, avg_vol), 2)

        mkt_ts = meta.get("regularMarketTime")
        ts_iso = (
            datetime.fromtimestamp(int(mkt_ts), tz=timezone.utc).isoformat()
            if mkt_ts
            else datetime.now(timezone.utc).isoformat()
        )

        return {
            "symbol": sym,
            "name": meta.get("shortName") or meta.get("longName") or sym,
            "price": round(price, 2),
            "prevClose": round(prev_close, 2),
            "changePercent": chg_pct,
            "ema20": ema20,
            "ema50": ema50,
            "ema200": ema200,
            "vwap": round((price + ema20) / 2.0, 2),
            "rsi14": rsi14,
            "volume": vol,
            "volumeRatio": vol_ratio,
            "timestamp": ts_iso,
        }
    except Exception:
        return None


def main():
    ap = argparse.ArgumentParser(description="Live NSE Quotes & Technicals")
    ap.add_argument("--symbols", required=True, help="Comma-separated NSE symbols")
    ap.add_argument("--json", action="store_true")
    args = ap.parse_args()
    syms = [s.strip().upper() for s in args.symbols.split(",") if s.strip()]
    results = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        for res in pool.map(fetch_symbol_metrics, syms):
            if res is not None:
                results.append(res)
    print(json.dumps({"items": results}, indent=2))


if __name__ == "__main__":
    main()
