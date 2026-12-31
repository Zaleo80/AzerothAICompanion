"""Read the pinned Forever MapUtils source as literal tile layout data."""

import hashlib
import io
import re
import zipfile


ADDON = "https://www.curseforge.com/wow/addons/maputils/files/10292604"
ADDON_HASH = "8a62ae947c35cc95af0ba1a26bc0e3db70261a4130bdeaa3948df4db57d35b10"
LAYOUT = "MapUtils/data/classic/instanceminimap.lua"
LAYOUT_HASH = "6d8452b63fa4798d6c69f6c4a36c963ded208cbea9f11f0d95f8ba2a61ba5f94"


def read_maputils_layouts(path):
    source = path.read_bytes()
    if hashlib.sha256(source).hexdigest() != ADDON_HASH:
        raise ValueError("Unexpected MapUtils release bytes")
    with zipfile.ZipFile(io.BytesIO(source)) as archive:
        raw = archive.read(LAYOUT)
    if hashlib.sha256(raw).hexdigest() != LAYOUT_HASH:
        raise ValueError("Unexpected MapUtils minimap layout")
    return raw.decode()


def read_layout(layouts, source_id, world):
    body, = re.findall(rf"MM\.maps\[{source_id}\] = \{{(.*?)\n\}}", layouts, re.S)
    values = dict(re.findall(r'\["([a-z]+)"\] = ("[^"]+"|-?[\d.]+),?', body))
    pieces = [tuple(map(int, row.split(":"))) for row in values["tiles"].strip('"').split(",")]
    if source_id != world and int(values["inst"]) != world:
        raise ValueError("Unexpected instance minimap")
    return values, pieces
