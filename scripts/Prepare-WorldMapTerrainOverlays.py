"""Place reviewed original terrain in otherwise unavailable world map artwork."""

import argparse
from contextlib import closing, ExitStack
import hashlib
import io
import json
from pathlib import Path
import runpy
import zipfile

from PIL import Image, ImageChops, ImageDraw, ImageFilter

from MapArchiveStorage import MapArchiveStorage
from NativeTerrainDetail import lift_terrain_shadows, terrain_window

ROOT = Path(__file__).resolve().parents[1]
RETAIL = {76: (1256,), 1317: (1256,), 108: (3978, 3976, 3974, 3975, 3697),
          194: (4767, 4771, 4770, 4768, 4766, 4822, 4773, 4772)}
FOREVER = {2521: (16635, 17678, 16623, 16626), 2548: (16734,), 1412: (358,),
           1434: (301, 1578, 43, 104), 1417: (328,), 1413: (391,), 1447: (1230, 1227)}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def checked(data, expected):
    if digest(data) != expected.lower():
        raise ValueError(f"Source does not match {expected}")
    return data


def frame_bounds(row):
    return tuple(16 * (32 - float(row[f"Region_{slot}"]) / (1600 / 3)) for slot in (4, 3, 1, 0))


def render_area(size, frame, chart, read_file):
    area = chart["areaId"]
    files = chart["sourceFiles"]

    def read(file_id):
        return checked(read_file(file_id), files[str(file_id)])

    crop = chart["boundsInChunks"]
    tile_pixels = chart.get("tilePixels", 512)
    image, tiles, areas = terrain_window(chart["wdtFileId"], crop, read, tile_pixels=tile_pixels,
                                         fit_native_crop=chart.get("preservedAspect", False))
    area_cells = [(x, y) for x, y, value in areas if value == area and crop[0] <= x < crop[2] and crop[1] <= y < crop[3]]
    if tiles != chart["tiles"] or len(area_cells) != chart["areaChunks"]:
        raise ValueError(f"Unexpected terrain inventory for {area}")
    if gamma := chart.get("toneGamma"):
        image = lift_terrain_shadows(image, gamma)
    mask = Image.new("L", image.size)
    draw = ImageDraw.Draw(mask)
    chunk_pixels = tile_pixels // 16
    for x, y in area_cells:
        left, top = (x - crop[0]) * chunk_pixels, (y - crop[1]) * chunk_pixels
        draw.rectangle((left, top, left + chunk_pixels - 1, top + chunk_pixels - 1), fill=255)
    extent = tuple((edge - crop[i % 2]) * chunk_pixels for i, edge in enumerate(frame))
    terrain = image.transform(size, Image.Transform.EXTENT, extent, Image.Resampling.BICUBIC).convert("RGBA")
    area_mask = mask.transform(size, Image.Transform.EXTENT, extent, Image.Resampling.NEAREST)
    # Feather only inward and keep the original illustration visible beneath the terrain.
    softened = area_mask.filter(ImageFilter.GaussianBlur(6)).point(lambda value: value * 0.62)
    visibility = terrain.convert("L").point(lambda value: min(255, max(0, (value - 12) * 13)))
    return terrain, ImageChops.multiply(ImageChops.multiply(area_mask, softened), visibility)


def render_map(base_bytes, base_hash, rows, charts, ids, read_file, frame_id, build):
    with Image.open(io.BytesIO(checked(base_bytes, base_hash))) as original:
        size = original.size
    overlay = Image.new("RGBA", size)
    evidence = []
    for id in ids:
        chart = charts[id]
        row = rows[chart["parentAssignmentId"]]
        parent = chart["parentMapId"]
        world = chart.get("gameMapId", chart["mapId"])
        if (row["UiMapID"], row["MapID"], row["OrderIndex"]) != (str(parent), str(world), "0"):
            raise ValueError(f"Unverified geographic frame for {id}")
        bounds = frame_bounds(row)
        if parent != frame_id:
            alias, = (r for r in rows.values() if r["UiMapID"] == str(frame_id) and r["MapID"] == str(world)
                      and r["OrderIndex"] == "0" and frame_bounds(r) == bounds)
            assignment = int(alias["ID"])
        else:
            assignment = int(row["ID"])
        terrain, mask = render_area(size, bounds, chart, read_file)
        terrain.putalpha(mask)
        overlay.alpha_composite(terrain)
        evidence.append({"areaId": id, "gameMapId": world, "wdtFileId": chart["wdtFileId"], "assignmentId": assignment,
                         "boundsInChunks": chart["boundsInChunks"], "sourceFiles": chart["sourceFiles"]})
    box = overlay.getchannel("A").getbbox()
    if not box:
        raise ValueError(f"No usable terrain in map {frame_id}")
    encoded = io.BytesIO()
    overlay.crop(box).save(encoded, "PNG", optimize=True)
    pixels = encoded.getvalue()
    receipt = {"mapId": frame_id, "clientKey": build, "baseHashes": [base_hash], "frameWidth": size[0],
               "frameHeight": size[1], "x": box[0], "y": box[1], "sha256": digest(pixels), "areas": evidence}
    return receipt, pixels


def write_archive(output, maps, rows, charts, base, read, client):
    with zipfile.ZipFile(output, "w") as archive:
        for id, areas in sorted(maps.items()):
            base_bytes, base_hash = base(id)
            receipt, png = render_map(base_bytes, base_hash, rows, charts, areas, read, id, client)
            archive.writestr(zipfile.ZipInfo(f"{id}.json"), json.dumps(receipt), zipfile.ZIP_DEFLATED)
            archive.writestr(zipfile.ZipInfo(f"{id}.png"), png)
            print(f"{client} map {id}: {len(areas)} areas, {len(png)} bytes", flush=True)


def retail(source, output):
    vendor = ROOT / "vendor/retail"
    tools = runpy.run_path(str(ROOT / "scripts/Prepare-RetailMinimapFrames.py"))
    with ExitStack() as stack:
        refs = stack.enter_context(zipfile.ZipFile(vendor / "references.zip"))
        manifest = {receipt["file"]: receipt for receipt in json.loads(refs.read("manifest.json"))}
        rows = {int(row["ID"]): row for row in tools["read_table"](refs, "UiMapAssignment", manifest)}
        frames = stack.enter_context(zipfile.ZipFile(vendor / "minimap-frames.zip"))
        charts = {area: json.loads(frames.read(f"terrain-{area}.json")) for area in set(sum(RETAIL.values(), ()))}
        reveal = {index: stack.enter_context(zipfile.ZipFile(vendor / f"revealed-maps/{index}.zip")) for index in range(4)}

        def base(id):
            pack = reveal[id % 4]
            receipt = json.loads(pack.read(f"{id}.json"))
            if receipt["mapId"] != id or receipt["build"] != tools["BUILD"] or not receipt["overlayIds"]:
                raise ValueError(f"Unverified Retail base {id}")
            return pack.read(f"{id}.jpg"), receipt["sha256"]

        folder = source / "legacy-exploration-terrain-review"
        version, build = tools["BUILD"].rsplit(".", 1)
        write_archive(output, RETAIL, rows, charts, base, lambda id: (folder / f"{id}.casc").read_bytes(),
                      f"Retail/{version}/{build}")


def forever(source, output, library, game):
    vendor = ROOT / "vendor/maps"
    tools = runpy.run_path(str(ROOT / "scripts/Prepare-ForeverCaveArtwork.py"))
    tables = tools["read_tables"](source, {"UiMapAssignment": tools["TABLES"]["UiMapAssignment"]})
    rows = {int(row["ID"]): row for row in tables["UiMapAssignment"]}
    catalog = {row["id"]: row for row in json.loads((vendor / "catalog.json").read_text(encoding="utf-8-sig"))}
    charts = {}
    for name in ("approach-art", "regional-terrain"):
        with zipfile.ZipFile(vendor / f"{name}.zip") as archive:
            manifest = json.loads(archive.read("manifest.json"))
            if manifest["clientKey"] != tools["CLIENT"]:
                raise ValueError(f"Unverified Forever terrain {name}")
            for chart in manifest["charts"]:
                if chart.get("terrainMinimap") and chart["areaId"] in FOREVER.get(chart["parentMapId"], ()):
                    charts[chart["areaId"]] = chart

    def base(id):
        return (vendor / f"{id}.jpg").read_bytes(), catalog[id]["artSha256"]

    with closing(MapArchiveStorage(library, game, "wowf", "_forever_", tools["BUILD"])) as storage:
        write_archive(output, FOREVER, rows, charts, base, storage.read, tools["CLIENT"])


def stage_packs(edition, layers, directory):
    directory.mkdir(parents=True, exist_ok=True)
    files = (ROOT / "vendor/retail/revealed-maps").glob("*.zip") if edition == "retail" else (
        ROOT / "vendor/maps/exploration-art.zip",)
    with zipfile.ZipFile(layers) as overlays:
        for path in sorted(files):
            selected = [name for name in overlays.namelist()
                        if edition == "forever" or int(name.split(".")[0]) % 4 == int(path.stem)]
            if not selected:
                continue
            with zipfile.ZipFile(path) as previous, zipfile.ZipFile(directory / path.name, "w") as archive:
                for item in previous.infolist():
                    if ".terrain." not in item.filename:
                        archive.writestr(item, previous.read(item))
                for name in selected:
                    stem, extension = name.split(".")
                    compression = zipfile.ZIP_DEFLATED if extension == "json" else zipfile.ZIP_STORED
                    archive.writestr(zipfile.ZipInfo(f"{stem}.terrain.{extension}"), overlays.read(name), compression)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="edition", required=True)
    for edition in ("retail", "forever"):
        command = sub.add_parser(edition)
        command.add_argument("source", type=Path)
        command.add_argument("output", type=Path)
        command.add_argument("--stage-packs", type=Path)
        if edition == "forever":
            command.add_argument("library")
            command.add_argument("game")
    args = vars(parser.parse_args())
    edition = args.pop("edition")
    stage = args.pop("stage_packs")
    (retail if edition == "retail" else forever)(**args)
    if stage is not None:
        stage_packs(edition, args["output"], stage)
