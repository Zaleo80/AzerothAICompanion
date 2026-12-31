"""Add verified Blackrock Spire floor art to the Forever dungeon previews."""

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
REVISION = "9e8f3b382160c4a702b3152ed41575167cf05c3f"
ARCHIVE_HASH = "d63c510742335da4079432325e7da2e834c63bb6533e022d6549c79b9b460df1"
MAP_HASH = "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887"
RECEIPT_HASH = "e8664813cbc4109ea6b31fdcbdd1225122a2efb3c8efbb95f769f30ff53e15ca"
STADIUM_RECEIPT_HASH = "53f830ef0af316600aa5c8c906260b5e60905c0bef3e20fce155943bffcfa16b"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def read_spire(snapshot, map_table, tiles, stadium_tiles):
    source = snapshot.read_bytes()
    table = map_table.read_bytes()
    review = (tiles / "download-receipt.json").read_bytes()
    if (digest(source), digest(table), digest(review)) != (ARCHIVE_HASH, MAP_HASH, RECEIPT_HASH):
        raise ValueError("Unexpected Forever source revision")
    physical, = (row for row in csv.DictReader(io.StringIO(table.decode("utf-8-sig"))) if row["ID"] == "229")
    if physical["WdtFileDataID"] != "780175" or physical["InstanceType"] != "1":
        raise ValueError("Unexpected Blackrock Spire identity")
    receipt = json.loads(review)
    floor_ids = list(range(250, 256))
    if (receipt["build"] != BUILD or receipt["addonRevision"] != ARCHIVE_HASH or
            [row["floorId"] for row in receipt["floors"]] != floor_ids):
        raise ValueError("Unexpected original tile receipt")
    catalogue = json.loads((VENDOR / "instance-catalog.json").read_bytes())
    maps = {row["id"]: row for row in catalogue if row["instance"]["slug"] == "blackrock-spire"}
    if maps.keys() != {floor["displayId"] for floor in receipt["floors"]}:
        raise ValueError("Unexpected Lower Blackrock Spire atlas floors")
    floors = [(floor, tiles) for floor in receipt["floors"]]
    if stadium_tiles is not None:
        stadium_review = (stadium_tiles / "download-receipt.json").read_bytes()
        if digest(stadium_review) != STADIUM_RECEIPT_HASH:
            raise ValueError("Unexpected Blackrock Stadium receipt")
        stadium = json.loads(stadium_review)
        if (stadium["build"], stadium["addonRevision"], stadium["floorId"]) != (BUILD, ARCHIVE_HASH, 1002297):
            raise ValueError("Unexpected Blackrock Stadium source floor")
        upper = json.loads((VENDOR / "native-spire-floors.json").read_bytes())
        stadium_map, = (row for row in upper["maps"] if row["id"] == stadium["displayId"])
        if (stadium_map["instance"]["slug"], stadium_map["instance"]["clientKey"]) != ("upper-blackrock-spire", CLIENT):
            raise ValueError("Unexpected Upper Blackrock Spire atlas floor")
        maps[stadium_map["id"]] = stadium_map
        floors.append((stadium, stadium_tiles))

    charts, pictures = [], {}
    prefix = f"ForeverDungeonRoutes-{REVISION}/ForeverDungeonRoutes/"
    with zipfile.ZipFile(io.BytesIO(source)) as archive:
        dungeons = archive.read(prefix + "Data/Dungeons.lua").decode()
        floor_data = archive.read(prefix + "Data/Floors.lua")
        if not re.search(r'key = "lowerblackrock", instanceID = 229, floors = \{ 250, 251, 252, 253, 254, 255 \}', dungeons):
            raise ValueError("Unexpected published floor sequence")
        if stadium_tiles is not None and not re.search(
            r'key = "upperblackrock", instanceID = 229, floors = \{ 1002295, 1002296, 1002297 \}', dungeons
        ):
            raise ValueError("Unexpected published Upper Blackrock Spire floor sequence")
        if b"local MAP_W, MAP_H = 1002, 668" not in archive.read(prefix + "MapView.lua"):
            raise ValueError("Unexpected published floor crop")

        for floor, tile_directory in floors:
            source_id, map_id, label = (floor[key] for key in ("floorId", "displayId", "name"))
            instance = maps[map_id]["instance"]
            if (instance["parentMapId"], instance["gameMapId"], instance["floorName"]) != (1427, 229, label):
                raise ValueError(f"Unexpected atlas identity for {label}")
            match = re.search(rf'\[{source_id}\] = \{{ name = "([^"]+)"[^\n]+\n\s*tiles = \{{ ([0-9, ]+) \}}',
                              floor_data.decode())
            files = [row["fileId"] for row in floor["tiles"]]
            if match is None or match[1] != label or len(files) != 12 or files != [int(n) for n in match[2].split(",")]:
                raise ValueError(f"Unexpected native tile grid for {label}")

            with Image.new("RGB", (1024, 768)) as full:
                for index, tile in enumerate(floor["tiles"]):
                    filename = f"{tile['fileId']}.blp"
                    raw = (tile_directory / filename).read_bytes()
                    if digest(raw) != tile["sha256"] or raw != archive.read(prefix + "tiles/" + filename):
                        raise ValueError(f"Unverified native image {filename}")
                    with Image.open(io.BytesIO(raw)) as image:
                        if image.size != (256, 256):
                            raise ValueError(f"Unexpected native image size {filename}")
                        full.paste(image.convert("RGB"), (index % 4 * 256, index // 4 * 256))
                with full.crop((0, 0, 1002, 668)) as image:
                    jpg = io.BytesIO()
                    image.save(jpg, format="JPEG", quality=94, subsampling=0)
            picture = jpg.getvalue()
            pictures[f"instance-section-{map_id}-{source_id}.jpg"] = picture
            charts.append({
                "areaId": 17804, "parentMapId": 1427, "name": label, "sha256": digest(picture),
                "instanceGameMapId": 229, "instanceFloor": instance["floor"], "instanceMapId": map_id,
                "sourceFloor": source_id, "clientFloorArtwork": True, "tiles": floor["tiles"],
            })
    sources = [
        {"url": f"https://github.com/Checkov23/ForeverDungeonRoutes/blob/{REVISION}/ForeverDungeonRoutes/Data/Floors.lua",
         "sha256": digest(floor_data)},
        {"url": f"https://codeload.github.com/Checkov23/ForeverDungeonRoutes/zip/{REVISION}", "sha256": ARCHIVE_HASH},
        {"url": f"https://wago.tools/db2/Map/csv?build={BUILD}", "sha256": MAP_HASH},
    ]
    return charts, pictures, sources


def prepare(snapshot, map_table, tiles, sections, stadium_tiles):
    charts, pictures, sources = read_spire(snapshot, map_table, tiles, stadium_tiles)
    with zipfile.ZipFile(sections) as existing:
        catalogue = json.loads(existing.read("manifest.json"))
        if catalogue["clientKey"] != CLIENT:
            raise ValueError("Unexpected dungeon artwork client")
        replaced = {(chart["instanceMapId"], chart["sourceFloor"]) for chart in charts}
        others = [chart for chart in catalogue["charts"] if not chart.get("clientFloorArtwork") or
                  (chart["instanceMapId"], chart["sourceFloor"]) not in replaced]
        reserved = {f"instance-section-{chart['instanceMapId']}-{chart['sourceFloor']}.jpg" for chart in others}
        if reserved.intersection(pictures):
            raise ValueError("Floor artwork overlaps an existing dungeon section")
        catalogue["charts"] = others + charts
        original_sources = {row["url"] for row in catalogue["sources"]}
        catalogue["sources"] += [row for row in sources if row["url"] not in original_sources]
        output = io.BytesIO()
        with zipfile.ZipFile(output, "w") as archive:
            for entry in existing.infolist():
                if entry.filename != "manifest.json" and entry.filename not in pictures:
                    archive.writestr(entry, existing.read(entry))
            for filename, image in pictures.items():
                archive.writestr(zipfile.ZipInfo(filename), image)
            archive.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(catalogue, separators=(",", ":")))
    sections.write_bytes(output.getvalue())
    print(f"Prepared {len(charts)} Blackrock Spire floor views.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("snapshot", type=Path)
    parser.add_argument("map_table", type=Path)
    parser.add_argument("native_tiles", type=Path)
    parser.add_argument("sections", type=Path)
    parser.add_argument("--stadium-tiles", type=Path)
    args = parser.parse_args()
    prepare(args.snapshot, args.map_table, args.native_tiles, args.sections, args.stadium_tiles)
