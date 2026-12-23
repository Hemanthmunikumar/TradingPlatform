#!/usr/bin/env python3
"""
NIFTY 50 Market-Regime Analyzer (^NSEI)
Uses standard Python library only. Checks NIFTY 50 trend, 5m 21-EMA, and % change.
"""
import argparse
import json
import urllib.request
from datetime import datetime, timezone


def compute_ema(values, period=21):
    if not values:
        return 0.0
    k = 2.0 / (period + 1)
    ema = values[0]
    for v in values[1:]:
        ema = v * k + ema * (1.0 - k)
    return ema


def fetch_nifty_regime():
    # Try Upstox live 5m intraday candles first (when UPSTOX_ACCESS_TOKEN is provided)
    try:
        import upstox_data as ud
        u_bars, u_prev = ud.fetch_5m_bars("NIFTY 50", days_back=4)
        if u_bars:
            price = round(u_bars[-1][4], 2)
            prev_close = round(u_prev, 2) if u_prev > 0 else price
            closes = [b[4] for b in u_bars]
            ema21 = round(compute_ema(closes[-40:], 21), 2)
            chg_pct = round(((price - prev_close) / prev_close) * 100.0, 2) if prev_close > 0 else 0.0
            ts_iso = u_bars[-1][0].astimezone(timezone.utc).isoformat()
            if chg_pct <= -0.40 or (chg_pct <= -0.20 and price < ema21):
                regime, allow_intraday = "BEARISH", False
                summary = f"NIFTY 50 is bearish ({chg_pct:+.2f}%, below 5m 21-EMA {ema21}). Intraday longs paused."
            elif chg_pct >= 0.15 and price >= ema21:
                regime, allow_intraday = "BULLISH", True
                summary = f"NIFTY 50 is bullish ({chg_pct:+.2f}%, above 5m 21-EMA {ema21}). Favorable for longs."
            else:
                regime, allow_intraday = "NEUTRAL", True
                summary = f"NIFTY 50 is neutral ({chg_pct:+.2f}%, 5m 21-EMA {ema21}). Selective setups allowed."
            return {
                "symbol": "NIFTY 50",
                "price": price,
                "prevClose": prev_close,
                "changePercent": chg_pct,
                "ema21": ema21,
                "regime": regime,
                "allowIntradayLongs": allow_intraday,
                "summary": summary,
                "timestamp": ts_iso,
            }
    except Exception:
        pass

    url = "https://query1.finance.yahoo.com/v8/finance/chart/%5ENSEI?interval=5m&range=2d"
    headers = {
        "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36"
    }
    try:
        req = urllib.request.Request(url, headers=headers)
        with urllib.request.urlopen(req, timeout=8) as resp:
            data = json.loads(resp.read().decode("utf-8"))
        chart = data.get("chart", {}).get("result", [])
        if not chart:
            raise ValueError("Empty chart result")
        meta = chart[0].get("meta", {})
        price = float(meta.get("regularMarketPrice") or 0.0)
        prev_close = float(meta.get("previousClose") or meta.get("chartPreviousClose") or 0.0)
        closes = [
            float(c)
            for c in chart[0].get("indicators", {}).get("quote", [{}])[0].get("close", [])
            if c is not None
        ]
        if price <= 0 and closes:
            price = closes[-1]
        ema21 = round(compute_ema(closes[-40:] if closes else [price], 21), 2)
        chg_pct = round(((price - prev_close) / prev_close) * 100.0, 2) if prev_close > 0 else 0.0

        mkt_ts = meta.get("regularMarketTime")
        ts_iso = (
            datetime.fromtimestamp(int(mkt_ts), tz=timezone.utc).isoformat()
            if mkt_ts
            else datetime.now(timezone.utc).isoformat()
        )

        if chg_pct <= -0.40 or (chg_pct <= -0.20 and price < ema21):
            regime = "BEARISH"
            allow_intraday = False
            summary = f"NIFTY 50 is bearish ({chg_pct:+.2f}%, below 5m 21-EMA {ema21}). Intraday longs paused."
        elif chg_pct >= 0.15 and price >= ema21:
            regime = "BULLISH"
            allow_intraday = True
            summary = f"NIFTY 50 is bullish ({chg_pct:+.2f}%, above 5m 21-EMA {ema21}). Favorable for longs."
        else:
            regime = "NEUTRAL"
            allow_intraday = True
            summary = f"NIFTY 50 is neutral ({chg_pct:+.2f}%, 5m 21-EMA {ema21}). Selective setups allowed."

        return {
            "symbol": "NIFTY 50",
            "price": round(price, 2),
            "prevClose": round(prev_close, 2),
            "changePercent": chg_pct,
            "ema21": ema21,
            "regime": regime,
            "allowIntradayLongs": allow_intraday,
            "summary": summary,
            "timestamp": ts_iso,
        }
    except Exception as exc:
        return {
            "symbol": "NIFTY 50",
            "price": 0.0,
            "prevClose": 0.0,
            "changePercent": 0.0,
            "ema21": 0.0,
            "regime": "NEUTRAL",
            "allowIntradayLongs": True,
            "summary": f"NIFTY regime feed unavailable ({exc}); defaulting to Neutral.",
            "timestamp": datetime.now(timezone.utc).isoformat(),
        }


def main():
    ap = argparse.ArgumentParser(description="NIFTY 50 Market-Regime Analyzer")
    ap.add_argument("--json", action="store_true", help="Output JSON")
    ap.parse_args()
    res = fetch_nifty_regime()
    print(json.dumps(res, indent=2))


if __name__ == "__main__":
    main()
