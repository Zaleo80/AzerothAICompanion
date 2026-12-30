"""Prepare the original terrain previews for Forever dungeon exteriors."""

import argparse
from collections import Counter
import csv
import hashlib
import io
import json
from pathlib import Path
import struct

from PIL import Image, ImageOps

from ForeverInstanceArtworkArchive import write_instance_previews
from ForeverMapUtilsLayouts import ADDON, ADDON_HASH, LAYOUT, LAYOUT_HASH, read_layout, read_maputils_layouts
from RetailTerrainChunks import chunks


BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"
TABLE_HASHES = {
    "Map.csv": "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887",
    "AreaTable.csv": "a27b4d7e8fecd42b8841ab57738fc503417fb8fceeb8015be78755540de060bf",
}
DUNGEONS = (
    (2970, 6992746, 16550, 1434, "the-drowned-city", range(17037, 17043), (24, 55), 24,
     "drowned-city-crop-receipt.json", "b95cc4c30be5c13bd4dee229b678073f1d0f8d8fc09a5c9a7020777ddf639b3c"),
    (3039, 7540069, 16842, 2548, "kroldok-stronghold", (16842,), (38, 44), 12,
     "kroldok-crop-receipt.json", "7188765fb98135ab6dfb662945e3d9b34e373979358ca0361bc01ca48fb1bc76"),
)
SHAPERS_TERRACE = (3001, 7278158, 16667, 1449, "shapers-terrace",
                   (16667, 16928, 16929, 16930, 16932, 16933, 16934, 16935, 16937, 17036),
                   (32, 41), 12, "shapers-terrace-crop-receipt.json", "8f2805739d720a66fdbb31e558b9da58ebbd2944103ef99f482e9a9c438b71f2")
ZUL_FARRAK = (209, 791169, 1176, 1446, "zulfarrak", (1176,), (29, 27), 21, "zulfarrak-crop-receipt.json",
              "6085e9336070adee910fdccb0312009e5068aa1d0682622cfc7c71267556d0c5")
ZUL_FARRAK_VIEW_SOURCE = (
    "https://github.com/Checkov23/ForeverDungeonRoutes/blob/c5361eb66dfa9d8ac83e361fbfa909a47419dfd6/"
    "ForeverDungeonRoutes/Data/Floors.lua"
)
ZUL_FARRAK_VIEW_HASH = "e2cbaa7f9e8c72811dadee7d3ecf0387b036a1fa3573c7de3631987a14b80ab3"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def checked(path, expected):
    data = path.read_bytes()
    if digest(data) != expected:
        raise ValueError(f"Unexpected source bytes: {path.name}")
    return data


def table(folder, name):
    return list(csv.DictReader(io.StringIO(checked(folder / name, TABLE_HASHES[name]).decode("utf-8-sig"))))


def read_terrain(native, receipt, values, pieces, area_ids, origin):
    width, height = (int(values[key]) for key in ("w", "h"))
    layout = {(x, y, w, h, mask) for _, x, y, w, h, mask in pieces}
    rectangle = {(x, y, 256, 256, 0) for y in range(0, height, 256) for x in range(0, width, 256)}
    if values["kind"] != '"adt"' or len(layout) != len(pieces) or not layout <= rectangle:
        raise ValueError("Invalid native terrain grid")
    wdt = chunks(checked(native / f"{receipt['wdt']}.wdt", receipt["wdtSha256"]))
    maid, = wdt["MAID"]
    if receipt.get("completeNativeWorld"):
        main, = wdt["MAIN"]
        if len(maid) != 64 * 64 * 32 or len(main) != 64 * 64 * 8:
            raise ValueError("Invalid native terrain index")
        occupied = set()
        for i, ids in enumerate(struct.iter_unpack("<8I", maid)):
            adt, *_, texture = ids
            flags, = struct.unpack_from("<I", main, i * 8)
            if adt or texture or flags & 1:
                if not adt or not texture or not (flags & 1):
                    raise ValueError(f"Missing original terrain in cell {i}")
                occupied.add((texture, (i % 64 - origin[0]) * 256, (i // 64 - origin[1]) * 256, 256, 256, 0))
        if occupied != set(pieces):
            raise ValueError("The published layout does not cover the whole native world")
    elif layout != rectangle:
        raise ValueError("Incomplete native terrain grid")
    canvas = Image.new("RGB", (width * 2, height * 2), "#1c1c1d")
    cells, areas = [], Counter()
    for (file, x, y, w, h, mask), reviewed in zip(pieces, receipt["tiles"], strict=True):
        column, row = origin[0] + x // 256, origin[1] + y // 256
        placement = struct.unpack_from("<8I", maid, 32 * (row * 64 + column))
        adt, obj, *_, texture = placement
        if (file != texture or file != reviewed["fileId"] or [x, y, w, h, mask] != reviewed["layout"]
                or [[column, row, adt, obj]] != reviewed["wdtPlacements"]):
            raise ValueError("Terrain tile does not match the client WDT")
        adt_raw = checked(native / f"{adt}.adt", reviewed["adtSha256"])
        parts = chunks(adt_raw)["MCNK"]
        if len(parts) != 256:
            raise ValueError(f"Unexpected terrain chunk grid for {adt}")
        for part in parts:
            col, line = struct.unpack_from("<2I", part, 4)
            area, = struct.unpack_from("<I", part, 52)
            if area in area_ids:
                areas[area] += 1
                cells.append((x * 2 + 32 * col, y * 2 + 32 * line))
        with Image.open(io.BytesIO(checked(native / f"{file}.blp", reviewed["sha256"]))) as tile:
            if tile.format != "BLP" or tile.size != (512, 512):
                raise ValueError(f"Unexpected native terrain texture {file}")
            canvas.paste(tile.convert("RGB"), (x * 2, y * 2))
    if receipt.get("completeNativeWorld") and areas != {int(area): total for area, total in receipt["areaTotals"].items()}:
        raise ValueError("Unexpected area footprint in the full native world")
    return canvas, cells


def zulfarrak_view(native, values, size):
    floors = checked(native / "ForeverDungeonRoutes-Floors.lua", ZUL_FARRAK_VIEW_HASH).decode()
    line, = (line for line in floors.splitlines() if line.strip().startswith("[219] = { name = \"Zul'Farrak\","))
    source = line.partition("world = {")[2].partition("}")[0]
    south, east, north, west = (float(value) for value in source.split(","))
    world_x, world_y, scale = (float(values[key]) for key in ("wx", "wy", "ps"))
    left, top, right, bottom = (round(value * 2 * scale)
                                for value in (world_y - west, world_x - north, world_y - east, world_x - south))
    return max(0, left), max(0, top), min(size[0], right), min(size[1], bottom)


def render(native, receipt, values, pieces, area_ids, origin):
    canvas, cells = read_terrain(native, receipt, values, pieces, area_ids, origin)
    if len(cells) != sum(receipt["areaTotals"][str(area)] for area in area_ids):
        raise ValueError("Unexpected named dungeon terrain")
    left, top = min(x for x, _ in cells), min(y for _, y in cells)
    right, bottom = max(x for x, _ in cells) + 32, max(y for _, y in cells) + 32
    pad = receipt["marginPixels"]
    crop = (max(0, left - pad), max(0, top - pad), min(canvas.width, right + pad), min(canvas.height, bottom + pad))
    if receipt["world"] == ZUL_FARRAK[0]:
        crop = zulfarrak_view(native, values, canvas.size)
    if list(crop) != receipt["crop"] or [left, top, right, bottom] != receipt["nativeAreaBounds"]:
        raise ValueError("Unexpected reviewed terrain bounds")
    view = ImageOps.contain(canvas.crop(crop), (990, 656), Image.Resampling.LANCZOS)
    preview = Image.new("RGB", (1002, 668), "#1c1c1d")
    preview.paste(view, ((1002 - view.width) // 2, (668 - view.height) // 2))
    output = io.BytesIO()
    preview.save(output, "JPEG", quality=92, subsampling=0)
    jpeg = output.getvalue()
    if digest(jpeg) != receipt["cropSha256"]:
        raise ValueError("Unexpected rendered dungeon terrain")
    return jpeg


def prepare(addon, native_sources, tables, sections, terrace_source=None, zulfarrak_source=None):
    layouts = read_maputils_layouts(addon)
    worlds = {int(row["ID"]): row for row in table(tables, "Map.csv")}
    areas = {int(row["ID"]): row for row in table(tables, "AreaTable.csv")}
    maps = json.loads((VENDOR / "instance-catalog.json").read_bytes())
    charts, pictures = [], {}
    sources = [{"url": ADDON, "sha256": ADDON_HASH, "layoutEntry": LAYOUT, "layoutSha256": LAYOUT_HASH}]
    sources.extend({"url": f"https://wago.tools/db2/{Path(name).stem}/csv?build={BUILD}", "sha256": value}
                   for name, value in TABLE_HASHES.items())
    targets = list(zip(native_sources, DUNGEONS, strict=True))
    if terrace_source is not None:
        targets.append((terrace_source, SHAPERS_TERRACE))
    if zulfarrak_source is not None:
        targets.append((zulfarrak_source, ZUL_FARRAK))
        sources.append({"url": ZUL_FARRAK_VIEW_SOURCE, "sha256": ZUL_FARRAK_VIEW_HASH})
    for native, dungeon in targets:
        world, wdt, area, parent, slug, crop_areas, origin, count, filename, receipt_hash = dungeon
        physical = worlds[world]
        if (int(physical["WdtFileDataID"]), physical["InstanceType"], areas[area]["ContinentID"]) != (wdt, "1", str(world)):
            raise ValueError("Unexpected dungeon world or area")
        if not all(areas[area_id]["ContinentID"] == str(world) for area_id in crop_areas):
            raise ValueError("Dungeon crop refers to areas in another world")
        receipt = json.loads(checked(native / filename, receipt_hash))
        if (receipt["build"], receipt["world"], receipt["wdt"], receipt["addonEntrySha256"]) != (BUILD, world, wdt, LAYOUT_HASH):
            raise ValueError("Unexpected original terrain receipt")
        row, = (row for row in maps if (row["instance"]["slug"], row["instance"]["floor"]) == (slug, 1))
        instance = row["instance"]
        if (instance["clientKey"], instance["gameMapId"], instance["parentMapId"], instance["kind"]) != (
                "Forever/1.60.1/71139", world, parent, "Dungeon"):
            raise ValueError("Unexpected companion dungeon floor identity")
        values, pieces = read_layout(layouts, world, world)
        if len(pieces) != count or len({piece[0] for piece in pieces}) != count:
            raise ValueError("Unexpected number of original textures")
        jpeg = render(native, receipt, values, pieces, crop_areas, origin)
        pictures[f"instance-section-{row['id']}-{world}.jpg"] = jpeg
        charts.append({
            "areaId": area, "parentMapId": parent, "name": instance["floorName"], "sha256": digest(jpeg),
            "instanceGameMapId": world, "instanceFloor": 1, "instanceMapId": row["id"], "sourceFloor": world,
            "clientFloorArtwork": True,
            "evidence": {"wdtFileId": wdt, "placements": receipt["tiles"], "areaTotals": receipt["areaTotals"],
                         "crop": receipt["crop"]},
        })
        if receipt.get("completeNativeWorld"):
            charts[-1]["evidence"]["completeNativeWorld"] = True
        sources.append({"url": f"https://wago.tools/api/casc/{wdt}?version={BUILD}", "sha256": receipt["wdtSha256"]})
    write_instance_previews(sections, CLIENT, charts, pictures, sources)
    print(f"Prepared {len(pictures)} verified Forever dungeon terrain previews.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("maputils", "drowned_city_source", "kroldok_source", "tables", "sections"):
        parser.add_argument(argument, type=Path)
    parser.add_argument("--shapers-terrace-source", type=Path)
    parser.add_argument("--zul-farrak-source", type=Path)
    args = parser.parse_args()
    prepare(args.maputils, (args.drowned_city_source, args.kroldok_source), args.tables, args.sections,
            args.shapers_terrace_source, args.zul_farrak_source)
