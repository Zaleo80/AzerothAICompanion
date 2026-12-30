"""Prepare the original terrain and interior previews for the four Hyjal Summit raid floors."""

import argparse
import csv
import hashlib
import io
import json
import math
from pathlib import Path
import struct
import zipfile

from PIL import Image, ImageChops, ImageDraw, ImageFont, ImageOps

from ForeverInstanceArtworkArchive import write_instance_previews
from ForeverMapUtilsLayouts import ADDON, ADDON_HASH, LAYOUT, LAYOUT_HASH, read_layout, read_maputils_layouts
from ModelArtworkRaster import render_opaque_model_floor
from RetailTerrainChunks import chunks

BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
WORLD = 2981
PARENT = 2482
WDT = 7096265
BOUNDS_SOURCE = "https://www.curseforge.com/wow/addons/mapsterpiece/files/10684529"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"
SOURCE_HASHES = {
    "Map.csv": "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887",
    "AreaTable.csv": "a27b4d7e8fecd42b8841ab57738fc503417fb8fceeb8015be78755540de060bf",
    "WMOAreaTable.csv": "7c7d993af2639e903e429613e260b5871a99262d7777dc0cfc8063f695fd71f2",
    "WmoMinimapTexture.csv": "0f4180245b26bf881b06f4f7d16e46e3c21b9d3cab979e1cc39dd568a75c928f",
    "7096265.wdt": "4bd048b2e9a0ab5fe249cdbfa52584a3d9f043d135a71b18c1a37fae95445c4d",
    "7272137.adt": "b13314089fe8499594325f08c3b53412b6b141073f47be6b8313820ea0b4f78f",
    "7377922.wmo": "448658ddd3e4b545a041aa93f670cae3203c4446b9451242c101c4d864b0a73a",
    "7385605.wmo": "12ece0d88f04abf91c581a0d81b33a50e82e30ba764940ce41d814cf7567b1bc",
}
BOUNDS_HASH = "1b8fcb45549392199f0abcc47291a32893dde964d56d4e73db7fddedb3aef84a"
FLOORS = (
    (2981, "Hyjal Summit", 16597, 20, "200bc3f1ff1c65854b6c3f6fd67fb68b323072eaca109f3b762bff5f05a23b09"),
    (2981003, "The Undergrove", 16597, 40, "d0a3b14f8be8bad0ce6c4b150a3cd1ead9ffcb365d93f7f807c962922af545e5"),
    (2981004, "The Rootspire", 16597, 9, "0032aab9fa97b92be8309be85a010991c44a9f69d8342f5aa5c335603247d14e"),
    (2981002, "Dreambound Pinnacle", 17845, 25, "0ee2b17534f4222a6108138d25e097f19da7ffbffc0c01497136b84606ff1a9c"),
)
# WDT column and row of the first surface tile, and reviewed world bounds from Mapsterpiece.
SURFACES = {
    2981: ((21, 40), (-5892.667, -4479.333, 5666, 3546)),
    2981002: ((3, 38), (-4884, -4684, 14423, 14123)),
}
# WMO ID, root file and unique MODF placement in this raid.
INTERIORS = {
    2981003: (19600, 7377922, 66798470),
    2981004: (19601, 7385605, 66798487),
}

# Rootspire's unnamed connecting model group has no painted minimap.
ROOTSPIRE_GROUPS = {
    7436917: (79893, "87fdc2da3721ad05e92ad801c68ea9dae5b4c4a5ae671759429fda0bdb7f8e38"),
    7926210: (83696, "e085222ac8065c7961ea37fe67fcc6d0509639891bf498ed9e03989616638cb2"),
}
ROOTSPIRE_TEXTURES = {
    330869: "87d087ca5db16c6dc6e2d8773c89bfa2dcc2460fd0f0902cb0ac71c379ed28bc",
    330871: "312e70e84c2b78b57e50d80eea1718a0b9e2a243f5a21a6c24798434bf70a64f",
    330873: "9bdc2a150eff8d50c4ab8f2c541326cf1bee0db0d00fdc7eecdf8611d209426d",
    330874: "1b96d38c3ada20627680543eebc28b64c6cd803762582bfb6edc5d328ecf4882",
    330877: "bb1816d26ad3ca04ed34aea75b8c22406d436dbd3f46c1f6544f8777fd425da3",
    330878: "9086d96bc3fc6bc9b3b89f3afd57ab9ec860bda4a2eb23835273bcfc114da3f2",
    7667193: "cf9e99cdbfe7efb11db158219d83b0f71616e9510490824bbedb3ae1ee0f3e2c",
    7667195: "8d2502d5f285b41025c39ebe3afddce756a509904cba3632b78ef061cc72e1f2",
    7667196: "a4b74f2241e1cd4c3ab6343a55c0aa544940bee6accde9150a20753f7e4e35df",
    7728080: "626819c8031007d18f1baa42013beb90dd788a205ec3071f1cf98b50dbe684e6",
    7754440: "5ee5af71882c4fc3a8a6cc1f43d8cdae4dafa8b35046b445d24bd003e058d860",
    7786920: "1ecc1d16ef62421f8f78b5f408167257438702ee0a940f064708fd93e5a21e82",
}
ROOTSPIRE_REFERENCE = "https://www.warcrafttavern.com/forever/guides/hyjal-summit"
UNDERGROVE_SOURCES = "32eea4448f07a0e48442d41095f1e484b6c33fdd9633e0f4cc9d0d86190dcba2"



def digest(data):
    return hashlib.sha256(data).hexdigest()


def checked(path, expected):
    data = path.read_bytes()
    if digest(data) != expected:
        raise ValueError(f"Unexpected source bytes: {path.name}")
    return data


def table(raw):
    return list(csv.DictReader(io.StringIO(raw.decode("utf-8-sig"))))


def client_tables(tables, native):
    raw = {name: checked((tables if name.endswith(".csv") else native) / name, sha)
           for name, sha in SOURCE_HASHES.items()}
    physical, = (row for row in table(raw["Map.csv"]) if int(row["ID"]) == WORLD)
    if (int(physical["WdtFileDataID"]), physical["InstanceType"]) != (WDT, "2"):
        raise ValueError("Unexpected Hyjal Summit world")
    maid, = chunks(raw[f"{WDT}.wdt"])["MAID"]
    if struct.unpack_from("<I", maid, 32 * (41 * 64 + 22) + 4)[0] != 7272137:
        raise ValueError("The interior placement tile does not belong to this world")
    placements, = chunks(raw["7272137.adt"])["MODF"]
    roots = {(row[0], row[1]) for row in struct.iter_unpack("<II12f4H", placements) if row[-4] & 8}
    for model, file, placement in INTERIORS.values():
        header, = chunks(raw[f"{file}.wmo"])["MOHD"]
        if (file, placement) not in roots or struct.unpack_from("<I", header, 32)[0] != model:
            raise ValueError("Unexpected placed interior model")
    return maid, table(raw["AreaTable.csv"]), table(raw["WMOAreaTable.csv"]), table(raw["WmoMinimapTexture.csv"])


def published_layouts(addon, bounds_source):
    layouts = read_maputils_layouts(addon)
    with zipfile.ZipFile(io.BytesIO(checked(bounds_source, BOUNDS_HASH))) as archive:
        bounds_text = archive.read("Mapsterpiece/Data/Dungeons.lua").decode()
    names = ("worldXAtBottom", "worldXAtTop", "worldYAtLeft", "worldYAtRight")
    for source_id, (_, bounds) in SURFACES.items():
        name = next(row[1] for row in FLOORS if row[0] == source_id)
        record = ",".join(f'["{field}"]={value}' for field, value in zip(names, bounds))
        if f'["mapID"]={WORLD},["name"]="{name}",["nativeBounds"]={{["worldBounds"]={{{record}}}}}' not in bounds_text:
            raise ValueError("Unexpected published Hyjal Summit crop")
    return layouts


def surface_crop(source_id, values, pieces, maid):
    (column, row), (bottom, top, left, right) = SURFACES[source_id]
    width, height = (int(values[key]) for key in ("w", "h"))
    if {(x, y, w, h) for _, x, y, w, h, _ in pieces} != {
            (x, y, 256, 256) for y in range(0, height, 256) for x in range(0, width, 256)}:
        raise ValueError("Incomplete surface grid")
    for file, x, y, _, _, _ in pieces:
        offset = 32 * ((row + y // 256) * 64 + column + x // 256)
        if struct.unpack_from("<I", maid, offset + 28)[0] != file:
            raise ValueError("Surface tile does not match the client WDT")
    wx, wy, scale = (float(values[key]) for key in ("wx", "wy", "ps"))
    crop = tuple(round(n * scale) for n in (wy - left, wx - top, wy - right, wx - bottom))
    if not (0 <= crop[0] < crop[2] <= width and 0 <= crop[1] < crop[3] <= height):
        raise ValueError("Published crop exceeds the verified surface grid")
    return crop


def render(native, values, pieces, grid_hash, crop):
    hashes = []
    scale = 2 if crop else 1
    with Image.new("RGBA", (scale * int(values["w"]), scale * int(values["h"]))) as full:
        for file, x, y, w, h, mask in pieces:
            raw = (native / f"{file}.blp").read_bytes()
            hashes.append(hashlib.sha256(raw).digest())
            with Image.open(io.BytesIO(raw)) as original:
                if original.format != "BLP" or original.size not in {(128, 128), (256, 256), (512, 512)} or mask != 0:
                    raise ValueError(f"Unexpected native tile {file}")
                tile = original.convert("RGBA")
                if values["kind"] == '"adt180"':
                    tile = tile.transpose(Image.Transpose.ROTATE_180)
                full.alpha_composite(tile.resize((scale * w, scale * h), Image.Resampling.BICUBIC),
                                     (scale * x, scale * y))
        if digest(b"".join(hashes)) != grid_hash:
            raise ValueError("Unexpected native tile bytes")
        box = tuple(scale * point for point in crop) if crop else full.getbbox()
        view = ImageOps.contain(full.crop(box), (990, 656), Image.Resampling.LANCZOS)
        with Image.new("RGB", (1002, 668), "#1c1c1d") as output:
            output.paste(view, ((1002 - view.width) // 2, (668 - view.height) // 2), view.getchannel("A"))
            jpeg = io.BytesIO()
            output.save(jpeg, format="JPEG", quality=92, subsampling=0)
    return jpeg.getvalue(), [{"fileId": row[0], "sha256": sha.hex()} for row, sha in zip(pieces, hashes)]


def placed_heading(native, root_file, placement_id):
    adt = checked(native / "7272137.adt", SOURCE_HASHES["7272137.adt"])
    placement, = (row for row in struct.iter_unpack("<II12f4H", chunks(adt)["MODF"][0])
                  if row[0:2] == (root_file, placement_id))
    return math.radians(placement[6])


def model_portals(root, group):
    refs = list(struct.iter_unpack("<HHhH", root["MOPR"][0]))
    first, count = struct.unpack_from("<HH", group, 36)
    return tuple(sorted((portal, opposite) for portal, opposite, _, _ in refs[first:first + count]))


def placed_group(root, native, index, file_id, group_id, sha256):
    if struct.unpack_from("<I", root["GFID"][0], 4 * index)[0] != file_id:
        raise ValueError(f"Unexpected Hyjal Summit group file {file_id}")
    group, = chunks(checked(native / f"{file_id}.wmo", sha256))["MOGP"]
    if struct.unpack_from("<I", group, 56)[0] != group_id:
        raise ValueError(f"Unexpected Hyjal Summit group {group_id}")
    return group


def undergrove_cutaway(native, map_id, evidence):
    root_path = native / "7377922.wmo"
    root = chunks(checked(root_path, SOURCE_HASHES[root_path.name]))
    sources = json.loads(checked(native / "undergrove-caverns-sources.json", UNDERGROVE_SOURCES))
    group = placed_group(root, native, 1, 7385537, 79720, sources["groupSha256"])
    if model_portals(root, group) != ((0, 0), (2, 4)):
        raise ValueError("Unexpected Hyjal Caverns portals")

    heading = placed_heading(native, 7377922, 66798470)
    cosine, sine = math.cos(heading), math.sin(heading)

    def project(x, y):
        x, y = x - 660, y + 100
        return 420 + (x * cosine - y * sine) * 1.5, 420 - (x * sine + y * cosine) * 1.5

    def texture(file_id):
        return checked(native / f"{file_id}.blp", sources["textures"][str(file_id)])

    floor, used = render_opaque_model_floor(root, [group], project, (840, 840), texture)
    bounds = floor.getbbox()
    if not bounds or used != {int(file_id) for file_id in sources["textures"]}:
        raise ValueError("Incomplete material coverage for Hyjal Caverns")
    if min(bounds) <= 0 or max(bounds) >= floor.width:
        raise ValueError("Hyjal Caverns model extends beyond the artwork")
    view = ImageOps.contain(floor.crop(bounds), (982, 648), Image.Resampling.LANCZOS)
    output = Image.new("RGB", (1002, 668), "#1c1c1d")
    output.paste(view, ((1002 - view.width) // 2, (668 - view.height) // 2), view.getchannel("A"))
    jpeg = io.BytesIO()
    output.save(jpeg, format="JPEG", quality=94, subsampling=0)
    picture = jpeg.getvalue()
    receipt = {"areaId": 16597, "parentMapId": PARENT, "name": "Hyjal Caverns · Connecting passages",
               "sha256": digest(picture), "instanceGameMapId": WORLD, "instanceFloor": 2,
               "instanceMapId": map_id, "sourceFloor": 79720, "fragment": True, "positioned": False,
               "evidence": evidence | {"groupId": 79720, "groupFileId": 7385537, "portals": [[0, 0], [2, 4]],
                   "materialTextures": sources["textures"], "groupSha256": sources["groupSha256"]}}
    return picture, receipt


def rootspire_cutaway(native, map_id, evidence):
    root_path = native / "7385605.wmo"
    root = chunks(checked(root_path, SOURCE_HASHES[root_path.name]))
    groups = [placed_group(root, native, index, file_id, group_id, sha)
              for index, (file_id, (group_id, sha)) in enumerate(ROOTSPIRE_GROUPS.items(), 1)]
    # Each record points to the group on the opposite side of the corresponding model portal.
    if [model_portals(root, group) for group in groups] != [((0, 2),), ((0, 1), (1, 0))]:
        raise ValueError("Rootspire entrance is not linked to the Emerald Antechamber")
    _, lower_portal = struct.iter_unpack("<HH4f", root["MOPT"][0])
    start, count, *_ = lower_portal
    vertices = list(struct.iter_unpack("<3f", root["MOPV"][0]))[start:start + count]
    if len(vertices) != 4 or max(z for _, _, z in vertices) >= -70:
        raise ValueError("Unexpected lower Rootspire portal height")

    heading = placed_heading(native, 7385605, 66798487)
    cosine, sine = math.cos(heading), math.sin(heading)

    def project(x, y):
        return 460 + (x * cosine - y * sine) * 8, 460 - (x * sine + y * cosine) * 8

    def texture(file_id):
        return checked(native / f"{file_id}.blp", ROOTSPIRE_TEXTURES[file_id])

    upper, used_upper = render_opaque_model_floor(root, groups, project, (920, 920), texture)
    lower, used_lower = render_opaque_model_floor(root, groups[1:], project, (920, 920), texture,
        elevation=(min(z for _, _, z in vertices) - 1, max(z for _, _, z in vertices)))
    if used_upper | used_lower != ROOTSPIRE_TEXTURES.keys() or not upper.getbbox() or not lower.getbbox():
        raise ValueError("Incomplete material coverage for Rootspire cutaway")

    bounds = ImageChops.lighter(upper.getchannel("A"), lower.getchannel("A")).getbbox()
    output = Image.new("RGB", (1002, 668), "#1c1c1d")
    draw = ImageDraw.Draw(output)
    font = ImageFont.load_default(size=20)
    for center, title, layer in ((251, "Entrance platform", upper), (751, "Lower passage", lower)):
        picture = ImageOps.contain(layer.crop(bounds), (476, 600), Image.Resampling.LANCZOS)
        output.paste(picture, (center - picture.width // 2, 50 + (600 - picture.height) // 2),
                     picture.getchannel("A"))
        draw.text((center, 15), title, fill="#ffffff", anchor="mt", font=font)
    jpeg = io.BytesIO()
    output.save(jpeg, format="JPEG", quality=94, subsampling=0)
    picture = jpeg.getvalue()
    receipt = {"areaId": 16597, "parentMapId": PARENT, "name": "The Rootspire · Entrance and descent",
               "sha256": digest(picture), "instanceGameMapId": WORLD, "instanceFloor": 3,
               "instanceMapId": map_id, "sourceFloor": 79893, "fragment": True, "positioned": False,
               "evidence": evidence | {"portalGroups": [79722, 79893, 83696], "sourceReference": ROOTSPIRE_REFERENCE,
                   "modelGroups": ROOTSPIRE_GROUPS, "materialTextures": ROOTSPIRE_TEXTURES,
                   "lowerPortalElevation": [min(z for _, _, z in vertices), max(z for _, _, z in vertices)]}}
    return picture, receipt


def prepare(addon, bounds_source, native, tables, sections):
    maid, areas, rooms, textures = client_tables(tables, native)
    layout = published_layouts(addon, bounds_source)
    catalogue = json.loads((VENDOR / "raid-diagrams.json").read_bytes())
    maps = {row["instance"]["floor"]: row for row in catalogue["maps"] if row["instance"]["slug"] == "hyjal-summit"}
    charts, pictures = [], {}
    cutaways = {2: undergrove_cutaway, 3: rootspire_cutaway}
    for floor, (source_id, name, area_id, count, grid_hash) in enumerate(FLOORS, 1):
        row = maps[floor]
        instance = row["instance"]
        if (instance["clientKey"], instance["gameMapId"], instance["parentMapId"], instance["floorName"]) != (
                CLIENT, WORLD, PARENT, name):
            raise ValueError("Unexpected companion raid floor identity")
        if not any(int(area["ID"]) == area_id and int(area["ContinentID"]) == WORLD for area in areas):
            raise ValueError("Unexpected raid area")
        values, pieces = read_layout(layout, source_id, WORLD)
        files = {piece[0] for piece in pieces}
        if len(pieces) != count or len(files) != count:
            raise ValueError("Invalid native tile count")
        crop = None
        fragment = floor == 3
        evidence = {}
        if source_id in SURFACES:
            crop = surface_crop(source_id, values, pieces, maid)
            evidence = {"wdtFileId": WDT, "crop": crop}
        else:
            model, file, placement = INTERIORS[source_id]
            model_tiles = {int(tile["FileDataID"]) for tile in textures if int(tile["WMOID"]) == model}
            if not files <= model_tiles or not any(int(room["WMOID"]) == model and room["AreaName_lang"] == name for room in rooms):
                raise ValueError("Unexpected interior model tile membership")
            named_groups = {(int(room["WMOGroupID"]), room["AreaName_lang"]) for room in rooms
                            if int(room["WMOID"]) == model and int(room["AreaTableID"]) == area_id}
            if fragment and not {(79722, "Emerald Antechamber"), (79893, name)} <= named_groups:
                raise ValueError("Unexpected Rootspire room identities")
            if floor == 2 and (79720, "Hyjal Caverns") not in named_groups:
                raise ValueError("Unexpected Hyjal Caverns room identity")
            evidence = {"modelId": model, "modelFileId": file, "placementId": placement, "objectAdtFileId": 7272137}
        jpeg, tiles = render(native, values, pieces, grid_hash, crop)
        pictures[f"instance-section-{row['id']}-{source_id}.jpg"] = jpeg
        charts.append({
            "areaId": area_id, "parentMapId": PARENT, "name": "Emerald Antechamber" if fragment else name,
            "sha256": digest(jpeg), "instanceGameMapId": WORLD, "instanceFloor": floor, "instanceMapId": row["id"],
            "sourceFloor": source_id, "clientFloorArtwork": not fragment, "fragment": fragment,
            "evidence": evidence, "tiles": tiles,
        })
        if prepare_cutaway := cutaways.get(floor):
            cutaway, cutaway_receipt = prepare_cutaway(native, row["id"], evidence)
            charts.append(cutaway_receipt)
            pictures[f"instance-section-{row['id']}-{cutaway_receipt['sourceFloor']}.jpg"] = cutaway

    sources = [{"url": ADDON, "sha256": ADDON_HASH, "layoutEntry": LAYOUT, "layoutSha256": LAYOUT_HASH},
               {"url": BOUNDS_SOURCE, "sha256": BOUNDS_HASH, "boundsEntry": "Mapsterpiece/Data/Dungeons.lua"},
               {"url": ROOTSPIRE_REFERENCE}]
    for name, sha in SOURCE_HASHES.items():
        key, extension = name.split(".")
        url = (f"https://wago.tools/db2/{key}/csv?build={BUILD}" if extension == "csv"
               else f"https://wago.tools/api/casc/{key}?version={BUILD}")
        sources.append({"url": url, "sha256": sha})
    write_instance_previews(sections, CLIENT, charts, pictures, sources)
    print(f"Prepared {len(pictures)} Hyjal Summit views.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("maputils", "mapsterpiece", "native", "tables", "sections"):
        parser.add_argument(argument, type=Path)
    args = parser.parse_args()
    prepare(args.maputils, args.mapsterpiece, args.native, args.tables, args.sections)
