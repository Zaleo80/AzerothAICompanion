"""Development-only: pin Forever client map tables and prepare local map navigation assets."""
import csv
import hashlib
import io
import json
import pathlib
import os
import re
import time
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parents[1]
DEST = ROOT / "vendor/maps"
BUILD = "1.60.1.71139"


def fetch(url):
    if os.environ.get("AZEROTHAICOMPANION_MAP_HIERARCHY_SOURCES"):
        name = url.split("/")[-1].split("?")[0]
        if "/db2/" in url:
            name = url.split("/")[-2] + ".csv"
        return (pathlib.Path(os.environ["AZEROTHAICOMPANION_MAP_HIERARCHY_SOURCES"]) / name).read_bytes()
    with urllib.request.urlopen(url, timeout=60) as response:
        return response.read()


def prepare():
    sources = []
    tables = {}
    for name in ("UiMap", "UiMapAssignment"):
        url = f"https://wago.tools/db2/{name}/csv?build={BUILD}"
        raw = fetch(url)
        (DEST / f"{name}-{BUILD}.csv").write_bytes(raw)
        sources.append({"url": url, "sha256": hashlib.sha256(raw).hexdigest()})
        tables[name] = list(csv.DictReader(io.StringIO(raw.decode("utf-8-sig"))))
    maps = {int(row["ID"]): row for row in tables["UiMap"] if row["System"] == "0" and row["Type"] in ("1", "2", "3")}
    assignments = {}
    for row in tables["UiMapAssignment"]:
        assignments.setdefault(int(row["UiMapID"]), []).append(row)

    def rect(child, parent):
        # Client world X runs north, world Y runs west. UI coordinates run east/south.
        result = []
        for axis, lo, hi in ((1, "Region_1", "Region_4"), (0, "Region_0", "Region_3")):
            low, high = float(parent[lo]), float(parent[hi])
            ui_low, ui_high = float(parent[f"UiMin_{axis ^ 1}"]), float(parent[f"UiMax_{axis ^ 1}"])
            result.append((ui_low + (high - float(child[hi])) / (high - low) * (ui_high - ui_low),
                           ui_low + (high - float(child[lo])) / (high - low) * (ui_high - ui_low)))
        return {"left": result[0][0], "top": result[1][0], "width": result[0][1] - result[0][0], "height": result[1][1] - result[1][0]}

    rows = []
    for map_id, info in maps.items():
        parent_id = int(info["ParentUiMapID"])
        own = assignments.get(map_id, [])
        bounds = None
        if own:
            origin = own[0]
            # City maps are continent siblings in UiMap. Present them under their containing region.
            if info["Type"] == "3" and info["Flags"] == "0":
                candidates = []
                for region_id, region in maps.items():
                    if region["Type"] != "3" or region["Flags"] != "2" or int(region["ParentUiMapID"]) != parent_id:
                        continue
                    for target in assignments.get(region_id, []):
                        if target["MapID"] != origin["MapID"]:
                            continue
                        b = rect(origin, target)
                        if 0 <= b["left"] + b["width"] / 2 <= 1 and 0 <= b["top"] + b["height"] / 2 <= 1:
                            overlap = max(0, min(1, b["left"] + b["width"]) - max(0, b["left"])) * max(0, min(1, b["top"] + b["height"]) - max(0, b["top"]))
                            candidates.append((-overlap / (b["width"] * b["height"]), 1 / (b["width"] * b["height"]), region_id))
                if candidates:
                    parent_id = min(candidates)[2]
            for target in assignments.get(parent_id, []):
                if target["MapID"] == origin["MapID"]:
                    bounds = rect(origin, target)
                    break
        rows.append({"mapId": map_id, "parentMapId": parent_id or None, "name": info["Name_lang"], "bounds": bounds,
                     "kind": "City" if info["Type"] == "3" and info["Flags"] == "0" else {"1": "World", "2": "Continent", "3": "Region"}[info["Type"]]})

    # Fill artwork gaps from a current-build client extraction, retaining URL and checksum.
    page_url = "https://efficient.games/wowf/world-map"
    page = fetch(page_url).decode("utf-8")
    if "build 71139" not in page:
        raise ValueError("Reverify map artwork against the pinned client build")
    extracted = json.loads(re.search(r'<script type="application/json" id="world-map-maps">(.*?)</script>', page, re.S)[1])
    catalog = json.loads((DEST / "catalog.json").read_text(encoding="utf-8-sig"))
    known = {row["id"] for row in catalog}
    for row in extracted:
        if row["i"] in maps and row["i"] not in known:
            url = "https://efficient.games/game-maps/wow/" + row["f"]
            raw = fetch(url)
            if not raw.startswith(b"\xff\xd8") or (row["w"], row["h"]) != (1002, 668):
                raise ValueError("Unexpected map artwork format")
            (DEST / f'{row["i"]}.jpg').write_bytes(raw)
            catalog.append({"id": row["i"], "name": row["n"], "imageSource": url, "sourceUrl": page_url,
                            "artSha256": hashlib.sha256(raw).hexdigest(), "points": []})
    (DEST / "catalog.json").write_text(json.dumps(sorted(catalog, key=lambda row: row["name"]), indent=2, ensure_ascii=False), encoding="utf-8")
    manifest = {"clientKey": "Forever/1.60.1/71139", "observedAt": int(time.time()), "sources": sources, "maps": rows}
    (DEST / "hierarchy.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"Prepared {len(rows)} map relationships and {len(catalog)} map images for {BUILD}.")


if __name__ == "__main__":
    prepare()
