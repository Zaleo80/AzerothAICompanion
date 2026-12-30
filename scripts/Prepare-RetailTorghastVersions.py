"""Index the original Retail Torghast floor illustrations and minimaps as map versions."""

import argparse
from collections import defaultdict
import csv
import io
import json
from pathlib import Path
import re
import runpy
import zipfile

from RetailTerrainSource import BUILD


map_art = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailMapArt.py")))
VENDOR, TABLES, digest = (map_art[key] for key in ("VENDOR", "TABLES", "digest"))
LISTFILE_SHA256 = "CF5B051B4787A124884CFEA91D20B6C430E0D67483F6068E82B1A7E51EB5DF98"
NAMES_SOURCE = "https://github.com/wowdev/wow-listfile/releases/tag/202612280032"
ENTRY = "torghast-pairs.json"
MAINLINE_TORGHAST = "2162"
REGION_EDGES = tuple(f"Region_{index}" for index in range(6))
UI_EDGES = tuple(f"Ui{edge}_{index}" for edge in ("Min", "Max") for index in range(2))
REGION_PRECISION = .005
UI_PRECISION = .000005
FLOOR_NAME = re.compile(
    r"(\d+);interface/(worldmap|adventuremap/shadowlands)/torghast/"
    r"(tg\d+_floor(?:_mm)?)/\3(\d+)\.blp"
)


def read_csv(data):
    return list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))


def tile_names(listfile, tile_table):
    data = listfile.read_bytes()
    if digest(data) != LISTFILE_SHA256:
        raise ValueError("Unexpected community listfile revision")
    tile_data = tile_table.read_bytes()
    if digest(tile_data) != TABLES["UiMapArtTile"]:
        raise ValueError("Mismatched Retail map tile table")
    tiles = {row["FileDataID"]: row for row in read_csv(tile_data) if row["LayerIndex"] == "0"}
    names = defaultdict(list)
    for line in io.BytesIO(data):
        match = FLOOR_NAME.fullmatch(line.strip().decode("utf-8", errors="replace"))
        if not match:
            continue
        file_id, namespace, floor, number = match.groups()
        row = tiles.get(file_id)
        if row is not None and (namespace == "worldmap") == (not floor.endswith("_mm")):
            names[floor].append((int(number), row))
    return names


def floor_art(rows):
    arts = {int(row["UiMapArtID"]) for _, row in rows}
    positions = sorted((number, int(row["RowIndex"]), int(row["ColIndex"])) for number, row in rows)
    # The complete native base consists of 15 columns, ten rows and one art ID.
    if len(arts) != 1 or positions != [(index + 1, index // 15, index % 15) for index in range(150)]:
        return None
    return next(iter(arts))


def assignment_geometry(data):
    groups = defaultdict(list)
    for row in data:
        identity = tuple((key, value) for key, value in row.items()
                         if key not in {"ID", "UiMapID", "OrderIndex", *REGION_EDGES, *UI_EDGES})
        groups[identity].append(tuple(float(row[key]) for key in (*REGION_EDGES, *UI_EDGES)))
    return {key: sorted(frames) for key, frames in groups.items()}


def same_floor(minimap, illustration):
    first, second = assignment_geometry(minimap), assignment_geometry(illustration)
    if first.keys() != second.keys() or not first:
        return False
    # The client stores both precise and rounded forms of the same view bounds.
    # Row order does not affect the drawing because each map uses its own frame.
    precision = [REGION_PRECISION] * len(REGION_EDGES) + [UI_PRECISION] * len(UI_EDGES)
    return all(len(first[key]) == len(second[key]) and
               all(abs(a - b) <= limit for frame_a, frame_b in zip(first[key], second[key])
                   for a, b, limit in zip(frame_a, frame_b, precision)) for key in first)


def versions(listfile, tile_table):
    by_name = tile_names(listfile, tile_table)
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        sources = {}
        where = {}
        for table in ("UiMap", "UiMapAssignment", "UiMapXMapArt"):
            file = f"{table}.csv"
            raw = archive.read(file)
            receipt = manifest[file]
            if digest(raw) != receipt["sha256"].upper() or receipt["url"] != f"https://wago.tools/db2/{table}/csv?build={BUILD}":
                raise ValueError(f"Mismatched Retail source {table}")
            sources[table] = receipt
            where[table] = read_csv(raw)

    maps = {int(row["ID"]): row for row in where["UiMap"]}
    art_links = defaultdict(list)
    for row in where["UiMapXMapArt"]:
        if row["PhaseID"] == "0":
            art_links[int(row["UiMapArtID"])].append(int(row["UiMapID"]))
    assignments = defaultdict(list)
    for row in where["UiMapAssignment"]:
        assignments[int(row["UiMapID"])].append(row)

    pairs = []
    for name in sorted(by_name):
        if not name.endswith("_mm"):
            continue
        mini_art = floor_art(by_name[name])
        map_art_id = floor_art(by_name.get(name[:-3], []))
        mini_ids, art_ids = art_links.get(mini_art), art_links.get(map_art_id)
        if not mini_ids or len(mini_ids) != 1 or not art_ids or len(art_ids) != 1:
            continue
        minimap, illustration = mini_ids[0], art_ids[0]
        mini, drawing = maps[minimap], maps[illustration]
        placed = assignments[minimap]
        if (minimap == illustration or mini["System"] != "3" or drawing["System"] != "0"
                or any(row["Type"] != "6" or row["ParentUiMapID"] != "1543" for row in (mini, drawing))
                or any(row["MapID"] != MAINLINE_TORGHAST for row in placed)
                or not any(int(row["WMODoodadPlacementID"]) > 0 for row in placed)
                or not same_floor(placed, assignments[illustration])):
            continue
        pairs.append({
            "minimapMapId": minimap, "minimapArtId": mini_art,
            "illustrationMapId": illustration, "illustrationArtId": map_art_id,
            "assignmentCount": len(placed), "sourceFolder": name[:-3],
        })

    ids = [pair[key] for pair in pairs for key in ("minimapMapId", "illustrationMapId")]
    if not pairs or len(set(ids)) != len(ids):
        raise ValueError("Empty or ambiguous Torghast floor versions")
    return {"build": BUILD, "sources": sources, "namesSource": NAMES_SOURCE, "namesSha256": LISTFILE_SHA256,
            "regionPrecision": REGION_PRECISION, "uiPrecision": UI_PRECISION,
            "artTileSource": {"url": f"https://wago.tools/db2/UiMapArtTile/csv?build={BUILD}",
                              "sha256": TABLES["UiMapArtTile"]}, "pairs": sorted(pairs, key=lambda row: row["minimapMapId"])}


def prepare(listfile, tile_table, archive_path):
    receipt = versions(listfile, tile_table)
    bundle = io.BytesIO()
    with zipfile.ZipFile(archive_path) as source, zipfile.ZipFile(bundle, "w") as archive:
        for item in source.infolist():
            if item.filename != ENTRY:
                archive.writestr(item, source.read(item))
        archive.writestr(zipfile.ZipInfo(ENTRY), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
        if len(archive.infolist()) > 128:
            raise ValueError("Too many phase archive entries")
    if len(bundle.getbuffer()) > 16 * 1024 * 1024:
        raise ValueError("Oversized phase archive")
    archive_path.write_bytes(bundle.getbuffer())
    print(f"Verified {len(receipt['pairs'])} Torghast map-version pairs.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("listfile", type=Path)
    parser.add_argument("tile_table", type=Path)
    parser.add_argument("--archive", type=Path, default=VENDOR / "phase-art.zip")
    args = parser.parse_args()
    prepare(args.listfile, args.tile_table, args.archive)
