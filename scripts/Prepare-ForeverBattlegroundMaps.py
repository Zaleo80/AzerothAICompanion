"""Prepare display-only battleground maps from a pinned, read-only Forever archive."""
import csv
import hashlib
import io
import json
from pathlib import Path
import re
import runpy
import sys
import zipfile

from PIL import Image
from MapArchiveStorage import MapArchiveStorage
from MapArtworkOverlay import coordinates, render_patch

BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"
OPENMAP = "https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/"
ADDON_URL = OPENMAP + "OpenMap/Data/Forever/Battlegrounds.lua"
TILE_YARDS = 1600 / 3
TILE_PIXELS = 256
FRAME_SIZE = (1002, 668)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def table_bytes(path, expected):
    data = path.read_bytes()
    if digest(data) != expected:
        raise ValueError(f"Unexpected source digest for {path.name}")
    return data


def table(file, expected):
    data = table_bytes(VENDOR / file, expected)
    return list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))


def addon_records(raw):
    body = raw.decode("utf-8").split("ns.MapBattlegrounds = {", 1)[1]
    entry = re.compile(
        r'\s*\[(\d+)\] = \{ (\d+), "([^"]+)", \{ ([^{}]+) \}, \{ 0, 0, 1, 1 \}, '
        r'\{([^{}]+)\}, \{ [^{}]+ \} \},')
    records = list(entry.finditer(body))
    if not records or entry.sub("", body).strip() != "}" or len(records) > 16:
        raise ValueError("Unexpected OpenMap battleground table")
    for record in records:
        ui, world, name, bounds, tiles = record.groups()
        tile_pairs = re.findall(r"\[(\d+)\] = (\d+),", tiles)
        grid = {divmod(int(cell), 64): int(file_id) for cell, file_id in tile_pairs}
        if not grid or len(grid) != len(tile_pairs) or any(x >= 64 or file_id <= 0 for (x, _), file_id in grid.items()):
            raise ValueError(f"Unexpected OpenMap tile grid for {ui}")
        if re.sub(r"\[(\d+)\] = (\d+),", "", tiles).strip():
            raise ValueError(f"Unparsed OpenMap tile data for {ui}")
        yield int(ui), int(world), name, tuple(float(v) for v in bounds.split(",")), grid


def render(storage, archive, grid, bounds):
    first_x, last_x = min(x for x, _ in grid), max(x for x, _ in grid)
    first_y, last_y = min(y for _, y in grid), max(y for _, y in grid)
    canvas = Image.new("RGB", ((last_x - first_x + 1) * TILE_PIXELS, (last_y - first_y + 1) * TILE_PIXELS),
                       (27, 35, 38))
    sources = []
    for (x, y), file_id in sorted(grid.items()):
        raw = storage.read(file_id)
        with Image.open(io.BytesIO(raw)) as tile:
            if tile.format != "BLP" or tile.size not in {(256, 256), (512, 512)}:
                raise ValueError(f"Unexpected battleground tile {file_id}: {tile.format} {tile.size}")
            pixels = tile.convert("RGB").resize((TILE_PIXELS, TILE_PIXELS), Image.Resampling.LANCZOS)
            canvas.paste(pixels, ((x - first_x) * TILE_PIXELS, (y - first_y) * TILE_PIXELS))
        archive.writestr(zipfile.ZipInfo(f"{file_id}.blp"), raw, zipfile.ZIP_DEFLATED)
        sources.append({"fileDataId": file_id, "x": x, "y": y, "sha256": digest(raw)})

    south, east, north, west = bounds
    west_edge, north_edge = (32 - first_x) * TILE_YARDS, (32 - first_y) * TILE_YARDS
    scale = TILE_PIXELS / TILE_YARDS
    rect = ((west_edge - west) * scale, (north_edge - north) * scale,
            (west_edge - east) * scale, (north_edge - south) * scale)
    frame = canvas.transform(FRAME_SIZE, Image.Transform.EXTENT, rect,
                             resample=Image.Resampling.BICUBIC, fillcolor=(27, 35, 38))
    output = io.BytesIO()
    frame.save(output, format="JPEG", quality=90, optimize=True)
    return output.getvalue(), sources


def read_artwork_tables(source):
    pinned = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverFlightArtwork.py")))["TABLE_HASHES"]
    hashes = {name: pinned[name] for name in ("UiMapXMapArt", "UiMapArt", "UiMapArtStyleLayer", "UiMapArtTile")}
    hashes.update(WorldMapOverlay="d8c884864504ab54d7dc1e048fd4e49e41177bee5cce3d43d8ee3c339e284d85",
                  WorldMapOverlayTile="31d8b8c4cae7a1afd312f13a74ba75a461042e00b6e69e2b63809ce9809df02f")
    tables, sources = {}, []
    for name, sha256 in hashes.items():
        path = source / f"{name}.csv"
        data = table_bytes(path, sha256)
        tables[name] = list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))
        sources.append({"url": f"https://wago.tools/db2/{name}/csv?build={BUILD}",
                        "sha256": sha256, "retrievedAt": int(path.stat().st_mtime)})
    return tables, sources


def render_authored(storage, archive, tables, ui):
    links = [row for row in tables["UiMapXMapArt"] if int(row["UiMapID"]) == ui]
    if len(links) != 1 or links[0]["PhaseID"] != "0":
        raise ValueError(f"Unresolved authored battleground art for {ui}")
    art_id = links[0]["UiMapArtID"]
    art, = (row for row in tables["UiMapArt"] if row["ID"] == art_id)
    style, = (row for row in tables["UiMapArtStyleLayer"]
              if row["UiMapArtStyleID"] == art["UiMapArtStyleID"] and row["LayerIndex"] == "0")
    frame_size = tuple(int(style[key]) for key in ("LayerWidth", "LayerHeight"))
    tile_width, tile_height = (int(style[key]) for key in ("TileWidth", "TileHeight"))
    if frame_size != FRAME_SIZE or (tile_width, tile_height) != (TILE_PIXELS, TILE_PIXELS):
        raise ValueError(f"Unexpected authored battleground frame for {ui}")

    sources = {}
    def read_tile(file_id):
        raw = storage.read(file_id)
        if file_id not in sources:
            archive.writestr(zipfile.ZipInfo(f"authored/{file_id}.blp"), raw, zipfile.ZIP_DEFLATED)
            sources[file_id] = digest(raw)
        return raw, sources[file_id]

    frame = Image.new("RGBA", frame_size)
    base_tiles = [row for row in tables["UiMapArtTile"]
                  if row["UiMapArtID"] == art_id and row["LayerIndex"] == "0"]
    expected = {(x, y) for x in range((frame_size[0] + tile_width - 1) // tile_width)
                for y in range((frame_size[1] + tile_height - 1) // tile_height)}
    if len(base_tiles) != len(expected) or {coordinates(row) for row in base_tiles} != expected:
        raise ValueError(f"Incomplete authored battleground base for {ui}")
    for tile in base_tiles:
        column, row = coordinates(tile)
        x, y = column * tile_width, row * tile_height
        pixels, _ = read_tile(int(tile["FileDataID"]))
        with Image.open(io.BytesIO(pixels)) as image:
            width, height = min(tile_width, frame_size[0] - x), min(tile_height, frame_size[1] - y)
            if image.format != "BLP" or image.width < width or image.height < height:
                raise ValueError(f"Invalid authored battleground base tile for {ui}")
            frame.paste(image.convert("RGBA").crop((0, 0, width, height)), (x, y))

    overlays = [row for row in tables["WorldMapOverlay"] if row["UiMapArtID"] == art_id
                and row["Flags"] in {"0", "4"} and row["PlayerConditionID"] == "0"]
    for overlay in overlays:
        tiles = [tile for tile in tables["WorldMapOverlayTile"]
                 if tile["WorldMapOverlayID"] == overlay["ID"] and tile["LayerIndex"] == "0"]
        patch = render_patch(overlay, tiles, read_tile, frame_size)
        if patch is None:
            raise ValueError(f"Incomplete battleground overlay {overlay['ID']}")
        frame.alpha_composite(patch, (int(overlay["OffsetX"]), int(overlay["OffsetY"])))

    encoded = io.BytesIO()
    frame.convert("RGB").save(encoded, "JPEG", quality=90, optimize=True)
    return encoded.getvalue(), {"artId": int(art_id), "overlayIds": [int(row["ID"]) for row in overlays],
                                "tileSources": sorted(sources.items())}


def prepare(library, folder, archive_path, source, output):
    addon_digest = "875ad9673a280a2e01f969d030005d975af4c2d52ebfe34e2f593c5a157b6c96"
    addon = table_bytes(VENDOR / "openmap/openmap-battlegrounds.lua", addon_digest)
    map_digest = "1f4aac70eaac015b1d2d0ea0faf6e3d7fb2cf7afdf45e5bb6772d9b80a72346b"
    assignment_digest = "79267e8be8034e47daab14350411b3acc0b1f64e86efc9d821a217497254ca0a"
    maps = {int(row["ID"]): row for row in table("UiMap-1.60.1.71139.csv", map_digest)}
    assignments = table("UiMapAssignment-1.60.1.71139.csv", assignment_digest)
    manifest = {"clientKey": CLIENT, "sources": [
        {"url": ADDON_URL, "sourceBuild": "1.60.1.70959", "sha256": addon_digest},
        {"url": f"https://wago.tools/db2/UiMap/csv?build={BUILD}", "sha256": map_digest},
        {"url": f"https://wago.tools/db2/UiMapAssignment/csv?build={BUILD}", "sha256": assignment_digest},
    ], "maps": [], "links": [], "tiles": {}}
    images = {}
    artwork, artwork_sources = read_artwork_tables(source)
    manifest["sources"].extend(artwork_sources)
    manifest["authored"] = {}
    original_tiles = io.BytesIO()
    storage = MapArchiveStorage(library, folder, "wowf", "_forever_", BUILD)
    try:
        with zipfile.ZipFile(original_tiles, "w") as archive:
            for ui, world, name, approximate, grid in addon_records(addon):
                info = maps[ui]
                matched = [row for row in assignments if int(row["UiMapID"]) == ui]
                if ui in images or info["System"] != "0" or info["Type"] != "6" or info["Name_lang"] != name or len(matched) != 1:
                    raise ValueError(f"Unresolved Forever battleground identity {ui}")
                row = matched[0]
                frame = tuple(float(row["Region_" + axis]) for axis in ("0", "1", "3", "4"))
                if (int(row["MapID"]) != world or tuple(round(v, 2) for v in frame) != approximate
                        or tuple(float(row[k]) for k in ("UiMin_0", "UiMin_1", "UiMax_0", "UiMax_1")) != (0, 0, 1, 1)):
                    raise ValueError(f"Mismatched Forever battleground frame {ui}")
                if ui == 1459:
                    jpeg, receipt = render_authored(storage, archive, artwork, ui)
                    if receipt["overlayIds"] != [5517, 5518, 5519]:
                        raise ValueError("Incomplete Alterac Valley exploration artwork")
                    manifest["authored"][str(ui)] = receipt
                    image_source = f"casc://wowf/{BUILD}/ui-map-art/{receipt['artId']}"
                    source_url = f"https://wago.tools/db2/UiMapXMapArt?build={BUILD}"
                else:
                    jpeg, tiles = render(storage, archive, grid, frame)
                    manifest["tiles"][str(ui)] = tiles
                    image_source = f"casc://wowf/{BUILD}/minimap/{world}"
                    source_url = ADDON_URL
                images[ui] = jpeg
                manifest["maps"].append({"id": ui, "name": name, "imageSource": image_source,
                                         "sourceUrl": source_url, "artSha256": digest(jpeg), "points": []})
                manifest["links"].append({"mapId": ui, "parentMapId": int(info["ParentUiMapID"]),
                                          "name": name, "bounds": None, "kind": "Battleground"})
    finally:
        storage.close()

    with archive_path.open("xb") as retained:
        retained.write(original_tiles.getbuffer())
    output.mkdir(parents=True, exist_ok=True)
    for ui, jpeg in images.items():
        (output / f"{ui}.jpg").write_bytes(jpeg)
    (output / "battlegrounds.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Prepared {len(images)} battleground maps for {CLIENT}.")


if __name__ == "__main__":
    prepare(sys.argv[1], sys.argv[2], Path(sys.argv[3]), Path(sys.argv[4]),
            Path(sys.argv[5]) if len(sys.argv) > 5 else VENDOR)
