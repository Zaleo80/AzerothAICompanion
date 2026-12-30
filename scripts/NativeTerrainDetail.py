"""Render display-only terrain details from exact client minimap tiles."""

import hashlib
import io
import struct

from PIL import Image, ImageEnhance, ImageOps

from RetailTerrainChunks import chunks


def terrain_detail(tables, target, read, *, expected_outside_parent=0, tile_pixels=512, fit_native_crop=False, shadow_gamma=None):
    canvas, receipt = terrain_detail_source(tables, target, read, expected_outside_parent=expected_outside_parent,
                                            tile_pixels=tile_pixels, fit_native_crop=fit_native_crop)
    if shadow_gamma is not None:
        canvas = lift_terrain_shadows(canvas, shadow_gamma)
        receipt["toneGamma"] = shadow_gamma
    if fit_native_crop:
        canvas = ImageOps.pad(canvas, (1002, 668), Image.Resampling.LANCZOS, color=(23, 26, 29))
        receipt["preservedAspect"] = True
    picture = terrain_jpeg(canvas)
    return picture, {"areaId": receipt["areaId"], "parentMapId": receipt["parentMapId"], "name": receipt["name"],
                     "sha256": hashlib.sha256(picture).hexdigest()} | receipt


def terrain_detail_source(tables, target, read, *, expected_outside_parent=0, tile_pixels=512, fit_native_crop=False):
    area_id, parent_id, bounds, expected_count = target
    area, = (r for r in tables["AreaTable"] if int(r["ID"]) == area_id)
    parent, = (r for r in tables["UiMap"] if int(r["ID"]) == parent_id and r["System"] == "0" and r["Type"] in {"2", "3"})
    world, = (r for r in tables["Map"] if r["ID"] == area["ContinentID"] and r["InstanceType"] == "0")
    parent_area = "0" if parent["Type"] == "2" else area["ParentAreaID"]
    assignment, = (r for r in tables["UiMapAssignment"] if r["UiMapID"] == parent["ID"] and r["OrderIndex"] == "0"
                   and r["MapID"] == world["ID"] and r["AreaID"] == parent_area)
    west, north, east, south = (16 * (32 - float(assignment[f"Region_{i}"]) / (1600 / 3)) for i in (4, 3, 1, 0))
    left, top, right, bottom = bounds
    # A display-only crop may include edge pixels of a chunk whose centre is inside the parent.
    chunk_tolerance = .5001 if fit_native_crop else .0001
    inside_parent = (west - chunk_tolerance <= left < right <= east + chunk_tolerance
                     and north - chunk_tolerance <= top < bottom <= south + chunk_tolerance)
    if not inside_parent and not 0 < expected_outside_parent < expected_count:
        raise ValueError(f"Unexpected terrain crop in parent map {parent_id}")

    wdt_id = int(world["WdtFileDataID"])
    canvas, tiles, area_cells = terrain_window(wdt_id, bounds, read, tile_pixels=tile_pixels, fit_native_crop=fit_native_crop)
    cells = [(x, y) for x, y, area_value in area_cells if area_value == area_id]
    if len(cells) != expected_count or not all(left <= x < right and top <= y < bottom for x, y in cells):
        raise ValueError(f"Unexpected native terrain footprint for area {area_id}")
    edge_evidence = {}
    if expected_outside_parent or fit_native_crop:
        outside = sum(not (west <= x + .5 < east and north <= y + .5 < south) for x, y in cells)
        if outside != expected_outside_parent:
            raise ValueError(f"Unexpected terrain footprint outside parent map {parent_id}")
        if outside:
            edge_evidence["outsideParentChunks"] = outside
    tile_evidence = {"tilePixels": tile_pixels} if tile_pixels != 512 else {}
    return canvas, {"areaId": area_id, "parentMapId": parent_id, "name": area["AreaName_lang"],
                    "mapId": int(world["ID"]), "wdtFileId": wdt_id,
                    "parentAssignmentId": int(assignment["ID"]), "terrainMinimap": True,
                    "boundsInChunks": bounds, "areaChunks": len(cells), "tiles": tiles} | edge_evidence | tile_evidence



def terrain_areas(adt, read):
    parts = chunks(read(adt))["MCNK"]
    if len(parts) != 256:
        raise ValueError(f"Invalid terrain area inventory in tile {adt}")
    for i, part in enumerate(parts):
        col, row = struct.unpack_from("<II", part, 4)
        if (col, row) != (i % 16, i // 16):
            raise ValueError(f"Invalid terrain chunk coordinates in tile {adt}")
        area_id, = struct.unpack_from("<I", part, 52)
        yield col, row, area_id


def terrain_area_at(wdt_id, chunk_x, chunk_y, read):
    if not (0 <= chunk_x < 1024 and 0 <= chunk_y < 1024):
        raise ValueError("Invalid native terrain chunk coordinates")
    grid, = chunks(read(wdt_id))["MAID"]
    if len(grid) != 64 * 64 * 32:
        raise ValueError("Invalid terrain detail world grid")
    x, col = divmod(chunk_x, 16)
    y, row = divmod(chunk_y, 16)
    adt, = struct.unpack_from("<I", grid, (y * 64 + x) * 32)
    _, _, area_id = tuple(terrain_areas(adt, read))[row * 16 + col]
    return adt, area_id


def terrain_window(wdt_id, bounds, read, *, tile_pixels=512, fit_native_crop=False):
    left, top, right, bottom = bounds
    if not (tile_pixels in {256, 512} and 0 <= left < right <= 1024 and 0 <= top < bottom <= 1024 and
            (fit_native_crop or 2 * (right - left) == 3 * (bottom - top))):
        raise ValueError("Invalid native terrain detail bounds")
    grid, = chunks(read(wdt_id))["MAID"]
    if len(grid) != 64 * 64 * 32:
        raise ValueError("Invalid terrain detail world grid")
    first_x, last_x = left // 16, (right - 1) // 16
    first_y, last_y = top // 16, (bottom - 1) // 16
    canvas = Image.new("RGB", ((last_x - first_x + 1) * tile_pixels, (last_y - first_y + 1) * tile_pixels))
    tiles, area_cells = [], []
    for y in range(first_y, last_y + 1):
        for x in range(first_x, last_x + 1):
            adt, *_, file_id = struct.unpack_from("<8I", grid, (y * 64 + x) * 32)
            area_cells.extend((16 * x + col, 16 * y + row, area_id)
                              for col, row, area_id in terrain_areas(adt, read))
            with Image.open(io.BytesIO(read(file_id))) as tile:
                if tile.format != "BLP" or tile.size != (tile_pixels, tile_pixels):
                    raise ValueError(f"Invalid native terrain detail tile {file_id}")
                canvas.paste(tile.convert("RGB"), ((x - first_x) * tile_pixels, (y - first_y) * tile_pixels))
            tiles.append({"x": x, "y": y, "adtFileId": adt, "fileId": file_id})
    chunk_pixels = tile_pixels // 16
    crop = tuple((value - 16 * origin) * chunk_pixels for value, origin in zip(bounds, (first_x, first_y, first_x, first_y)))
    return canvas.crop(crop), tiles, area_cells


def terrain_with_interiors(surface, bounds, layers, *, brightness):
    # The published position checks use two pixels per yard. Match that scale
    # before combining the original floor textures with the client terrain.
    left, top, right, bottom = bounds
    yards_per_chunk = (1600 / 3) / 16
    world_left, world_top = (51200 / 3 - edge * yards_per_chunk for edge in (left, top))
    size = tuple(round(span * yards_per_chunk * 2) for span in (right - left, bottom - top))
    canvas = ImageEnhance.Brightness(surface).enhance(brightness).resize(size, Image.Resampling.LANCZOS).convert("RGBA")
    for identity, interior, model_bounds in layers:
        _, _, world_x_max, world_y_max = model_bounds
        x, y = round((world_left - world_y_max) * 2), round((world_top - world_x_max) * 2)
        if not (0 <= x <= canvas.width - interior.width and 0 <= y <= canvas.height - interior.height):
            raise ValueError(f"Placement {identity} exceeds the terrain overview")
        canvas.alpha_composite(interior, (x, y))
    return terrain_jpeg(canvas.convert("RGB"))


def lift_terrain_shadows(canvas, gamma):
    lookup = [round(255 * (value / 255) ** gamma) for value in range(256)]
    return canvas.point(lookup * 3)


def terrain_jpeg(canvas, *, optimize=False):
    output = io.BytesIO()
    canvas.resize((1002, 668), Image.Resampling.LANCZOS).save(output, "JPEG", quality=94, optimize=optimize)
    return output.getvalue()
