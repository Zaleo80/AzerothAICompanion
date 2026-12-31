"""Convert the GPL raid diagrams from Forever Dungeon Routes v1.7.3."""
import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import re
import zipfile

from PIL import Image

COMMIT = "9e8f3b382160c4a702b3152ed41575167cf05c3f"
REPOSITORY = "https://github.com/Checkov23/ForeverDungeonRoutes"
ARCHIVE_HASH = "d63c510742335da4079432325e7da2e834c63bb6533e022d6549c79b9b460df1"
MAP_TABLE_HASH = "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887"
BUILD = "1.60.1.71619"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"
RAIDS = {
    "barrowdeeps": ("barrow-deeps", "The Barrow Deeps", 3052, 1452, ["barrowdeeps"]),
    "hyjalsummit": ("hyjal-summit", "Hyjal Summit", 2981, 2482,
                   ["hyjalsummit", "hyjalsummit_undergrove", "hyjalsummit_rootspire", "hyjalsummit_pinnacle"]),
}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def checked(path, expected, limit):
    if not 0 < path.stat().st_size <= limit:
        raise ValueError(f"Unexpected size for {path.name}")
    data = path.read_bytes()
    if digest(data) != expected:
        raise ValueError(f"Unexpected digest for {path.name}")
    return data


def artwork(raw, bottom):
    with Image.open(io.BytesIO(raw)) as image:
        height = round(image.height * bottom)
        if image.format != "BLP" or image.size != (1024, 1024) or height != 683:
            raise ValueError("Unexpected diagram texture or visible frame")
        layer = image.convert("RGBA")
        if layer.getchannel("A").getbbox() != (0, 0, image.width, height):
            raise ValueError("Diagram alpha bounds disagree with the published frame")
        frame = layer.crop((0, 0, image.width, height))
        canvas = Image.new("RGBA", frame.size, (25, 30, 34, 255))
        canvas.alpha_composite(frame)
        output = io.BytesIO()
        canvas.convert("RGB").resize((1002, 668), Image.Resampling.LANCZOS).save(output, "JPEG", quality=94)
        return output.getvalue()


def prepare(snapshot, map_table, output):
    raw_table = checked(map_table, MAP_TABLE_HASH, 2 * 1024 * 1024)
    identities = {int(row["ID"]): row for row in csv.DictReader(io.StringIO(raw_table.decode("utf-8-sig")))}
    manifest = {"publisherVersion": "1.7.3", "publisherClientBuild": None,
                "verifiedClientKey": "Forever/1.60.1/71619", "maps": [], "sources": [
        {"url": f"https://codeload.github.com/Checkov23/ForeverDungeonRoutes/zip/{COMMIT}",
         "sha256": ARCHIVE_HASH, "retrievedAt": int(snapshot.stat().st_mtime)},
        {"url": f"https://wago.tools/db2/Map/csv?build={BUILD}",
         "sha256": MAP_TABLE_HASH, "retrievedAt": int(map_table.stat().st_mtime)},
    ]}
    images = {}
    with zipfile.ZipFile(io.BytesIO(checked(snapshot, ARCHIVE_HASH, 100 * 1024 * 1024))) as archive:
        prefix = f"ForeverDungeonRoutes-{COMMIT}/"
        def source(path):
            raw = archive.read(prefix + path)
            manifest["sources"].append({"url": f"{REPOSITORY}/blob/{COMMIT}/{path}", "sha256": digest(raw)})
            return raw

        addon = "ForeverDungeonRoutes/"
        credits = source(addon + "maps/CREDITS.txt")
        license_text = source("LICENSE")
        dungeons = source(addon + "Data/Dungeons.lua").decode()
        pictures = source(addon + "Data/Pictures.lua").decode()
        for key, (slug, name, game_map, parent, image_names) in RAIDS.items():
            identity = identities[game_map]
            row = re.search(rf'key = "{key}", instanceID = {game_map}, floors = \{{ ([0-9, ]+) \}}', dungeons)
            if identity["InstanceType"] != "2" or identity["MapName_lang"] != name or row is None:
                raise ValueError(f"Raid identity mismatch for {name}")
            floor_ids = [int(value) for value in row[1].split(",")]
            if len(floor_ids) != len(image_names) or len(set(floor_ids)) != len(floor_ids):
                raise ValueError(f"Unexpected floor list for {name}")
            for floor, (source_id, expected_image) in enumerate(zip(floor_ids, image_names), 1):
                row = re.search(rf'DR\.Floors\[{source_id}\] = \{{ name = "([^"]+)"[^{{}}]+'
                                r'world = \{[^{}]+\},[^{}]+image = \{ file = "maps\\\\([a-z_]+)", '
                                r'right = 1, bottom = ([0-9.]+) \} \}', pictures)
                if row is None or row[2] != expected_image:
                    raise ValueError(f"Unexpected diagram identity for {source_id}")
                path = addon + f"maps/{expected_image}.blp"
                jpeg = artwork(source(path), float(row[3]))
                display_id = 1_000_000_000 + int.from_bytes(hashlib.sha256(f"{slug}:{floor}".encode()).digest()[:4],
                                                          "big") % 900_000_000
                if display_id in images:
                    raise ValueError(f"Display ID collision for {name}")
                images[display_id] = jpeg
                floor_name = row[1]
                manifest["maps"].append({
                    "id": display_id, "name": f"Raid · {name}" + (f" — {floor_name}" if len(floor_ids) > 1 else ""),
                    "imageSource": f"{REPOSITORY}/blob/{COMMIT}/{path}", "artSha256": digest(jpeg), "points": [],
                    "sourceUrl": f"{REPOSITORY}/tree/{COMMIT}",
                    "instance": {"slug": slug, "name": name, "kind": "Raid", "gameMapId": game_map,
                                 "parentMapId": parent, "floor": floor, "floorName": floor_name,
                                 "clientKey": manifest["verifiedClientKey"]},
                })
    output.mkdir(parents=True, exist_ok=True)
    for display_id, jpeg in images.items():
        (output / f"{display_id}.jpg").write_bytes(jpeg)
    (output / "raid-diagrams.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    notices = output / "forever-dungeon-routes"
    notices.mkdir(exist_ok=True)
    (notices / "LICENSE").write_bytes(license_text)
    (notices / "CREDITS.txt").write_bytes(credits)
    print(f"Prepared {len(images)} licensed diagrams for {len(RAIDS)} Forever raids.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("snapshot", type=Path)
    parser.add_argument("map_table", type=Path)
    parser.add_argument("--output", type=Path, default=VENDOR)
    args = parser.parse_args()
    prepare(args.snapshot, args.map_table, args.output)
