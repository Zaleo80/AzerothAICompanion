"""Prepare display-only Talebound artwork from exact Retail terrain."""

import argparse
from collections import Counter
from contextlib import closing
import csv
import io
import json
from pathlib import Path
import runpy
import struct
import zipfile

from PIL import Image, ImageEnhance

from MapArchiveStorage import MapArchiveStorage
from NativeTerrainDetail import terrain_areas
from RetailTerrainChunks import chunks
from RetailTerrainSource import BUILD


DISPLAY_MAP_BASE = 1490000000
BLIZZARD = "https://news.blizzard.com/en-us/article/24316569/now-live-talebounds-twisted-tales-and-deadly-fates-await"
TALE_TRACKER = "https://addons.wago.io/addons/taletracker"
TABLE_NAMES = ("Map", "AreaTable", "UiMapAssignment")
FINALE_AREA = 16862
FINALE_NAME = "The Final Confrontation"
FINALE_SOURCE = "https://www.wowhead.com/guide/talebound-overview-rewards"
SCENARIO_TABLES = {
    "Scenario": "BBAE79318B2FEA0E3DD1568D1F4546EE439FC0C17ABE890EE00B32CC4FF21697",
    "ScenarioStep": "3AA87E9CB1D6D614FDC9937AF244DC6C7174CA35227A47A451034FBD1FF628DF",
}
WORLDS = (
    (2863, 6393147, "Quillgrave", "0", (
        (16533, "Quillgrave", (16533,), 14, 3584),
        (16621, "Red Hollow", (16621,), 10, 2560),
    )),
    (2910, 6663599, "Tales of the Storyteller", "2", (
        (16402, "Darkhaven", (16402, 16403), 38, 9728),
        (16391, "Greenthistle Wood", (16391,), 50, 12800),
        (16409, "Greywake's Expedition", (16409,), 99, 23562),
        (16387, "Grove of the Night Court", (16387,), 52, 13312),
        (FINALE_AREA, "Quillgrave", (FINALE_AREA,), 36, 9216),
    )),
)


def prepare(library, game, output, scenario_tables):
    producer = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailMinimapFrames.py")))
    digest, read_table = producer["digest"], producer["read_table"]
    with zipfile.ZipFile(producer["VENDOR"] / "references.zip") as refs:
        manifest = {receipt["file"]: receipt for receipt in json.loads(refs.read("manifest.json"))}
        maps, areas, assignments = (read_table(refs, table, manifest) for table in TABLE_NAMES)
    finale_sources = verify_finale(scenario_tables, producer["checked"])
    frames = []
    with closing(MapArchiveStorage(library, game, "wow", "_retail_", BUILD)) as storage:
        for world_id, wdt_id, world_name, instance_type, targets in WORLDS:
            world, = (row for row in maps if int(row["ID"]) == world_id and row["Directory"] == str(world_id)
                      and row["MapName_lang"] == world_name and row["InstanceType"] == instance_type
                      and int(row["WdtFileDataID"]) == wdt_id)
            world_areas = {int(row["ID"]): row["AreaName_lang"] for row in areas
                           if row["ContinentID"] == world["ID"] and row["ParentAreaID"] == "0"}
            if any(row["MapID"] == world["ID"] for row in assignments):
                raise ValueError(f"Unexpected Talebound UI map identity for {world_name}")
            if world_id == 2910 and world_areas.get(16403) != "zzCrimson Cathedral":
                raise ValueError("Unexpected Darkhaven cathedral identity")
            sources = [manifest[table + ".csv"] for table in TABLE_NAMES]
            frames.extend(prepare_world(storage, world_id, wdt_id, targets, world_areas, sources, digest, finale_sources))

    with zipfile.ZipFile(output, "w") as archive:
        for area_id, receipt, output_map in frames:
            stem = f"terrain-{area_id}"
            archive.writestr(zipfile.ZipInfo(stem + ".json"), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
            archive.writestr(zipfile.ZipInfo(stem + ".jpg"), output_map)


def verify_finale(directory, checked):
    tables = {}
    sources = []
    for name, sha256 in SCENARIO_TABLES.items():
        path = directory / (name + ".csv")
        data = checked(path, sha256)
        tables[name] = list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))
        sources.append({"file": path.name, "sha256": sha256,
                        "url": f"https://wago.tools/db2/{name}/csv?build={BUILD}"})
    scenario, = (row for row in tables["Scenario"] if row["ID"] == "3436")
    first_step, = (row for row in tables["ScenarioStep"] if row["ID"] == "17146")
    if (scenario["Name_lang"] != "Tales of the Storyteller" or scenario["AreaTableID"] != str(FINALE_AREA)
            or first_step["ScenarioID"] != scenario["ID"] or first_step["OrderIndex"] != "0"
            or first_step["Title_lang"] != "Old Friends"):
        raise ValueError("Unexpected Final Confrontation scenario")
    return sources


def prepare_world(storage, world, wdt_id, targets, world_areas, sources, digest, finale_sources):
    wdt = storage.read(wdt_id)
    grid, = chunks(wdt)["MAID"]
    if len(grid) != 64 * 64 * 32:
        raise ValueError("Unexpected Talebound native tile grid")
    requested = {area for _, _, group, _, _ in targets for area in group}
    frames = []
    for index, ids in enumerate(struct.iter_unpack("<8I", grid)):
        adt, *_, tile = ids
        if not tile:
            continue
        native = storage.read(adt)
        cells = tuple(terrain_areas(adt, lambda _: native))
        if not requested.isdisjoint(area for _, _, area in cells):
            frames.append((index % 64, index // 64, adt, tile, digest(native), cells))

    wdt_hash = digest(wdt)
    for area_id, name, group, expected_tiles, expected_chunks in targets:
        if world_areas.get(area_id) != name:
            raise ValueError(f"Unexpected area identity for {name}")
        selected = [frame for frame in frames if any(cell[2] in group for cell in frame[-1])]
        counts = Counter(area for frame in selected for _, _, area in frame[-1] if area in group)
        if len(selected) != expected_tiles or sum(counts.values()) != expected_chunks:
            raise ValueError(f"Unexpected native footprint for {name}")
        output_map, tiles = render(storage, selected, group, digest)
        receipt = {"mapId": DISPLAY_MAP_BASE + area_id, "terrainAreaId": area_id, "gameMapId": world,
                   "wdtFileId": wdt_id, "wdtSha256": wdt_hash, "build": BUILD, "positioned": False,
                   "name": name, "sha256": digest(output_map), "tiles": tiles, "areaChunks": counts,
                   "displayBrightness": 1.45, "geographySource": BLIZZARD, "addonReference": TALE_TRACKER,
                   "sources": sources}
        if area_id == FINALE_AREA:
            receipt.update(scenarioId=3436, versionLabel=FINALE_NAME, scenarioReference=FINALE_SOURCE,
                           sources=[*sources, *finale_sources])
        print(f"{name}: {len(tiles)} native tiles, {sum(counts.values())} area chunks")
        yield area_id, receipt, output_map


def render(storage, frames, group, digest):
    left, top = min(frame[0] for frame in frames), min(frame[1] for frame in frames)
    width = max(frame[0] for frame in frames) - left + 1
    height = max(frame[1] for frame in frames) - top + 1
    pixels = 192
    picture = Image.new("RGB", (width * pixels, height * pixels), (16, 20, 24))
    tiles = []
    for x, y, adt, tile, adt_hash, cells in frames:
        mask = Image.new("L", (16, 16))
        for col, row, area in cells:
            if area in group:
                mask.putpixel((col, row), 255)
        data = storage.read(tile)
        with Image.open(io.BytesIO(data)) as original:
            if original.format != "BLP" or original.size != (512, 512):
                raise ValueError(f"Unexpected Talebound texture {tile}")
            paint = original.convert("RGB").resize((pixels, pixels), Image.Resampling.LANCZOS)
        paint = ImageEnhance.Brightness(paint).enhance(1.45)
        picture.paste(paint, ((x - left) * pixels, (y - top) * pixels),
                      mask.resize((pixels, pixels), Image.Resampling.NEAREST))
        tiles.append({"x": x, "y": y, "adtId": adt, "adtSha256": adt_hash, "tileId": tile, "tileSha256": digest(data)})
    picture.thumbnail((1002, 1002), Image.Resampling.LANCZOS)
    encoded = io.BytesIO()
    picture.save(encoded, "JPEG", quality=94, optimize=True)
    return encoded.getvalue(), tiles


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("library", type=Path)
    parser.add_argument("game", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--scenario-tables", type=Path, required=True)
    args = parser.parse_args()
    prepare(args.library, args.game, args.output, args.scenario_tables)
