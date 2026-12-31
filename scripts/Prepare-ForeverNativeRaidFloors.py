"""Prepare Barrow Deeps artwork from verified Forever textures."""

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
from ForeverInstanceArtworkArchive import write_instance_previews
from RetailTerrainChunks import chunks


BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
COMMIT = "4f3fa40ef2b2aac262409d5bf4839d44c4e90afe"
REPOSITORY = "https://github.com/Checkov23/ForeverDungeonRoutes"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"
PINNED = {
    "Map.csv": "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887",
    "AreaTable.csv": "a27b4d7e8fecd42b8841ab57738fc503417fb8fceeb8015be78755540de060bf",
    "WMOAreaTable.csv": "7c7d993af2639e903e429613e260b5871a99262d7777dc0cfc8063f695fd71f2",
    "WmoMinimapTexture.csv": "0f4180245b26bf881b06f4f7d16e46e3c21b9d3cab979e1cc39dd568a75c928f",
    "download-receipt.json": "67976888383062193493f467245a28ac843a19e310d855b0876e667b09bea191",
    "group-audit.json": "8645d68c379d96326a18184cb1e414ca08d2befa5b288cee855ccb719fab3450",
    "7642759.wdt": "68bb4c88e6a2b6561cbd3911676a167178d2114c85d0b15dfbb69a89e144fb63",
    "7643200.adt": "ee21a85d3f5139b271025687f35125d732757368345705f9211178da19089208",
    "7556031.wmo": "6848ca06cac945b84a6cd061c0bb89e8a79a991f281408d9f5b019dd5b29ecaa",
}
ARCHIVE_HASH = "709ed333145f6035d6290917fc5e6bf7399f873a47481ba0f34d01df8e7d1d5e"
MAIN_ARCHIVE_HASH = "396306d8d6bc608ffa0359a6f42334c02d23784e77ed9771b6d4d8030952e3ef"
MAIN_RECEIPT_HASH = "7ecfc6aeb201ffbc13133478f4cfa10acd26cd655901a551013c3cbf392fb2af"
MAIN_ADDON_URL = "https://www.curseforge.com/wow/addons/forever-dungeon-routes/files/10659727"
FLOOR_SEQUENCE = r'key = "barrowdeeps", instanceID = 3052, floors = \{ 1030521, 1030522, 1030523 \}'


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def checked(path, expected=None):
    raw = path.read_bytes()
    if digest(raw) != (expected or PINNED[path.name]):
        raise ValueError(f"Unverified Forever source {path.name}")
    return raw


def table(path):
    return list(csv.DictReader(io.StringIO(checked(path).decode("utf-8-sig"))))


def barrow_world(source, map_table):
    physical, = (row for row in table(map_table) if row["ID"] == "3052")
    if physical["InstanceType"] != "2" or physical["WdtFileDataID"] != "7642759":
        raise ValueError("Unexpected Barrow Deeps map identity")
    maid, = chunks(checked(source / "7642759.wdt"))["MAID"]
    if 7643200 not in struct.unpack_from("<3I", maid, (30 * 64 + 31) * 32)[1:]:
        raise ValueError("Missing Barrow Deeps object tile")
    placement, = (row for block in chunks(checked(source / "7643200.adt"))["MODF"]
                  for row in struct.iter_unpack("<II12f4H", block) if row[:2] == (7556031, 68197471))
    if placement[-2] != 0:
        raise ValueError("Unexpected Barrow Deeps model name set")
    model = chunks(checked(source / "7556031.wmo"))
    if struct.unpack_from("<I", model["MOHD"][0], 32)[0] != 20443:
        raise ValueError("Unexpected Barrow Deeps root model")
    group_files = [number for number, in struct.iter_unpack("<I", model["GFID"][0])]
    return physical, placement, group_files


def barrow_rooms(tables):
    return {int(row["WMOGroupID"]): row for row in table(tables / "WMOAreaTable.csv")
            if row["WMOID"] == "20443" and row["NameSetID"] == "0"}


def barrow_textures(tables, files):
    textures = {int(row["FileDataID"]): int(row["GroupNum"]) for row in table(tables / "WmoMinimapTexture.csv")
                if row["WMOID"] == "20443" and int(row["FileDataID"]) in files}
    if textures.keys() != files.keys():
        raise ValueError("Native tiles do not belong to the placed Barrow Deeps model")
    return textures


def read_addon(snapshot, archive_hash, prefix):
    with zipfile.ZipFile(io.BytesIO(checked(snapshot, archive_hash))) as archive:
        floors = archive.read(prefix + "Dungeons.lua").decode()
        minimaps = archive.read(prefix + "Minimaps.lua")
    if not re.search(FLOOR_SEQUENCE, floors):
        raise ValueError("Unexpected published Barrow Deeps floor order")
    return minimaps


def read_layout(minimaps, source_id):
    block = re.search(rf"\[{source_id}\]\s*=\s*\{{ world = \{{[^\n]*?-- barrowdeeps: "
                      r"([^\n,]+), north at [^\n]+\n(.+?)\n\s*\},", minimaps.decode(), re.S)
    if block is None:
        raise ValueError(f"Missing published floor placement {source_id}")
    rows = [[float(value.strip()) for value in line.split(",")]
            for line in re.findall(r"^\s*\{([^{}]+)\},", block[2], re.M)]
    return block[1], rows


def verify_groups(source, rows, groups, textures, group_files, rooms):
    if {textures[int(row[0])] for row in rows} != {item["groupNumber"] for item in groups}:
        raise ValueError("Missing Barrow Deeps model group provenance")
    verified = []
    for item in groups:
        file_id = group_files[item["groupNumber"]]
        raw, = chunks(checked(source / f"{file_id}.wmo", item["sha256"]))["MOGP"]
        group_id, = struct.unpack_from("<I", raw, 56)
        room = rooms[group_id]
        if (file_id != item["fileId"] or group_id != item["groupId"]
                or room["AreaName_lang"] != item["name"] or int(room["AreaTableID"]) != item["areaTableId"]):
            raise ValueError(f"Model group provenance differs for group {group_id}")
        verified.append(room)
    return verified


def prepare(snapshot, source, map_table, tables, output):
    physical, placement, group_files = barrow_world(source, map_table)
    audits = json.loads(checked(source / "group-audit.json"))
    receipt = json.loads(checked(source / "download-receipt.json"))
    files = {row["id"]: row for row in receipt["files"]}
    if receipt["build"] != BUILD:
        raise ValueError("Unexpected native tile build")
    area = barrow_rooms(tables)
    locations = {int(row["ID"]): row["AreaName_lang"] for row in table(tables / "AreaTable.csv") if row["ContinentID"] == "3052"}
    textures = barrow_textures(tables, files)
    minimaps = read_addon(snapshot, ARCHIVE_HASH, f"ForeverDungeonRoutes-{COMMIT}/ForeverDungeonRoutes/Data/")
    source_url = f"{REPOSITORY}/blob/{COMMIT}/ForeverDungeonRoutes/Data/Minimaps.lua"
    sources = [{"url": source_url, "sha256": digest(minimaps)}] + [
        {"url": f"https://wago.tools/db2/{Path(name).stem}/csv?build={BUILD}", "sha256": PINNED[name]}
        for name in ("Map.csv", "AreaTable.csv", "WMOAreaTable.csv", "WmoMinimapTexture.csv")]
    sources.append({"url": f"https://codeload.github.com/Checkov23/ForeverDungeonRoutes/zip/{COMMIT}",
                    "sha256": ARCHIVE_HASH})
    maps, rooms, images = [], {}, {}
    for number, source_id in enumerate((1030522, 1030523), 2):
        label, rows = read_layout(minimaps, source_id)
        if [int(row[0]) for row in rows] != receipt["floors"][str(source_id)]:
            raise ValueError(f"Unexpected native tile sequence for {label}")
        aliases = set()
        for room in verify_groups(source, rows, audits[str(source_id)], textures, group_files, area):
            aliases.add(room["AreaName_lang"])
            aliases.add(locations.get(int(room["AreaTableID"]), ""))
        if label not in aliases:
            raise ValueError(f"No native area identity for {label}")
        # These floors have no marker transform. Fit the complete painted footprint to the canvas.
        jpeg = render(rows, source, files, fit_to_art=True)
        slug = "barrow-deeps"
        map_id = 1_000_000_000 + int.from_bytes(hashlib.sha256(f"{slug}:{number}".encode()).digest()[:4], "big") % 900_000_000
        images[map_id] = jpeg
        rooms[map_id] = sorted(aliases - {"", label})
        maps.append({"id": map_id, "name": f"Raid · {physical['MapName_lang']} — {label}",
                     "sourceUrl": source_url, "imageSource": sources[4]["url"], "artSha256": digest(jpeg), "points": [],
                     "instance": {"slug": slug, "name": physical["MapName_lang"], "kind": "Raid", "gameMapId": 3052,
                                  "parentMapId": 1452, "floor": number, "floorName": label,
                                  "clientKey": CLIENT, "sourceBuild": BUILD}})
    manifest = {"maps": maps, "sources": sources, "partial": False, "rooms": rooms, "reviewedOn": "2026-12-26",
                "placement": list(placement), "groups": audits, "tiles": receipt,
                "rawAssets": {name: PINNED[name] for name in ("7642759.wdt", "7643200.adt", "7556031.wmo")}}
    for map_id, jpeg in images.items():
        (output / f"{map_id}.jpg").write_bytes(jpeg)
    (output / "native-raid-floors.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n",
                                                   encoding="utf-8", newline="\n")
    print(f"Prepared {len(maps)} Barrow Deeps floors with {len(files)} verified native tiles.")


def prepare_main_floor(snapshot, source, map_table, tables, sections):
    physical, placement, group_files = barrow_world(source, map_table)
    receipt = json.loads(checked(source / "native-main-receipt.json", MAIN_RECEIPT_HASH))
    if (receipt["build"], receipt["physicalMapId"], receipt["source"]["archiveSha256"],
            receipt["nativePlacement"]) != (BUILD, 3052, MAIN_ARCHIVE_HASH, list(placement)):
        raise ValueError("Unexpected Barrow Deeps main-floor receipt")
    if receipt["missingTiles"] or receipt["missingGroupFiles"]:
        raise ValueError("Incomplete Barrow Deeps main-floor artwork")
    minimaps = read_addon(snapshot, MAIN_ARCHIVE_HASH, "ForeverDungeonRoutes/Data/")
    source_floor = 1030521
    label, rows = read_layout(minimaps, source_floor)
    if (label, rows, digest(minimaps)) != (physical["MapName_lang"], receipt["source"]["rows"],
                                           receipt["source"]["sourceEntrySha256"]):
        raise ValueError("Unexpected Barrow Deeps main-floor layout")
    files = {item["id"]: item for item in receipt["files"]}
    if len(files) != 64 or {int(row[0]) for row in rows} != files.keys():
        raise ValueError("Incomplete Barrow Deeps main-floor tile grid")
    groups = verify_groups(source, rows, receipt["groups"], barrow_textures(tables, files),
                           group_files, barrow_rooms(tables))
    area_id, = {int(room["AreaTableID"]) for room in groups if room["AreaName_lang"] == label}
    areas = table(tables / "AreaTable.csv")
    if not any((area["ID"], area["ContinentID"], area["AreaName_lang"]) == (str(area_id), "3052", label) for area in areas):
        raise ValueError("Unexpected Barrow Deeps main-floor area")

    catalogue = json.loads((VENDOR / "raid-diagrams.json").read_bytes())
    row, = (row for row in catalogue["maps"] if row["instance"]["slug"] == "barrow-deeps")
    instance = row["instance"]
    if (instance["clientKey"], instance["kind"], instance["gameMapId"], instance["parentMapId"],
            instance["floor"], instance["floorName"]) != (CLIENT, "Raid", 3052, 1452, 1, label):
        raise ValueError("Unexpected companion Barrow Deeps floor")
    jpeg = render(rows, source, files, fit_to_art=True)
    if digest(jpeg) != receipt["previewSha256"]:
        raise ValueError("Unexpected Barrow Deeps main-floor image")
    chart = {
        "areaId": area_id, "parentMapId": instance["parentMapId"], "name": label, "sha256": digest(jpeg),
        "instanceGameMapId": 3052, "instanceFloor": instance["floor"], "instanceMapId": row["id"],
        "sourceFloor": source_floor, "clientFloorArtwork": True,
        "tiles": [{"fileId": file["id"], "sha256": file["sha256"]} for file in files.values()],
        "evidence": {"modelId": 20443, "wdtFileId": 7642759, "objectAdtFileId": 7643200,
                     "modelFileId": 7556031, "placementId": placement[1], "layoutSha256": digest(minimaps),
                     "groups": receipt["groups"]},
    }
    sources = [{"url": MAIN_ADDON_URL, "sha256": MAIN_ARCHIVE_HASH, "layoutEntry": receipt["source"]["sourceEntry"],
                "layoutSha256": digest(minimaps)}]
    sources += [{"url": f"https://wago.tools/api/casc/{Path(name).stem}?version={BUILD}", "sha256": PINNED[name]}
                for name in ("7642759.wdt", "7643200.adt", "7556031.wmo")]
    write_instance_previews(sections, CLIENT, [chart], {f"instance-section-{row['id']}-{source_floor}.jpg": jpeg}, sources)
    print(f"Prepared the Barrow Deeps main-floor view with {len(files)} verified native tiles.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("snapshot", type=Path)
    parser.add_argument("source", type=Path)
    parser.add_argument("map_table", type=Path)
    parser.add_argument("tables", type=Path)
    parser.add_argument("--output", type=Path, default=VENDOR)
    parser.add_argument("--main-floor-preview", type=Path, metavar="DUNGEON_SECTIONS_ZIP",
                        help="Use the main-floor source and update the supplied preview archive.")
    args = parser.parse_args()
    if args.main_floor_preview is not None:
        prepare_main_floor(args.snapshot, args.source, args.map_table, args.tables, args.main_floor_preview)
    else:
        prepare(args.snapshot, args.source, args.map_table, args.tables, args.output)
