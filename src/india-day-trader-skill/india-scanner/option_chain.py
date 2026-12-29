#!/usr/bin/env python3
"""
Native Option Chain OI / PCR / Black-Scholes Greeks Analyzer.
Uses standard Python library only (no external packages).
Fetches NSE Option Chain when accessible and falls back gracefully to
Black-Scholes ATM CE Greeks using Yahoo spot & 20-day realized volatility.
"""
import argparse
import http.cookiejar
import json
import math
import urllib.request
from datetime import datetime, timezone


def norm_cdf(x):
    return 0.5 * (1.0 + math.erf(x / math.sqrt(2.0)))


def norm_pdf(x):
    return math.exp(-0.5 * x * x) / math.sqrt(2.0 * math.pi)


def black_scholes_call(spot, strike, t_years, r, sigma):
    if spot <= 0 or strike <= 0 or t_years <= 0 or sigma <= 0:
        return {"delta": 0.5, "theta": 0.0, "vega": 0.0, "theoreticalPrice": 0.0}
    sqrt_t = math.sqrt(t_years)
    d1 = (math.log(spot / strike) + (r + 0.5 * sigma * sigma) * t_years) / (sigma * sqrt_t)
    d2 = d1 - sigma * sqrt_t
    delta = norm_cdf(d1)
    theta_annual = -(spot * norm_pdf(d1) * sigma) / (2.0 * sqrt_t) - r * strike * math.exp(-r * t_years) * norm_cdf(d2)
    theta_per_day = theta_annual / 365.0
    vega = (spot * norm_pdf(d1) * sqrt_t) / 100.0
    price = spot * norm_cdf(d1) - strike * math.exp(-r * t_years) * norm_cdf(d2)
    return {
        "delta": round(delta, 3),
        "theta": round(theta_per_day, 2),
        "vega": round(vega, 2),
        "theoreticalPrice": round(price, 2),
    }


def fetch_yahoo_spot_and_rv(symbol):
    url = f"https://query1.finance.yahoo.com/v8/finance/chart/{symbol}.NS?interval=1d&range=1mo"
    headers = {"User-Agent": "Mozilla/5.0"}
    req = urllib.request.Request(url, headers=headers)
    with urllib.request.urlopen(req, timeout=6) as resp:
        data = json.loads(resp.read().decode("utf-8"))
    chart = data.get("chart", {}).get("result", [])
    if not chart:
        return 0.0, 0.25
    meta = chart[0].get("meta", {})
    spot = float(meta.get("regularMarketPrice") or 0.0)
    closes = [
        float(c)
        for c in chart[0].get("indicators", {}).get("quote", [{}])[0].get("close", [])
        if c is not None and c > 0
    ]
    if spot <= 0 and closes:
        spot = closes[-1]
    if len(closes) >= 5:
        rets = [math.log(closes[i] / closes[i - 1]) for i in range(1, len(closes))]
        mean = sum(rets) / len(rets)
        var = sum((x - mean) ** 2 for x in rets) / max(1, len(rets) - 1)
        rv = math.sqrt(var) * math.sqrt(252.0)
        rv = max(0.12, min(0.80, rv))
    else:
        rv = 0.24
    return spot, rv


def nearest_atm_strike(spot):
    if spot <= 0:
        return 0.0
    step = 10.0 if spot < 500 else (20.0 if spot < 1500 else (50.0 if spot < 4000 else 100.0))
    return round(spot / step) * step


def fetch_nse_option_chain(symbol):
    cj = http.cookiejar.CookieJar()
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(cj))
    headers = {
        "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36",
        "Accept": "application/json, text/plain, */*",
        "Accept-Language": "en-US,en;q=0.9",
        "Referer": "https://www.nseindia.com/option-chain",
    }
    opener.open(urllib.request.Request("https://www.nseindia.com", headers=headers), timeout=5).read()
    api_url = f"https://www.nseindia.com/api/option-chain-equities?symbol={symbol}"
    raw = opener.open(urllib.request.Request(api_url, headers=headers), timeout=6).read().decode("utf-8")
    return json.loads(raw)


def analyze(symbol, spot_override=0.0):
    symbol = symbol.strip().upper()
    spot = spot_override
    sigma = 0.25
    try:
        y_spot, y_rv = fetch_yahoo_spot_and_rv(symbol)
        if spot <= 0:
            spot = y_spot
        sigma = y_rv
    except Exception:
        pass

    atm = nearest_atm_strike(spot)
    pcr = None
    call_wall = None
    put_wall = None
    max_pain = None
    iv_pct = round(sigma * 100.0, 2)
    source = "black-scholes-fallback"
    has_resistance_wall = False

    try:
        oc = fetch_nse_option_chain(symbol)
        records = oc.get("records", {})
        data_rows = records.get("data", [])
        if spot <= 0:
            spot = float(records.get("underlyingValue") or 0.0)
            atm = nearest_atm_strike(spot)

        total_ce_oi = 0
        total_pe_oi = 0
        total_ce_chg_oi = 0
        total_pe_chg_oi = 0
        best_ce_oi = -1
        best_ce_chg_oi = 0
        best_pe_oi = -1
        atm_iv = None
        atm_ce_oi = 0
        atm_ce_chg_oi = 0
        atm_ce_vol = 0
        atm_ce_ltp = 0.0
        atm_ce_spread_pct = None
        strikes = []

        for row in data_rows:
            st = float(row.get("strikePrice") or 0.0)
            ce = row.get("CE") or {}
            pe = row.get("PE") or {}
            ce_oi = int(ce.get("openInterest") or 0)
            pe_oi = int(pe.get("openInterest") or 0)
            ce_chg = int(ce.get("changeinOpenInterest") or 0)
            pe_chg = int(pe.get("changeinOpenInterest") or 0)
            total_ce_oi += ce_oi
            total_pe_oi += pe_oi
            total_ce_chg_oi += ce_chg
            total_pe_chg_oi += pe_chg
            if st >= spot and ce_oi > best_ce_oi:
                best_ce_oi = ce_oi
                best_ce_chg_oi = ce_chg
                call_wall = st
            if st <= spot and pe_oi > best_pe_oi:
                best_pe_oi = pe_oi
                put_wall = st
            if abs(st - atm) < 0.01:
                if ce.get("impliedVolatility"):
                    atm_iv = float(ce.get("impliedVolatility"))
                atm_ce_oi = ce_oi
                atm_ce_chg_oi = ce_chg
                atm_ce_vol = int(ce.get("totalTradedVolume") or 0)
                atm_ce_ltp = float(ce.get("lastPrice") or 0.0)
                bid = float(ce.get("bidprice") or 0.0)
                ask = float(ce.get("askPrice") or 0.0)
                if ask > 0 and bid > 0 and ask >= bid:
                    atm_ce_spread_pct = round(((ask - bid) / ask) * 100.0, 2)
            strikes.append((st, ce_oi, pe_oi))

        if total_ce_oi > 0:
            pcr = round(total_pe_oi / total_ce_oi, 2)
            source = "nse-live"
        if atm_iv and atm_iv > 0:
            iv_pct = round(atm_iv, 2)
            sigma = atm_iv / 100.0
        if call_wall and spot > 0 and ((call_wall - spot) / spot) <= 0.006 and best_ce_oi > best_pe_oi * 1.8 and best_ce_chg_oi >= 0:
            has_resistance_wall = True
        if strikes:
            # Simple Max Pain approximation
            min_pain = None
            for test_st, _, _ in strikes:
                pain = sum(max(0.0, test_st - s) * ce_o + max(0.0, s - test_st) * pe_o for s, ce_o, pe_o in strikes)
                if min_pain is None or pain < min_pain:
                    min_pain = pain
                    max_pain = test_st
    except Exception:
        total_ce_chg_oi = 0
        total_pe_chg_oi = 0
        atm_ce_oi = 0
        atm_ce_chg_oi = 0
        atm_ce_vol = 0
        atm_ce_ltp = 0.0
        atm_ce_spread_pct = None

    # Approximate 12 trading days to monthly expiry (~15/365)
    greeks = black_scholes_call(spot, atm, 15.0 / 365.0, 0.065, sigma)
    live_or_bs_ltp = round(atm_ce_ltp if atm_ce_ltp > 0 else greeks["theoreticalPrice"], 2)
    chg_oi_pcr = round(total_pe_chg_oi / total_ce_chg_oi, 2) if total_ce_chg_oi > 0 else None
    bullish_oi_confirmed = (
        (total_pe_chg_oi > 0 and total_ce_chg_oi <= 0)
        or (total_pe_chg_oi > 0 and total_ce_chg_oi > 0 and total_pe_chg_oi >= total_ce_chg_oi * 1.25)
    )
    option_liquid = (
        source == "nse-live"
        and atm_ce_oi >= 500
        and atm_ce_vol >= 50
        and atm_ce_spread_pct is not None and atm_ce_spread_pct <= 2.5
    )
    return {
        "symbol": symbol,
        "spotPrice": round(spot, 2),
        "atmStrike": atm,
        "pcr": pcr,
        "callOiWall": call_wall,
        "putOiWall": put_wall,
        "maxPain": max_pain,
        "ivPercent": iv_pct,
        "delta": greeks["delta"],
        "thetaPerDay": greeks["theta"],
        "vega": greeks["vega"],
        "hasResistanceWall": has_resistance_wall,
        "totalCeChgOi": total_ce_chg_oi,
        "totalPeChgOi": total_pe_chg_oi,
        "chgOiPcr": chg_oi_pcr,
        "atmCeOi": atm_ce_oi,
        "atmCeChgOi": atm_ce_chg_oi,
        "atmCeVol": atm_ce_vol,
        "atmCeSpreadPct": atm_ce_spread_pct,
        "optionLtp": live_or_bs_ltp,
        "bullishOiConfirmed": bullish_oi_confirmed,
        "optionLiquid": option_liquid,
        "source": source,
        "timestamp": datetime.now(timezone.utc).isoformat(),
    }


def main():
    ap = argparse.ArgumentParser(description="Native Option Chain OI / PCR / Greeks Analyzer")
    ap.add_argument("symbol", help="NSE F&O Symbol")
    ap.add_argument("--spot", type=float, default=0.0, help="Optional spot price")
    ap.add_argument("--json", action="store_true", help="Output JSON")
    args = ap.parse_args()
    print(json.dumps(analyze(args.symbol, args.spot), indent=2))


if __name__ == "__main__":
    main()
