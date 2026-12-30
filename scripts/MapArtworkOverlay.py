"""Compose authored map overlays without changing their client coordinates."""

import io

from PIL import Image


TILE_SIZE = 256


def coordinates(row):
    return int(row["ColIndex"]), int(row["RowIndex"])


def painted_size(overlay, tiles, read_tile, frame_size):
    """Reduce oversized metadata only where the native grid proves empty padding."""
    declared = tuple(int(overlay[key]) for key in ("TextureWidth", "TextureHeight"))
    occupied = [(coordinates(tile), int(tile["FileDataID"])) for tile in tiles if int(tile["FileDataID"])]
    if not occupied:
        return None
    sizes = list(declared)
    for axis, limit in enumerate((3840, 2560)):
        if declared[axis] <= limit:
            continue
        edge = max(cell[axis] for cell, _ in occupied)
        edge_sizes = set()
        for cell, file_id in occupied:
            if cell[axis] != edge:
                continue
            with Image.open(io.BytesIO(read_tile(file_id)[0])) as decoded:
                if decoded.format != "BLP" or not all(0 < part <= TILE_SIZE for part in decoded.size):
                    return None
                edge_sizes.add(decoded.size[axis])
        if len(edge_sizes) != 1:
            return None
        sizes[axis] = min(declared[axis], edge * TILE_SIZE + edge_sizes.pop())
    offsets = (int(overlay["OffsetX"]), int(overlay["OffsetY"]))
    if any(offset < 0 or offset + size > extent for offset, size, extent in zip(offsets, sizes, frame_size)):
        return None
    return tuple(sizes)


def render_patch(overlay, tiles, read_tile, frame_size):
    width, height = (int(overlay[key]) for key in ("TextureWidth", "TextureHeight"))
    if width <= 0 or height <= 0:
        return None
    columns = range((width + TILE_SIZE - 1) // TILE_SIZE)
    rows = range((height + TILE_SIZE - 1) // TILE_SIZE)
    if len(tiles) != len(columns) * len(rows):
        return None
    expected = {(x, y) for y in rows for x in columns}
    if {coordinates(tile) for tile in tiles} != expected:
        return None
    if width > 3840 or height > 2560:
        size = painted_size(overlay, tiles, read_tile, frame_size)
        if size is None:
            return None
        width, height = size
    patch = Image.new("RGBA", (width, height))
    for tile in tiles:
        file_id = int(tile["FileDataID"])
        if file_id == 0:
            continue
        column, row = coordinates(tile)
        x, y = column * TILE_SIZE, row * TILE_SIZE
        tile_width, tile_height = min(TILE_SIZE, width - x), min(TILE_SIZE, height - y)
        data, _ = read_tile(file_id)
        with Image.open(io.BytesIO(data)) as decoded:
            if (decoded.format != "BLP" or not tile_width <= decoded.width <= TILE_SIZE
                    or not tile_height <= decoded.height <= TILE_SIZE):
                # Some legacy records link tiles whose dimensions do not fit their
                # declared grid. Exclude the whole patch rather than reorder it.
                return None
            patch.paste(decoded.convert("RGBA").crop((0, 0, tile_width, tile_height)), (x, y))
    return patch if patch.getbbox() else None
