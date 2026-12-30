"""Extend the offline Forever instance catalogue with verified native floor tiles."""

import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import re
import zipfile

from PIL import Image


BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
COMMIT = "9e8f3b382160c4a702b3152ed41575167cf05c3f"
REPOSITORY = "https://github.com/Checkov23/ForeverDungeonRoutes"
ARCHIVE_HASH = "d63c510742335da4079432325e7da2e834c63bb6533e022d6549c79b9b460df1"
TABLE_HASH = "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def prepare(snapshot, map_table, native_tiles, output):
    table_raw = map_table.read_bytes()
    if digest(table_raw) != TABLE_HASH or digest(snapshot.read_bytes()) != ARCHIVE_HASH:
        raise ValueError("Unexpected Forever source revision")
    maps = csv.DictReader(io.StringIO(table_raw.decode("utf-8-sig")))
    identity, = (row for row in maps if row["ID"] == "33")
    name = identity["MapName_lang"]
    if name != "Shadowfang Keep" or identity["InstanceType"] != "1":
        raise ValueError("Unexpected Shadowfang Keep map identity")

    slug = "shadowfang-keep"
    catalogue_path = output / "instance-catalog.json"
    sources_path = output / "instance-sources.json"
    catalogue = json.loads(catalogue_path.read_bytes())
    sources = json.loads(sources_path.read_bytes())
    base_floors = [row["instance"] for row in catalogue if row["instance"]["slug"] == slug
                   and row["instance"]["floor"] <= 3]
    if sorted(row["floor"] for row in base_floors) != [1, 2, 3] or any(
        row["gameMapId"] != 33 or row["parentMapId"] != 1421 for row in base_floors
    ):
        raise ValueError("Unexpected fallback atlas identity")
    existing = {row["id"]: row for row in catalogue}
    entries, images, tile_records = [], {}, []
    with zipfile.ZipFile(snapshot) as archive:
        prefix = f"ForeverDungeonRoutes-{COMMIT}/ForeverDungeonRoutes/"
        dungeons = archive.read(prefix + "Data/Dungeons.lua").decode()
        floors_raw = archive.read(prefix + "Data/Floors.lua")
        floors = floors_raw.decode()
        display = archive.read(prefix + "MapView.lua")
        row = re.search(r'key = "shadowfang", instanceID = 33, floors = \{ ([0-9, ]+) \}', dungeons)
        if row is None or b"local MAP_W, MAP_H = 1002, 668" not in display:
            raise ValueError("Unexpected published floor list or crop")
        floor_ids = [int(value) for value in row[1].split(",")]
        if floor_ids != list(range(310, 317)):
            raise ValueError("Unexpected source floor identities")

        for number, source_id in enumerate(floor_ids, 1):
            if number <= 3:
                continue
            row = re.search(rf'\[{source_id}\] = \{{ name = "([^"]+)"[^\n]+\n'
                            r'\s*tiles = \{ ([0-9, ]+) \} \}', floors)
            if row is None:
                raise ValueError(f"Missing floor texture grid {source_id}")
            label = row[1]
            tile_ids = [int(value) for value in row[2].split(",")]
            if len(tile_ids) != 12:
                raise ValueError(f"Unexpected tile count for {source_id}")
            canvas = Image.new("RGB", (1024, 768))
            tiles = []
            for index, tile_id in enumerate(tile_ids):
                raw = (native_tiles / f"{tile_id}.blp").read_bytes()
                if raw != archive.read(prefix + f"tiles/{tile_id}.blp"):
                    raise ValueError(f"Native tile differs from the published tile {tile_id}")
                with Image.open(io.BytesIO(raw)) as tile:
                    if tile.format != "BLP" or tile.size != (256, 256):
                        raise ValueError(f"Invalid floor texture {tile_id}")
                    canvas.paste(tile.convert("RGB"), (index % 4 * 256, index // 4 * 256))
                tiles.append({"fileDataId": tile_id, "sha256": digest(raw)})
            image = io.BytesIO()
            canvas.crop((0, 0, 1002, 668)).save(image, "JPEG", quality=94)
            jpeg = image.getvalue()
            display_id = 1_000_000_000 + int.from_bytes(
                hashlib.sha256(f"{slug}:{number}".encode()).digest()[:4], "big") % 900_000_000
            previous = existing.get(display_id)
            if previous is not None and (previous["instance"]["slug"], previous["instance"]["floor"],
                                         previous["instance"].get("sourceBuild")) != (slug, number, BUILD):
                raise ValueError(f"Display ID collision for {source_id}")
            images[display_id] = jpeg
            tile_records.append({"displayMapId": display_id, "addonFloorId": source_id, "tiles": tiles})
            entries.append({
                "id": display_id, "name": f"Dungeon · {name} — {label}",
                "imageSource": f"{REPOSITORY}/blob/{COMMIT}/ForeverDungeonRoutes/Data/Floors.lua",
                "sourceUrl": f"{REPOSITORY}/tree/{COMMIT}", "artSha256": digest(jpeg), "points": [],
                "instance": {"slug": slug, "name": name, "kind": "Dungeon", "gameMapId": 33,
                             "parentMapId": 1421, "floor": number, "floorName": label,
                             "clientKey": CLIENT, "sourceBuild": BUILD},
            })

    provenance = [
        {"url": entries[0]["sourceUrl"], "sha256": ARCHIVE_HASH, "clientKey": CLIENT, "observedOn": "2026-12-26"},
        {"url": entries[0]["imageSource"], "sha256": digest(floors_raw), "clientKey": CLIENT, "observedOn": "2026-12-26"},
        {"url": f"https://wago.tools/db2/Map/csv?build={BUILD}", "sha256": TABLE_HASH, "clientKey": CLIENT,
         "observedOn": "2026-12-26"},
    ]
    source_urls = {row["url"] for row in provenance}
    sources["sources"] = [row for row in sources["sources"] if row["url"] not in source_urls] + provenance
    sources["nativeFloorSnapshot"] = {"clientKey": CLIENT, "gameMapId": 33, "floors": tile_records}
    sources["gaps"] = [row for row in sources["gaps"] if row["instance"] != name or row["floor"] != 4]
    for display_id, jpeg in images.items():
        (output / f"{display_id}.jpg").write_bytes(jpeg)
    catalogue = [row for row in catalogue if row["id"] not in images] + entries
    catalogue_path.write_text(json.dumps(sorted(catalogue, key=lambda row: row["name"]), indent=2, ensure_ascii=False),
                              encoding="utf-8", newline="\r\n")
    sources_path.write_text(json.dumps(sources, indent=2, ensure_ascii=False), encoding="utf-8", newline="\r\n")
    print(f"Prepared {len(images)} native Shadowfang Keep floors.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("snapshot", type=Path)
    parser.add_argument("map_table", type=Path)
    parser.add_argument("native_tiles", type=Path)
    parser.add_argument("--output", type=Path, default=VENDOR)
    args = parser.parse_args()
    prepare(args.snapshot, args.map_table, args.native_tiles, args.output)
