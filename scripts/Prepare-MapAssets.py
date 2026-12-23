"""Development-only asset preparation. Runtime uses embedded JPEG/JSON, without Python/network access.

Usage: python scripts/Prepare-MapAssets.py (requires Pillow 12.0.0 in the development environment).
Public reference art/data: https://undying.app/zones. Original game artwork belongs to Blizzard.
"""
import concurrent.futures
import hashlib
import io
import json
import pathlib
import re
import urllib.request
import os
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[1]
DEST = ROOT / "vendor" / "maps"
DEST.mkdir(parents=True, exist_ok=True)
ARTWORK_OVERRIDES = {row["id"]: row for row in json.loads(
    (DEST / "artwork-overrides.json").read_text(encoding="utf-8"))["maps"]}


def fetch(url):
    source = os.environ.get("AZEROTHAICOMPANION_MAP_SOURCES")
    if source:
        relative = "index.html" if url == "https://undying.app/zones" else url.rsplit("/", 1)[1]
        if "/zones/" in url:
            relative += ".html"
        return (pathlib.Path(source) / relative).read_bytes()
    with urllib.request.urlopen(url, timeout=30) as response:
        return response.read()


def prepare_artwork(map_id, image_url, source_url):
    override = ARTWORK_OVERRIDES.get(map_id)
    if override:
        image_url, source_url = override["imageSource"], override["sourceUrl"]
    raw = fetch(image_url)
    image = Image.open(io.BytesIO(raw))
    if image.size != (1002, 668):
        raise ValueError("Unexpected coordinate map dimensions: " + image_url)
    target = DEST / f"{map_id}.jpg"
    if override:
        if image.format != "JPEG" or hashlib.sha256(raw).hexdigest() != override["artSha256"]:
            raise ValueError("Reviewed replacement artwork changed: " + image_url)
        target.write_bytes(raw)
    else:
        image.convert("RGB").save(target, quality=94)
    return {"imageSource": image_url, "sourceUrl": source_url,
            "artSha256": hashlib.sha256(target.read_bytes()).hexdigest()}


def prepare(slug):
    url = "https://undying.app/zones/" + slug
    html = fetch(url).decode("utf-8")
    match = re.search(r'/maps/(\d+)\.webp', html)
    if not match:
        return None
    map_id = int(match[1])
    data = None
    name_match = None
    for chunk in re.findall(r'self\.__next_f\.push\(\[1,("(?:[^"\\]|\\.)*")\]\)', html):
        text = json.loads(chunk)
        marker = text.find('"pois":[')
        if marker >= 0:
            data, _ = json.JSONDecoder().raw_decode(text[marker + len('"pois":'):])
            name_match = re.search(r'"id":' + str(map_id) + r',"name":("(?:[^"\\]|\\.)*")', text)
            if name_match:
                name = json.loads(name_match[1])
                break
    if data is None or not name_match:
        raise ValueError("Reference POI data format changed: " + url)
    image_url = f"https://undying.app/maps/{map_id}.webp"
    artwork = prepare_artwork(map_id, image_url, url)
    points = []
    for index, point in enumerate(data):
        position = point.get("pos")
        if not position or len(position) != 2 or not all(0 <= p <= 100 for p in position):
            continue
        kind = point.get("kind", "landmark")
        # TaxiNodes in map tables do not establish an available public flight service.
        # Runtime overlays the separately reviewed flight catalogue instead.
        if kind in ("flight", "flightpoint"):
            continue
        category = {"dungeon": "Dungeon",
                    "raid": "Dungeon", "entrance": "Dungeon"}.get(kind, "Landmark")
        points.append({"id": f"reference:{map_id}:{index}", "mapId": map_id,
                       "name": point["name"], "category": category,
                       "x": position[0] / 100, "y": position[1] / 100,
                       "source": "Forever reference · Undying", "sourceUrl": url,
                       "notes": ("Approximate area center, not an exact spawn. " if point.get("approx") else "Published map reference. ")
                                + ("Entrance reference; access and group requirements need confirmation." if category == "Dungeon"
                                   else "Named place or area; current NPC/resource availability is not observed."),
                       "referenceRecord": str(point.get("src", "Published map data")), "personal": False})
    return {"id": map_id, "name": name, **artwork, "points": points}


if __name__ == "__main__":
    index = fetch("https://undying.app/zones").decode("utf-8")
    slugs = sorted(set(re.findall(r'href="/zones/([a-z0-9-]+)"', index)))
    if not slugs:
        raise ValueError("No zone pages found")
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        maps = [result for result in pool.map(prepare, slugs) if result]
    for map_id, name in {1453: "Stormwind City", 1454: "Orgrimmar", 1455: "Ironforge",
                         1456: "Thunder Bluff", 1457: "Darnassus", 1458: "Undercity", 1450: "Moonglade"}.items():
        image_url = f"https://undying.app/maps/{map_id}.webp"
        maps.append({"id": map_id, "name": name, "points": [],
                     **prepare_artwork(map_id, image_url, "https://undying.app/zones")})
    maps.sort(key=lambda m: m["name"])
    if not any(m["id"] == 1432 for m in maps):
        raise ValueError("Loch Modan reference is required")
    (DEST / "catalog.json").write_text(json.dumps(maps, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"Prepared {len(maps)} Forever reference maps and {sum(len(m['points']) for m in maps)} POIs.")
