#!/usr/bin/env python3
"""
Shared Upstox v2 Intraday 5m Candle helper for StrikeSutra scanners.
Uses UPSTOX_ACCESS_TOKEN env var (passed securely by C# backend).
Caches NSE.json.gz underlying_key map daily in /tmp so lookups take <20ms.
Returns ([], 0.0) if token is missing/expired so callers can fall back cleanly.
"""
import gzip
import json
import os
import tempfile
import urllib.parse
import urllib.request
from datetime import datetime, timedelta, timezone

IST = timezone(timedelta(hours=5, minutes=30))
UA = "Mozilla/5.0 (compatible; StrikeSutra/1.0)"
INDEX_KEYS = {
    "NIFTY": "NSE_INDEX|Nifty 50",
    "NIFTY 50": "NSE_INDEX|Nifty 50",
    "^NSEI": "NSE_INDEX|Nifty 50",
    "BANKNIFTY": "NSE_INDEX|Nifty Bank",
    "^NSEBANK": "NSE_INDEX|Nifty Bank",
}

_MEM_MAP = None
_MEM_DAY = None


def get_token() -> str:
    return (os.environ.get("UPSTOX_ACCESS_TOKEN") or "").strip()


def _load_key_map() -> dict:
    global _MEM_MAP, _MEM_DAY
    today = datetime.now(IST).strftime("%Y%m%d")
    if _MEM_MAP is not None and _MEM_DAY == today:
        return _MEM_MAP

    cache_path = os.path.join(tempfile.gettempdir(), f"upstox_eq_keys_{today}.json")
    if os.path.isfile(cache_path):
        try:
            with open(cache_path, "r", encoding="utf-8") as f:
                _MEM_MAP = json.load(f)
                _MEM_DAY = today
                return _MEM_MAP
        except Exception:
            pass

    try:
        req = urllib.request.Request(
            "https://assets.upstox.com/market-quote/instruments/exchange/NSE.json.gz",
            headers={"User-Agent": UA},
        )
        with urllib.request.urlopen(req, timeout=20) as resp:
            raw = gzip.decompress(resp.read())
        items = json.loads(raw)
        key_map = {}
        for it in items:
            if it.get("segment") == "NSE_FO" and it.get("instrument_type") in ("CE", "PE"):
                sym = (it.get("asset_symbol") or "").upper()
                uk = it.get("underlying_key")
                if sym and uk and sym not in key_map:
                    key_map[sym] = uk
        if key_map:
            try:
                with open(cache_path, "w", encoding="utf-8") as f:
                    json.dump(key_map, f)
            except Exception:
                pass
            _MEM_MAP = key_map
            _MEM_DAY = today
            return key_map
    except Exception:
        pass
    return {}


def get_instrument_key(symbol: str) -> str | None:
    s = (symbol or "").strip().upper()
    if s in INDEX_KEYS:
        return INDEX_KEYS[s]
    return _load_key_map().get(s)


def _fetch_candles(url: str, token: str, timeout: int = 8) -> list:
    req = urllib.request.Request(
        url,
        headers={
            "Accept": "application/json",
            "Authorization": f"Bearer {token}",
            "User-Agent": UA,
        },
    )
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        data = json.loads(resp.read().decode("utf-8"))
    return (data.get("data") or {}).get("candles") or []


def fetch_5m_bars(symbol: str, days_back: int = 5):
    """
    Returns (bars, prev_close) where bars is sorted ascending:
      [(dt_ist, open, high, low, close, volume), ...]
    """
    token = get_token()
    if not token:
        return [], 0.0
    inst_key = get_instrument_key(symbol)
    if not inst_key:
        return [], 0.0

    enc_key = urllib.parse.quote(inst_key, safe="")
    now_ist = datetime.now(IST)
    today_date = now_ist.date()
    from_date = (today_date - timedelta(days=days_back)).isoformat()
    to_date = today_date.isoformat()

    raw = []
    try:
        raw.extend(_fetch_candles(f"https://api.upstox.com/v2/historical-candle/{enc_key}/5minute/{to_date}/{from_date}", token))
    except Exception:
        pass
    try:
        raw.extend(_fetch_candles(f"https://api.upstox.com/v2/historical-candle/intraday/{enc_key}/5minute", token))
    except Exception:
        pass

    if not raw:
        return [], 0.0

    by_ts = {}
    for row in raw:
        if len(row) < 6:
            continue
        ts_str = row[0]
        try:
            dt = datetime.fromisoformat(ts_str.replace("Z", "+00:00")).astimezone(IST)
        except Exception:
            continue
        by_ts[dt] = (dt, float(row[1]), float(row[2]), float(row[3]), float(row[4]), int(row[5] or 0))

    bars = [by_ts[k] for k in sorted(by_ts.keys())]
    if not bars:
        return [], 0.0

    latest_day = bars[-1][0].date()
    prior_bars = [b for b in bars if b[0].date() < latest_day]
    prev_close = prior_bars[-1][4] if prior_bars else bars[0][1]
    return bars, prev_close
