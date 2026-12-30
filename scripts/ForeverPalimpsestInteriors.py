"""Read the reviewed places in the pinned Forever Palimpsest texture pack."""

import io
import re
import zipfile

from PIL import Image


PALIMPSEST_URL = "https://www.curseforge.com/wow/addons/palimpsest-realmapterrain-forever-interiors-pack/files/9945540"
PALIMPSEST_HASH = "11b633b5b21b4ec31f492039b168b7020aa04e5afa707827d33be1487a53e00e"
PALIMPSEST_BUILD = "1.60.1.70790"
PACK_ROOT = "Palimpsest_RealMapTerrain_Forever_Interiors"
PACK_ENTRY = f"{PACK_ROOT}/pack.lua"
LEVEL_ENTRY = f"{PACK_ROOT}/0/level.lua"

# Keys identify verified placements, including repeated models used at distinct locations.
PLACEMENTS = {
    35530: "az_deadmines_a", 53677: "ruinedkeep", 73025: "mediumtunnel",
    129262: "scarlet_monestary", 163142: "nightelfabbey", 188716: "ruinedkeep",
    309454: "barrowdensonerm", 362609: "21140", 392806: "ruinedkeep_crypt",
    481867: "stratholme_c", 560804: "kharazan", 67551018: "md_goldmine_varianta",
    127324: "duskwoodabandoned_humantwostory", 183551: "md_cryptsimpleent",
}


def published_layouts(path, digest, placements=PLACEMENTS):
    raw = path.read_bytes()
    if digest(raw) != PALIMPSEST_HASH:
        raise ValueError("Unexpected Palimpsest Forever interiors release")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        package, level = (archive.read(name) for name in (PACK_ENTRY, LEVEL_ENTRY))
        package_text, level_text = package.decode(), level.decode()
        layouts = {uid: read_place(archive, package_text, level_text, f"{model}-{uid}")
                   for uid, model in placements.items()}
    return layouts, {"positionSource": PALIMPSEST_URL, "positionSourceBuild": PALIMPSEST_BUILD,
                     "positionSourceEntries": {PACK_ENTRY: digest(package), LEVEL_ENTRY: digest(level)}}


def read_place(archive, package, level, key):
    escaped_key = re.escape(key)
    place, = re.findall(rf'^    \["{escaped_key}"\] = \{{ mapId = (\d+), areaIds = \{{[^{{}}]*\}}, '
                         r"floors = (\d+), world = \{ ([^{}]+) \}", package, re.M)
    world, count, bounds_text = place
    west, south, east, north = map(float, bounds_text.split(","))
    rows = {int(floor): (int(tileset), int(width), int(height))
            for tileset, width, height, floor in re.findall(
                rf'tileset = (\d+), x = 0, y = 0, w = (\d+), h = (\d+),[^\n]*place = "{escaped_key}", floor = (\d+)',
                level)}
    if rows.keys() != set(range(1, int(count) + 1)):
        raise ValueError(f"Unexpected flooring for published place {key}")
    size = {(w, h) for _, w, h in rows.values()}
    expected = round((north - south) * 2), round((east - west) * 2)
    if not 0 < min(expected) <= max(expected) <= 2200 or size != {expected}:
        raise ValueError(f"Unexpected extent for published place {key}")
    frames = {}
    files = archive.namelist()
    for floor, (tileset, width, height) in rows.items():
        frame = Image.new("RGBA", (width, height))
        prefix = f"{PACK_ROOT}/0/tiles/{tileset}/"
        for name in files:
            if name.startswith(prefix) and (tile := re.fullmatch(r"tile_(\d+)_(\d+)\.blp", name[len(prefix):])):
                row, column = map(int, tile.groups())
                with Image.open(io.BytesIO(archive.read(name))) as image:
                    frame.alpha_composite(image.convert("RGBA"), (column * 128, row * 128))
        if not frame.getbbox():
            raise ValueError(f"Missing comparison artwork for {key} floor {floor}")
        frames[floor] = frame
    return int(world), (west, south, east, north), frames


def verified_origin(image, frames, nominal, *, radius=5):
    rgb = image.load()
    samples = [(x, y, rgb[x, y][:3]) for y in range(1, image.height, 3) for x in range(1, image.width, 3)
               if rgb[x, y][3] > 225 and rgb[x - 1, y][3] > 200 and rgb[x, y - 1][3] > 200]
    samples = samples[::max(1, len(samples) // 28)]
    if len(samples) < 6:
        raise ValueError("Insufficient original room pixels for a comparison")
    best = None
    for floor, frame in frames.items():
        pixels = frame.load()
        width, height = frame.size
        for x in range(nominal[0] - radius, nominal[0] + radius + 1):
            for y in range(nominal[1] - radius, nominal[1] + radius + 1):
                error, matches = 0, 0
                for sx, sy, (r, g, b) in samples:
                    u, v = x + sx, y + sy
                    if 0 <= u < width and 0 <= v < height:
                        red, green, blue, alpha = pixels[u, v]
                        if alpha > 135:
                            error += abs(red - r) + abs(green - g) + abs(blue - b)
                            matches += 1
                score = (error + 175 * (len(samples) - matches)) / len(samples)
                if best is None or score < best[0]:
                    best = score, matches, floor, (x, y)
    score, matches, floor, origin = best
    if score >= 65 or matches / len(samples) <= .72:
        raise ValueError("No matching published position for the original room")
    return floor, origin
