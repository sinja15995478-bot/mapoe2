#!/usr/bin/env python3
"""
ExilePulse Automated PoE2 Market Price Updater
- Uses configured league and falls back to index-state only if unset
- Pulls live exchange prices (Currency, Fragments, Runes, SoulCores, Omens, DistilledEmotions)
- Updates data/currencies.json, data/stash_prices.json, and data/manifest.json cleanly
- Uses only Python 3 standard library (zero pip dependencies)
"""
import datetime
import math
from pathlib import Path
import json
import os
import urllib.parse
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA_DIR = os.path.join(ROOT, "data")
USER_AGENT = "ExilePulse-PriceBot/0.7.0 (https://github.com/sinja15995478-bot/mapoe2)"

EXCHANGE_TYPES = [
    "Currency",
    "Fragments",
    "Runes",
    "SoulCores",
    "Ritual",
    "Delirium",
    "Breach",
    "Essences",
    "Expedition",
]


def fetch_json(url, timeout=12):
    req = urllib.request.Request(
        url,
        headers={
            "User-Agent": USER_AGENT,
            "Accept": "application/json",
        },
    )
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return json.loads(resp.read().decode("utf-8"))


def detect_active_league():
    try:
        idx = fetch_json("https://poe.ninja/poe2/api/data/index-state")
        leagues = idx.get("economyLeagues") or []
        for lg in leagues:
            if not lg.get("hardcore") and not lg.get("isPrivate") and lg.get("indexed"):
                name = lg.get("name") or lg.get("displayName")
                if name:
                    return name
        for lg in leagues:
            if not lg.get("hardcore") and not lg.get("isPrivate"):
                name = lg.get("name") or lg.get("displayName")
                if name:
                    return name
    except Exception as exc:
        print(f"[WARN] Could not detect active league: {exc}")
    raise RuntimeError("League unavailable; previous snapshot retained.")


def fetch_all_exchange_prices(league):
    """Returns (divine_to_exalted, price_map_by_name_lower)"""
    div_to_ex = None
    price_map = {}

    for ex_type in EXCHANGE_TYPES:
        url = (
            "https://poe.ninja/poe2/api/economy/exchange/current/overview?"
            + urllib.parse.urlencode({"league": league, "type": ex_type})
        )
        try:
            payload = fetch_json(url)
        except Exception as exc:
            if ex_type == "Currency":
                raise RuntimeError("Currency unavailable; no files changed") from exc
            print(f"[WARN] Skipping {ex_type}: {exc}")
            continue

        core = payload.get("core") or {}
        rates = core.get("rates") or {}
        if ex_type == "Currency" and rates.get("exalted"):
            div_to_ex = float(rates["exalted"])

        if not div_to_ex or not math.isfinite(div_to_ex) or div_to_ex <= 0:
            raise RuntimeError("Currency quote unavailable; previous snapshot retained.")
        effective_div_to_ex = div_to_ex
        id_to_item = {}
        for item in payload.get("items") or []:
            if item.get("id"):
                id_to_item[item["id"]] = item

        for line in payload.get("lines") or []:
            lid = line.get("id")
            item = id_to_item.get(lid)
            if not item or not item.get("name"):
                continue
            primary_val = line.get("primaryValue")
            if primary_val is None:
                continue
            ex_val = round(float(primary_val) * effective_div_to_ex, 2)
            if not math.isfinite(ex_val) or ex_val <= 0:
                continue
            spark = line.get("sparkline") or {}
            change = round(float(spark.get("totalChange") or 0.0), 1)
            raw_pts = [p for p in (spark.get("data") or []) if isinstance(p, (int, float))]
            price_map[item["name"].strip().lower()] = {
                "exaltedValue": ex_val,
                "change24h": change,
                "sparkPct": raw_pts,
            }

    if div_to_ex and div_to_ex > 0:
        price_map["divine orb"] = {"exaltedValue": round(div_to_ex, 2), "change24h": 0.0, "sparkPct": []}
        price_map["exalted orb"] = {"exaltedValue": 1.0, "change24h": 0.0, "sparkPct": []}

    return div_to_ex, price_map


def build_sparkline(current_val, pct_list, existing):
    if pct_list and len(pct_list) >= 2:
        pts = []
        tail = pct_list[-7:]
        last_pct = tail[-1]
        base = current_val / max(0.1, (1.0 + last_pct / 100.0))
        for p in tail:
            pts.append(round(max(0.01, base * (1.0 + p / 100.0)), 2))
        if len(pts) >= 2:
            pts[-1] = round(current_val, 2)
            return pts
    arr = list(existing or [current_val] * 6)
    arr.append(round(current_val, 2))
    return arr[-7:]


def main():
    kst = datetime.timezone(datetime.timedelta(hours=9))
    now_iso = datetime.datetime.now(kst).strftime("%Y-%m-%dT%H:%M:%S+09:00")
    date_tag = datetime.datetime.now(kst).strftime("%Y%m%d")

    manifest_path = Path(DATA_DIR) / "manifest.json"
    local_manifest = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    league = local_manifest.get("league") or detect_active_league()
    print(f"[INFO] Active PoE2 League: {league}")

    div_to_ex, price_map = fetch_all_exchange_prices(league)
    print(f"[INFO] Fetched {len(price_map)} live market items (Divine={div_to_ex} Ex)")
    if not price_map:
        print("[WARN] No live items fetched; keeping existing snapshot intact.")
        return

    # 1. Update data/currencies.json
    curr_path = os.path.join(DATA_DIR, "currencies.json")
    with open(curr_path, "r", encoding="utf-8") as f:
        curr_data = json.load(f)

    if div_to_ex and div_to_ex > 0:
        curr_data["divineToExalted"] = round(div_to_ex, 2)
    curr_data["updatedAt"] = now_iso

    updated_curr = 0
    for rate in curr_data.get("rates") or []:
        name_en = (rate.get("nameEn") or "").strip().lower()
        live = price_map.get(name_en)
        if live:
            val = live["exaltedValue"]
            rate["updatedAt"] = now_iso
            rate["exaltedValue"] = val
            rate["change24h"] = live["change24h"]
            rate["sparkline"] = build_sparkline(val, live["sparkPct"], rate.get("sparkline"))
            updated_curr += 1

    # 2. Update data/stash_prices.json
    stash_path = os.path.join(DATA_DIR, "stash_prices.json")
    with open(stash_path, "r", encoding="utf-8") as f:
        stash_data = json.load(f)

    updated_stash = 0
    for item in stash_data.get("items") or []:
        name_en = (item.get("nameEn") or "").strip().lower()
        live = price_map.get(name_en)
        if live:
            item["updatedAt"] = now_iso
            item["exaltedValue"] = live["exaltedValue"]
            updated_stash += 1

    # 3. Update data/manifest.json
    man_path = os.path.join(DATA_DIR, "manifest.json")
    with open(man_path, "r", encoding="utf-8") as f:
        man_data = json.load(f)

    base_ver = (man_data.get("dataVersion") or "0.7.0").split("-")[0]
    man_data["dataVersion"] = f"{base_ver}-{date_tag}"
    man_data["league"] = league
    man_data["updatedAt"] = now_iso

    if updated_curr < 2 or updated_stash < 2:
        raise RuntimeError("Insufficient market data; previous snapshot retained.")
    curr_data["retainedCount"] = len(curr_data["rates"]) - updated_curr
    stash_data["retainedCount"] = len(stash_data["items"]) - updated_stash
    curr_data["retainedStashCount"] = stash_data["retainedCount"]
    files = [(Path(p), d) for p,d in [(curr_path,curr_data),(stash_path,stash_data),(man_path,man_data)]]
    for path, obj in files:
        path.with_suffix(".tmp").write_text(json.dumps(obj, ensure_ascii=False, indent=2, allow_nan=False)+"\n", encoding="utf-8")
        path.with_suffix(".bak").write_bytes(path.read_bytes())
    try:
        for path, _ in files:
            os.replace(path.with_suffix(".tmp"), path)
    except OSError:
        for path, _ in files:
            os.replace(path.with_suffix(".bak"), path)
        raise
    print(f"[INFO] Retained previous values for {stash_data['retainedCount']} stash items and {curr_data['retainedCount']} currencies")
    print(f"[DONE] Updated {updated_curr} currencies and {updated_stash} stash catalog items for '{league}'.")


if __name__ == "__main__":
    main()
