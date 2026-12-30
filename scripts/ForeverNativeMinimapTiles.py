"""Render the published placements of exact Forever native minimap textures."""

import hashlib
import io

from PIL import Image


def render(rows, source, receipts, *, fit_to_art=False):
    background = (22, 26, 29, 255)
    frame = Image.new("RGBA", (2004, 1336), (0, 0, 0, 0) if fit_to_art else background)
    for row in sorted(rows, key=lambda row: row[13]):
        tile_id, x, y, width, height, ulx, uly, llx, lly, urx, ury, lrx, lry, *_ = row
        if abs(lrx - (llx + urx - ulx)) > .001 or abs(lry - (lly + ury - uly)) > .001:
            raise ValueError(f"Non-affine tile coordinates for {tile_id}")
        file_id = int(tile_id)
        raw = (source / f"{file_id}.blp").read_bytes()
        if hashlib.sha256(raw).hexdigest() != receipts[file_id]["sha256"]:
            raise ValueError(f"Unverified Forever texture {file_id}")
        with Image.open(io.BytesIO(raw)) as tile:
            if tile.format != "BLP" or max(tile.size) > 1024:
                raise ValueError(f"Unexpected tile dimensions for {file_id}")
            dx, dy = round(x * 2), round(y * 2)
            dw, dh = round((x + width) * 2) - dx, round((y + height) * 2) - dy
            affine = ((urx - ulx) * tile.width / dw, (llx - ulx) * tile.width / dh, ulx * tile.width,
                      (ury - uly) * tile.height / dw, (lly - uly) * tile.height / dh, uly * tile.height)
            art = tile.convert("RGBA").transform((dw, dh), Image.Transform.AFFINE, affine, Image.Resampling.BICUBIC)
            frame.alpha_composite(art, (dx, dy))
    if fit_to_art:
        bounds = frame.getchannel("A").getbbox()
        if not bounds:
            raise ValueError("No visible floor artwork")
        layer = frame.crop(bounds)
        scale = min(890 / layer.width, 570 / layer.height)
        layer = layer.resize((round(layer.width * scale), round(layer.height * scale)), Image.Resampling.LANCZOS)
        frame = Image.new("RGBA", (1002, 668), background)
        frame.alpha_composite(layer, ((1002 - layer.width) // 2, (668 - layer.height) // 2))
    output = io.BytesIO()
    frame.convert("RGB").resize((1002, 668), Image.Resampling.LANCZOS).save(output, "JPEG", quality=94)
    return output.getvalue()
