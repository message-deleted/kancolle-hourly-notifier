"""
KanColle Voice Line Downloader
--------------------------------
Uses the Fandom MediaWiki API to find and download OGG voice files
for a given ship directly from the CDN — no HTML parsing needed.

File naming conventions on the wiki:
  Hourly      : {ShipVariant}-00.ogg  ..  {ShipVariant}-23.ogg
  Secretary   : {ShipVariant}-Secretary_1.ogg, ...
  Idle        : {ShipVariant}-Idle_1.ogg, ...
  Introduction: {ShipVariant}-Introduction.ogg

Usage:
    pip install cloudscraper
    python download_voices.py              # downloads Yamato (default)
    python download_voices.py Kongou       # any other ship name
"""

import re
import sys
import time
from pathlib import Path

import cloudscraper

# ---------------------------------------------------------------------------
# Config
# ---------------------------------------------------------------------------
SHIP_NAME = sys.argv[1] if len(sys.argv) > 1 else "Yamato"
OUT_DIR   = Path(__file__).parent / "Resources" / "Audio" / SHIP_NAME
API_URL   = "https://kancolle.fandom.com/api.php"

scraper = cloudscraper.create_scraper()


# ---------------------------------------------------------------------------
# MediaWiki API
# ---------------------------------------------------------------------------

def query_files(prefix: str) -> list[dict]:
    """Return all wiki files whose name starts with *prefix*."""
    results = []
    params = {
        "action":   "query",
        "list":     "allimages",
        "aiprefix": prefix,
        "aiprop":   "url|mime",
        "ailimit":  "500",
        "format":   "json",
    }
    while True:
        resp = scraper.get(API_URL, params=params, timeout=30)
        resp.raise_for_status()
        data = resp.json()
        results.extend(data["query"]["allimages"])
        cont = data.get("continue", {}).get("aicontinue")
        if not cont:
            break
        params["aicontinue"] = cont
        time.sleep(0.3)
    return results


# ---------------------------------------------------------------------------
# Classification
# ---------------------------------------------------------------------------

# Hourly: ends with -{2 digits}.ogg  (e.g. Yamato_Kai-06.ogg)
_HOURLY_RE = re.compile(r'-(\d{2})\.ogg$', re.IGNORECASE)


def classify(name: str) -> tuple[str, int | None]:
    """
    Returns (category, hour_or_None).
    Categories: 'hourly', 'secretary', 'idle', 'introduction', 'other'
    """
    low = name.lower()
    if "secretary" in low:
        return "secretary", None
    if "idle" in low:
        return "idle", None
    if "introduction" in low:
        return "introduction", None
    m = _HOURLY_RE.search(name)
    if m:
        hour = int(m.group(1))
        if 0 <= hour <= 23:
            return "hourly", hour
    return "other", None


# ---------------------------------------------------------------------------
# Download
# ---------------------------------------------------------------------------

def download(url: str, dest: Path) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    resp = scraper.get(url, timeout=60, stream=True)
    resp.raise_for_status()
    with open(dest, "wb") as f:
        for chunk in resp.iter_content(8192):
            f.write(chunk)


# ---------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------

def main():
    print(f"Querying API for: {SHIP_NAME}* ...")
    all_files = query_files(SHIP_NAME)
    # Filter to OGG only
    all_files = [f for f in all_files if f["name"].lower().endswith(".ogg")]
    print(f"  → {len(all_files)} OGG file(s) found\n")

    if not all_files:
        print("No files found. Check the ship name matches the wiki exactly.")
        return

    hourly:       dict[int, dict] = {}
    secretary:    list[dict]      = []
    idle:         list[dict]      = []
    introduction: list[dict]      = []
    other:        list[dict]      = []

    for f in all_files:
        cat, hour = classify(f["name"])
        if cat == "hourly" and hour is not None:
            hourly.setdefault(hour, f)   # keep first match per hour
        elif cat == "secretary":
            secretary.append(f)
        elif cat == "idle":
            idle.append(f)
        elif cat == "introduction":
            introduction.append(f)
        else:
            other.append(f)

    print(f"  Hourly lines      : {len(hourly)}/24")
    print(f"  Secretary lines   : {len(secretary)}")
    print(f"  Idle lines        : {len(idle)}")
    print(f"  Introduction lines: {len(introduction)}")
    if other:
        print(f"  Other (skipped)   : {len(other)}")
    print()

    def save(files: list[dict], label: str):
        if not files:
            return
        print(f"--- {label} ---")
        for info in files:
            dest = OUT_DIR / info["name"]
            print(f"  {info['name']}")
            try:
                download(info["url"], dest)
                time.sleep(0.2)
            except Exception as e:
                print(f"    ERROR: {e}")

    # Hourly: save with original name (ShipManager matches by suffix)
    if hourly:
        print("--- Hourly lines ---")
        for hour in sorted(hourly):
            info = hourly[hour]
            dest = OUT_DIR / info["name"]
            print(f"  [{hour:02d}:00] {info['name']}")
            try:
                download(info["url"], dest)
                time.sleep(0.2)
            except Exception as e:
                print(f"    ERROR: {e}")

    save(secretary,    "Secretary lines")
    save(idle,         "Idle lines")
    save(introduction, "Introduction lines")
    # save(other, "Introduction lines")

    missing = [h for h in range(24) if h not in hourly]
    if missing:
        print(f"\nMissing hourly: {missing}")

    print(f"\nDone → {OUT_DIR}")


if __name__ == "__main__":
    main()
