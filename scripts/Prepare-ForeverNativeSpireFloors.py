"""Prepare Upper Blackrock Spire floor images from its native Forever model."""

import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import re
import struct
import zipfile

from ForeverNativeMinimapTiles import render
from RetailTerrainChunks import chunks


BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
COMMIT = "4f3fa40ef2b2aac262409d5bf4839d44c4e90afe"
REPOSITORY = "https://github.com/Checkov23/ForeverDungeonRoutes"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"
ARCHIVE_HASH = "709ed333145f6035d6290917fc5e6bf7399f873a47481ba0f34d01df8e7d1d5e"
PINNED = {
    "Map.csv": "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887",
    "WMOAreaTable.csv": "7c7d993af2639e903e429613e260b5871a99262d7777dc0cfc8063f695fd71f2",
    "WmoMinimapTexture.csv": "0f4180245b26bf881b06f4f7d16e46e3c21b9d3cab979e1cc39dd568a75c928f",
    "download-receipt.json": "e2ad4d910870e1da1287e546f8eccabf941e1666a5a175d6695e0b8a2660a1a5",
    "group-audit.json": "61752a0f79a9511da8d1e75f2804a65bf30e825395bf7ecac85c56db6ec06269",
    "780175.wdt": "b3e849b6755fa267a4f796a211e327f069be24ff24a3b5778e376e3aabaca9b9",
    "7952332.wmo": "b8b0214c49808b1daf386d9eab38c16de946bc7109d6e0195e0eba3272d3bfa0",
}


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def checked(path, expected=None):
    raw = path.read_bytes()
    if digest(raw) != (expected or PINNED[path.name]):
        raise ValueError(f"Unverified Forever source {path.name}")
    return raw


def table(path):
    return list(csv.DictReader(io.StringIO(checked(path).decode("utf-8-sig"))))


def prepare(snapshot, source, map_table, output):
    physical, = (row for row in table(map_table) if row["ID"] == "229")
    if physical["InstanceType"] != "1" or physical["WdtFileDataID"] != "780175":
        raise ValueError("Unexpected Blackrock Spire map identity")
    wdt = chunks(checked(source / "780175.wdt"))
    placement, = (row for block in wdt["MODF"] for row in struct.iter_unpack("<II12f4H", block))
    if placement[0] != 7952332 or placement[-2] != 0:
        raise ValueError("Unexpected placed Blackrock Spire model")
    model = chunks(checked(source / "7952332.wmo"))
    if struct.unpack_from("<I", model["MOHD"][0], 32)[0] != 21069:
        raise ValueError("Unexpected Blackrock Spire root model")
    group_files = [number for number, in struct.iter_unpack("<I", model["GFID"][0])]
    audits = json.loads(checked(source / "group-audit.json"))
    receipt = json.loads(checked(source / "download-receipt.json"))
    files = {row["id"]: row for row in receipt["files"]}
    if receipt["build"] != BUILD:
        raise ValueError("Unexpected native tile build")
    area = {int(row["WMOGroupID"]): row for row in table(source.parent / "WMOAreaTable.csv")
            if row["WMOID"] == "21069" and row["NameSetID"] == "0"}
    textures = {int(row["FileDataID"]): int(row["GroupNum"]) for row in table(source.parent / "WmoMinimapTexture.csv")
                if row["WMOID"] == "21069" and int(row["FileDataID"]) in files}
    if textures.keys() != files.keys():
        raise ValueError("Native tiles do not belong to the placed Blackrock Spire model")

    with zipfile.ZipFile(io.BytesIO(checked(snapshot, ARCHIVE_HASH))) as archive:
        prefix = f"ForeverDungeonRoutes-{COMMIT}/ForeverDungeonRoutes/Data/"
        dungeons = archive.read(prefix + "Dungeons.lua").decode()
        floors = archive.read(prefix + "Floors.lua").decode()
        minimaps = archive.read(prefix + "Minimaps.lua")
    if not re.search(r'key = "upperblackrock", instanceID = 229, floors = \{ 1002295, 1002296, 1002297 \}', dungeons):
        raise ValueError("Unexpected published Upper Blackrock Spire floor order")
    source_url = f"{REPOSITORY}/blob/{COMMIT}/ForeverDungeonRoutes/Data/Minimaps.lua"
    sources = [{"url": source_url, "sha256": digest(minimaps)}] + [
        {"url": f"https://wago.tools/db2/{Path(name).stem}/csv?build={BUILD}", "sha256": PINNED[name]}
        for name in ("Map.csv", "WMOAreaTable.csv", "WmoMinimapTexture.csv")]
    sources.append({"url": f"https://codeload.github.com/Checkov23/ForeverDungeonRoutes/zip/{COMMIT}",
                    "sha256": ARCHIVE_HASH})
    maps, rooms, images = [], {}, {}
    minimap_text = minimaps.decode()
    # Keep the older companion's overview in its original private atlas slot.
    for number, source_id in enumerate((1002295, 1002296, 1002297), 2):
        title = re.search(rf'\[{source_id}\] = \{{ name = "([^"]+)"', floors)
        block = re.search(rf"\[{source_id}\]\s*=\s*\{{ -- upperblackrock:[^\n]*\n(.+?)\n\s*\}},", minimap_text, re.S)
        if title is None or block is None:
            raise ValueError(f"Missing published floor placement {source_id}")
        label = title[1]
        rows = [[float(value.strip()) for value in line.split(",")]
                for line in re.findall(r"^\s*\{([^{}]+)\},", block[1], re.M)]
        if [int(row[0]) for row in rows] != receipt["floors"][str(source_id)]:
            raise ValueError(f"Unexpected native tile sequence for {label}")
        groups = audits[str(source_id)]
        if {textures[int(row[0])] for row in rows} != {item["groupNumber"] for item in groups}:
            raise ValueError(f"Missing model group provenance for {label}")
        aliases = set()
        for item in groups:
            file_id = group_files[item["groupNumber"]]
            raw, = chunks(checked(source / f"{file_id}.wmo", item["sha256"]))["MOGP"]
            group_id, = struct.unpack_from("<I", raw, 56)
            if file_id != item["fileId"] or group_id != item["groupId"]:
                raise ValueError(f"Model group provenance differs for {label}")
            aliases.add(area[group_id]["AreaName_lang"])
        if label not in aliases:
            raise ValueError(f"No native area identity for {label}")
        jpeg = render(rows, source, files, fit_to_art=True)
        slug = "upper-blackrock-spire"
        map_id = 1_000_000_000 + int.from_bytes(hashlib.sha256(f"{slug}:{number}".encode()).digest()[:4], "big") % 900_000_000
        images[map_id] = jpeg
        rooms[map_id] = sorted(aliases - {"", label})
        name = "Upper Blackrock Spire"
        maps.append({"id": map_id, "name": f"Dungeon · {name} — {label}",
                     "sourceUrl": source_url, "imageSource": sources[3]["url"], "artSha256": digest(jpeg), "points": [],
                     "instance": {"slug": slug, "name": name, "kind": "Dungeon", "gameMapId": 229,
                                  "parentMapId": 1427, "floor": number, "floorName": label,
                                  "clientKey": CLIENT, "sourceBuild": BUILD}})
    manifest = {"maps": maps, "sources": sources, "partial": False, "rooms": rooms, "reviewedOn": "2026-12-26",
                "sharedWing": {"neighborSlug": "blackrock-spire", "overviewMapId": 1682105274,
                               "overviewArtSha256": "a3cefcf5487314d9d6c0861671ad06e4a57edb1788dcf18bbc757acb9586b96d"},
                "placement": list(placement), "groups": audits, "tiles": receipt,
                "rawAssets": {name: PINNED[name] for name in ("780175.wdt", "7952332.wmo")}}
    for map_id, jpeg in images.items():
        (output / f"{map_id}.jpg").write_bytes(jpeg)
    (output / "native-spire-floors.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n",
                                                   encoding="utf-8", newline="\n")
    print(f"Prepared {len(maps)} Upper Blackrock Spire floors with {len(files)} verified native tiles.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("snapshot", type=Path)
    parser.add_argument("source", type=Path)
    parser.add_argument("map_table", type=Path)
    parser.add_argument("--output", type=Path, default=VENDOR)
    args = parser.parse_args()
    prepare(args.snapshot, args.source, args.map_table, args.output)
