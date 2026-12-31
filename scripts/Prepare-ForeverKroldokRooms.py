"""Extend the Forever cave archive with pinned Krol'dok Stronghold views."""

import argparse
from functools import lru_cache
import io
import json
from math import cos, radians, sin
from pathlib import Path
import runpy
import struct
import zipfile

from PIL import Image, ImageChops, ImageOps

from NativeTerrainDetail import terrain_area_at
from RetailTerrainChunks import chunks


HERE = Path(__file__).resolve().parent
HALL_PLACEMENT = 74159444
HALL_REFERENCE = "https://foreverbase.org/en/db/instance/kroldok-stronghold/"


def project_room(tile, bounds, raw, placement, origin, size, art, expected):
    left, bottom, *_ = bounds
    footprint = art["INSTANCE_ART"]["silhouette"](raw, tile.size, left, bottom + tile.height / 2)
    opacity = art["INSTANCE_ART"]["opacity"](tile)
    intersection = ImageChops.logical_and(footprint, opacity).histogram()[255]
    coverage = intersection / max(1, footprint.histogram()[255])
    if coverage < .92 or intersection < .96 * opacity.histogram()[255]:
        raise ValueError(f"Native room texture does not fit placement {placement[1]}")
    tile = tile.copy()
    tile.putalpha(ImageChops.multiply(tile.getchannel("A"), footprint.convert("L")))

    # The terrain grid is 512 pixels per 1600/3 yards. Interior tiles are two pixels per yard.
    pixels_per_yard = 512 / (1600 / 3)
    x, y = art["model_local_point"](placement, *origin)
    angle = radians(placement[6])
    co, si = cos(angle), sin(angle)
    transform = (2 * si / pixels_per_yard, 2 * co / pixels_per_yard, 2 * (x - left),
                 -2 * co / pixels_per_yard, 2 * si / pixels_per_yard, tile.height - 2 * (y - bottom))
    layer = tile.transform(size, Image.Transform.AFFINE, transform, Image.Resampling.BICUBIC)
    if expected != [round(coverage, 3), list(layer.getbbox() or ())]:
        raise ValueError(f"Unexpected projected extent at placement {placement[1]}")
    return layer


def prepare(tables_folder, terrain, rooms):
    art = runpy.run_path(str(HERE / "Prepare-ForeverCaveArtwork.py"))
    exterior = runpy.run_path(str(HERE / "Prepare-ForeverDungeonExteriors.py"))
    sources = json.loads((HERE / "ForeverKroldokRoomSources.json").read_bytes())
    if sources["build"] != art["BUILD"] or sources["build"] != exterior["BUILD"]:
        raise ValueError("Unexpected Krol'dok source build")
    world_id, wdt_id, area, parent, _, area_ids, grid, count, receipt_name, receipt_hash = next(
        entry for entry in exterior["DUNGEONS"] if entry[0] == 3039)
    tables = art["read_tables"](tables_folder)
    catalogue = json.loads((art["VENDOR"] / "instance-catalog.json").read_bytes())
    world = art["dungeon_identity"](tables, catalogue, world_id, parent)
    if int(world["WdtFileDataID"]) != wdt_id:
        raise ValueError("Unexpected Krol'dok world terrain")

    receipt = json.loads(exterior["checked"](terrain / receipt_name, receipt_hash))
    layout = {"w": "1024", "h": "768", "kind": '"adt"'}
    pieces = [(tile["fileId"], *tile["layout"]) for tile in receipt["tiles"]]
    if len(pieces) != count:
        raise ValueError("Unexpected Krol'dok terrain tile count")
    base, _ = exterior["read_terrain"](terrain, receipt, layout, pieces, area_ids, grid)
    crop = tuple(receipt["crop"])
    canvas = base.crop(crop).convert("RGBA")
    overlays = Image.new("RGBA", canvas.size)
    origin = tuple(cell * (1600 / 3) + pixel / .96 for cell, pixel in zip(grid, crop[:2], strict=True))
    adt_hashes = {tile["wdtPlacements"][0][2]: tile["adtSha256"] for tile in receipt["tiles"]}
    source_files = {}

    @lru_cache(maxsize=None)
    def read(file_id):
        if file_id == wdt_id:
            path, expected = terrain / f"{file_id}.wdt", receipt["wdtSha256"]
        elif file_id in adt_hashes:
            path, expected = terrain / f"{file_id}.adt", adt_hashes[file_id]
        else:
            path, expected = rooms / f"{file_id}.bin", sources["sourceFiles"][str(file_id)]
        data = exterior["checked"](path, expected)
        source_files[file_id] = expected
        return data

    placements = sources["placements"]
    hall = None
    for pid, source in sorted(placements.items(), key=lambda entry: int(entry[0])):
        root_id = source["root"]
        model = sources["models"][str(root_id)]
        placement = art["placed_world_model"](world, wdt_id, source["objectAdt"], source["cell"], int(pid), root_id, read)
        _, native_area = terrain_area_at(wdt_id, int(placement[2] * 16 / (1600 / 3)),
                                         int(placement[4] * 16 / (1600 / 3)), read)
        root = chunks(read(root_id))
        model_id, = struct.unpack_from("<I", root["MOHD"][0], 32)
        if (native_area != area or model_id != model["id"] or
                max(abs(placement[5]), abs(placement[7])) > .01 or placement[-1] != 1024):
            raise ValueError(f"Unexpected native building placement {pid}")
        expected = source["groups"]
        groups, _, _, _ = art["model_groups"](root, tables, model_id, set(map(int, expected)), read,
                                               interior_only=True, reviewed_tiles=set(model["tiles"]))
        if {str(group) for group, _, _, _ in groups} != expected.keys():
            raise ValueError(f"Unexpected room inventory at placement {pid}")
        for group, bounds, raw, texture in sorted(groups, key=lambda group: group[1][2]):
            overlays.alpha_composite(project_room(texture, bounds, raw, placement, origin, canvas.size, art,
                                                  expected[str(group)]))
        if int(pid) == HALL_PLACEMENT:
            hall, hall_evidence = art["dungeon_model_receipt"](
                tables, root, root_id, model_id, placement[16], set(map(int, expected)), read, placement[6],
                interior_only=True, reviewed_tiles=set(model["tiles"]), minimum_coverage=.98)

    canvas.alpha_composite(overlays)
    view = ImageOps.contain(canvas, (990, 656), Image.Resampling.LANCZOS)
    frame = Image.new("RGB", (1002, 668), "#1c1c1d")
    frame.paste(view.convert("RGB"), ((1002 - view.width) // 2, (668 - view.height) // 2))
    output = io.BytesIO()
    frame.save(output, "JPEG", quality=92, subsampling=0)
    overview = output.getvalue()
    if (hall is None or art["digest"](overview) != sources["overviewSha256"] or
            art["digest"](hall) != sources["hallSha256"]):
        raise ValueError("Unexpected Krol'dok room preview")

    identity = {"areaId": area, "parentMapId": parent, "instanceGameMapId": world_id, "instanceFloor": 1}
    charts = [
        {**identity, "name": "Stronghold overview · Open interiors", "sha256": sources["overviewSha256"],
         "terrainCropReceiptSha256": receipt_hash, "roomPlacements": placements, "sourceFiles": dict(sorted(source_files.items())),
         "terrainLayoutSource": exterior["ADDON"], "terrainLayoutSourceSha256": exterior["ADDON_HASH"]},
        {**identity, "name": "Overlord Mugg's hall", "placementId": HALL_PLACEMENT, **hall_evidence,
         "sourceReference": HALL_REFERENCE},
    ]
    return charts, {f"instance-floor-{world_id}-1.jpg": overview, f"instance-room-{world_id}-{HALL_PLACEMENT}.jpg": hall}


def update_archive(baseline, output, charts, pictures):
    bundle = io.BytesIO()
    with zipfile.ZipFile(baseline) as original, zipfile.ZipFile(bundle, "w", zipfile.ZIP_DEFLATED) as updated:
        manifest = json.loads(original.read("manifest.json"))
        if manifest["clientKey"] != "Forever/1.60.1/71619":
            raise ValueError("Unexpected base cave archive client")
        known = {(chart["instanceGameMapId"], chart["name"]) for chart in charts}
        manifest["charts"] = [chart for chart in manifest["charts"]
                              if (chart.get("instanceGameMapId"), chart["name"]) not in known] + charts
        for entry in original.infolist():
            if entry.filename != "manifest.json" and entry.filename not in pictures:
                updated.writestr(entry, original.read(entry))
        for name, picture in pictures.items():
            updated.writestr(zipfile.ZipInfo(name), picture)
        updated.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")), zipfile.ZIP_DEFLATED)
    output.write_bytes(bundle.getbuffer())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("tables", "terrain", "rooms", "baseline", "output"):
        parser.add_argument(argument, type=Path)
    args = parser.parse_args()
    update_archive(args.baseline, args.output, *prepare(args.tables, args.terrain, args.rooms))
