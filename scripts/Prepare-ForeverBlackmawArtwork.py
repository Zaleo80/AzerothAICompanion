"""Prepare the exact-build Blackmaw Hold surface and Festering Grotto previews."""

import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import runpy
import struct
import zipfile

from PIL import ImageChops

from ForeverInstanceArtworkArchive import write_instance_previews
from ForeverMapUtilsLayouts import LAYOUT, read_layout
from RetailTerrainChunks import chunks


BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
WORLD = 2974
WDT = 7011642
MODEL_FILE = 7216078
MODEL = 19121
PARENT = 1447
CROP_AREAS = {16554, 17309, 17310, 17311, 17312, 17313}
ROOMS = {78829, 78830, 78831, 78832, 78834, 78835, 79111, 79112, 83790}
ADDON = "https://www.curseforge.com/wow/addons/maputils/files/10708285"
ADDON_HASH = "feabd9e887ffa4bc38d19cbc778aa9953687fe40d095dc46b29406cd4e6dce12"
LAYOUT_HASH = "25c179e0b4e9f077b949714acdcd72c7dc8375d83b25fee58d9cc7c99f5ddc31"
INPUT_HASH = "ec103ca88af649e950f39b86fc542d006e3c82ab55e134996a205ecc44034d2e"
SCRIPTS = Path(__file__).resolve().parent
CATALOGUE = SCRIPTS.parent / "vendor" / "maps" / "instance-catalog.json"
TEXTURES = "WmoMinimapTexture.csv"
TEXTURES_HASH = "0f4180245b26bf881b06f4f7d16e46e3c21b9d3cab979e1cc39dd568a75c928f"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def checked(path, expected):
    data = path.read_bytes()
    if digest(data) != expected:
        raise ValueError(f"Unverified Blackmaw Hold input: {path.name}")
    return data


def prepare_surface(native, layouts, receipt, terrain):
    _, published = read_layout(layouts, WORLD, WORLD)
    origin = (24, 24)
    width = 1280
    pieces = [(entry["fileId"], *entry["layout"]) for entry in receipt["tiles"]]
    if len(published) != 9 or not set(published) <= set(pieces):
        raise ValueError("The published Blackmaw Hold surface differs from the native grid")
    maid, = chunks(checked(native / f"{WDT}.wdt", receipt["wdtSha256"]))["MAID"]
    occupied = {(index % 64, index // 64) for index, cell in enumerate(struct.iter_unpack("<8I", maid))
                if cell[0] and cell[7]}
    if occupied != {(column, row) for row in range(24, 29) for column in range(24, 29)} or len(pieces) != 25:
        raise ValueError("Unexpected Blackmaw Hold native terrain grid")
    return terrain["render"](native, receipt, {"w": width, "h": width, "kind": '"adt"'},
                             pieces, CROP_AREAS, origin)


def prepare_grotto(native, layouts, texture_rows, receipt, cave):
    _, published = read_layout(layouts, 2974002, WORLD)
    addon_tiles = {entry[0] for entry in published}
    scoped = [row for row in texture_rows if int(row["WMOID"]) == MODEL]
    groups = {row["GroupNum"] for row in scoped if int(row["FileDataID"]) in addon_tiles}
    native_tiles = {int(row["FileDataID"]) for row in scoped if row["GroupNum"] in groups}
    if len(addon_tiles) != 12 or not addon_tiles <= native_tiles or len(native_tiles) != 16:
        raise ValueError("The published Festering Grotto layout refers to different native rooms")

    def read(file_id):
        entry = receipt["nativeFiles"][str(file_id)]
        return checked(native / entry["name"], entry["sha256"])

    root = chunks(checked(native / f"{MODEL_FILE}.wmo", receipt["rootSha256"]))
    model_id, = struct.unpack_from("<I", root["MOHD"][0], 32)
    rooms, _, exterior, _ = cave["model_groups"](root, {"WmoMinimapTexture": texture_rows}, MODEL, ROOMS,
                                                read, interior_only=True, reviewed_tiles=native_tiles)
    if model_id != MODEL or set(exterior) != {78829, 83790} or {row[0] for row in rooms} != ROOMS - set(exterior):
        raise ValueError("Unexpected Festering Grotto room model")

    renderer = cave["INSTANCE_ART"]
    for room, bounds, raw, texture in rooms:
        outline = renderer["silhouette"](raw, texture.size, bounds[0], bounds[1] + (texture.height - 1) / 2)
        opaque = renderer["opacity"](texture)
        common = ImageChops.logical_and(outline, opaque).histogram()[255]
        precision = 0.0 if room == 79111 else .90  # The connector tile also paints neighboring geometry.
        if common < .90 * outline.histogram()[255] or common < precision * opaque.histogram()[255]:
            raise ValueError(f"Festering Grotto room {room} no longer fits its native tile grid")
        texture.putalpha(ImageChops.multiply(texture.getchannel("A"), outline.convert("L")))
    image, _, coverage = renderer["render"](rooms, 90, minimum_coverage=.95)
    return image, coverage


def prepare(addon, native, tables, sections, output):
    receipt = json.loads(checked(native / "blackmaw-artwork-input.json", INPUT_HASH))
    with zipfile.ZipFile(io.BytesIO(checked(addon, ADDON_HASH))) as archive:
        raw = archive.read(LAYOUT)
    if digest(raw) != LAYOUT_HASH:
        raise ValueError("Unexpected MapUtils Blackmaw Hold layouts")
    layouts = raw.decode()
    terrain = runpy.run_path(str(SCRIPTS / "Prepare-ForeverDungeonExteriors.py"))
    cave = runpy.run_path(str(SCRIPTS / "Prepare-ForeverCaveArtwork.py"))
    world, = (row for row in terrain["table"](tables, "Map.csv") if int(row["ID"]) == WORLD)
    areas = {int(row["ID"]): row for row in terrain["table"](tables, "AreaTable.csv")}
    if (world["MapName_lang"], world["InstanceType"], int(world["WdtFileDataID"])) != ("Blackmaw Hold", "1", WDT):
        raise ValueError("Unexpected Blackmaw Hold physical world")
    if any(int(areas[area]["ContinentID"]) != WORLD for area in CROP_AREAS):
        raise ValueError("Blackmaw Hold terrain scope includes another world")
    if (areas[17310]["AreaName_lang"], areas[17310]["ParentAreaID"]) != ("Festering Grotto", "16554"):
        raise ValueError("Unexpected Festering Grotto area")
    texture_rows = list(csv.DictReader(io.StringIO(checked(tables / TEXTURES, TEXTURES_HASH).decode("utf-8-sig"))))
    surface = prepare_surface(native, layouts, receipt["surface"], terrain)
    grotto, coverage = prepare_grotto(native, layouts, texture_rows, receipt["grotto"], cave)
    if digest(grotto) != receipt["grotto"]["imageSha256"]:
        raise ValueError("Unexpected rendered Festering Grotto artwork")

    maps = json.loads(CATALOGUE.read_bytes())
    charts, pictures = [], {}
    for floor, area, source_floor, image, evidence in [
        (1, 16554, WORLD, surface, receipt["surface"]),
        (2, 17310, 2974002, grotto, receipt["grotto"] | {"groupCoverage": coverage}),
    ]:
        row, = (item for item in maps if (item["instance"]["slug"], item["instance"]["floor"]) == ("blackmaw-hold", floor))
        instance = row["instance"]
        if (instance["clientKey"], instance["gameMapId"], instance["parentMapId"], instance["kind"]) != (
                "Forever/1.60.1/71139", WORLD, PARENT, "Dungeon"):
            raise ValueError("Unexpected Blackmaw Hold atlas floor")
        pictures[f"instance-section-{row['id']}-{source_floor}.jpg"] = image
        charts.append({
            "areaId": area, "parentMapId": PARENT, "name": instance["floorName"], "sha256": digest(image),
            "instanceGameMapId": WORLD, "instanceFloor": floor, "instanceMapId": row["id"], "sourceFloor": source_floor,
            "clientFloorArtwork": True, "evidence": evidence,
        })

    sources = [{"url": ADDON, "sha256": ADDON_HASH, "layoutEntry": LAYOUT, "layoutSha256": LAYOUT_HASH}]
    sources.extend({"url": f"https://wago.tools/db2/{Path(name).stem}/csv?build={BUILD}", "sha256": checksum}
                   for name, checksum in {**terrain["TABLE_HASHES"], TEXTURES: TEXTURES_HASH}.items())
    sources.append({"url": f"https://wago.tools/api/casc/{WDT}?version={BUILD}", "sha256": receipt["surface"]["wdtSha256"]})
    output.write_bytes(sections.read_bytes())
    write_instance_previews(output, CLIENT, charts, pictures, sources)
    print(f"Prepared a verified 25-tile Blackmaw Hold surface and seven Festering Grotto interior groups ({coverage:.1%}).")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("maputils", "native", "tables", "sections", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    prepare(args.maputils, args.native, args.tables, args.sections, args.output)
