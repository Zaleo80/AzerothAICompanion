"""Prepare outdoor city surfaces from matched Mainline terrain and placed building collision."""
import ctypes as ct
import json
from pathlib import Path
import runpy
import struct
import sys
import zipfile

import numpy as np

from RetailTerrainChunks import chunks, excluded_cells
from RetailTerrainSource import Mainline, CLIENT

terrain = runpy.run_path(str(Path(__file__).with_name("Build-RetailTerrain.py")))
STEP = terrain["STEP"]
ZERO = 4096 * STEP
CELL = .5
# Reviewed full, outdoor UI map extents. No destination coordinates enter the packer.
CITIES = (84, 2339)


def placement(read, record):
    key, _, x, z, y, pitch, yaw, roll, *tail = struct.unpack("<II12f4H", record)
    flags, _, _, scale = tail[6:]
    if not flags & 8:
        raise ValueError("Missing FileDataID")
    root = chunks(read(key))
    header = root["MOHD"][0]
    count = struct.unpack_from("<I", header, 4)[0]
    corners = np.array(np.meshgrid(*np.array(struct.unpack_from("<6f", header, 36)).reshape(2, 3).T)).reshape(3, -1).T
    a, b, c = np.radians([roll, yaw, pitch])
    ca, cb, cc = np.cos([a, b, c])
    sa, sb, sc = np.sin([a, b, c])
    rot = (np.array([[cb, 0, sb], [0, 1, 0], [-sb, 0, cb]]) @ np.array([[1, 0, 0], [0, cc, -sc], [0, sc, cc]])
           @ np.array([[ca, -sa, 0], [sa, ca, 0], [0, 0, 1]]))

    def transform(points):
        return points[:, [1, 2, 0]] @ rot.T * (scale/1024 if flags & 4 else 1) + [x, z, y]

    box = transform(corners)
    if not np.allclose([box.min(0), box.max(0)], np.reshape(tail[:6], (2, 3)), atol=.5, rtol=0):
        raise ValueError(f"Unmatched placement {key}")
    for group in struct.unpack_from(f"<{count}I", root["GFID"][0]):
        data = chunks(read(group))["MOGP"][0]
        parts = chunks(data[68:])
        if not parts["MOVI"] or not parts["MOVI"][0]:
            continue
        verts = transform(np.frombuffer(parts["MOVT"][0], "<f4").reshape(-1, 3))
        indices = np.frombuffer(parts["MOVI"][0], "<u2").reshape(-1, 3)
        materials = (parts["MOPY"] or parts["MPY2"])[0]
        stride = len(materials)//len(indices)
        if stride not in (2, 4) or len(materials) != stride*len(indices):
            raise ValueError("Invalid material count")
        mask = np.frombuffer(materials, np.uint8)[::stride]
        take = ((mask & 8) != 0) | ((mask & 36) == 32)
        # MOGP exterior groups only qualify for the open-sky test.
        exterior = bool(struct.unpack_from("<I", data, 8)[0] & 8)
        yield verts[indices[take]], 1 if exterior else 2


def ground(base, tx, ty):
    water = base["MH2O"][0] if base["MH2O"] else bytes(3072)
    if len(base["MCNK"]) != 256 or len(base["MH2O"]) > 1:
        raise ValueError("Incomplete tile")
    heights = np.full((256, 145), np.nan)
    masks = np.empty(256, "<u8")
    for k, mc in enumerate(base["MCNK"]):
        cx, cy = struct.unpack_from("<II", mc, 4)
        wx, wy, z = struct.unpack_from("<3f", mc, 104)
        if (cx != k % 16 or cy != k // 16 or abs(wx-(4096-ty*128-cy*8)*STEP) > .02
                or abs(wy-(4096-tx*128-cx*8)*STEP) > .02):
            raise ValueError("Terrain origin mismatch")
        masks[k] = excluded_cells(mc, water, k)
        if mc[128:132] == b"TVCM" and struct.unpack_from("<I", mc, 132)[0] == 580:
            heights[k] = np.frombuffer(mc, dtype="<f4", count=145, offset=136)+z
    corners = terrain["CORNERS"]
    h = heights[:, corners].reshape(16, 16, 8, 8, 5).transpose(0, 2, 1, 3, 4).reshape(128, 128, 5)
    holes = np.unpackbits(masks.view(np.uint8), bitorder="little").reshape(16, 16, 8, 8)
    y, x = np.where((holes.transpose(0, 2, 1, 3).reshape(128, 128) == 0) & np.isfinite(h).all(axis=2))
    points = np.stack(((tx*128+x[:, None]+[0, 1, 0, 1, .5])*STEP, h[y, x],
                       (ty*128+y[:, None]+[0, 0, 1, 1, .5])*STEP), axis=2)
    return points[:, [[0, 4, 1], [1, 4, 3], [3, 4, 2], [2, 4, 0]]].reshape(-1, 3, 3)



def compact(cells, width):
    """Label connected surfaces before compression. Discard isolated fragments."""
    x, y, h, flags = cells.astype(np.int32).T
    keys = (y*width+x).astype(np.int64)*16384+h
    if np.any(np.diff(keys) <= 0):
        raise ValueError("Invalid span order")
    labels = np.arange(len(keys), dtype=np.int32)
    pairs = []
    for bit, offset in ((4, 1), (2, width)):
        first = np.flatnonzero(flags & bit)
        goal = keys[first]+offset*16384
        other = np.searchsorted(keys, goal-6)
        if np.any(abs(keys[other]-goal) > 6) or np.any((flags[other] & (bit >> 2 if bit == 4 else 8)) == 0):
            raise ValueError("Invalid surface neighbour")
        pairs.append((first, other))
    i, j = (np.concatenate(side) for side in zip(*pairs))
    while len(i):
        different = labels[i] != labels[j]
        i, j = i[different], j[different]
        a, b = labels[i], labels[j]
        np.minimum.at(labels, np.maximum(a, b), np.minimum(a, b))
        for _ in range(6):
            labels = labels[labels]
    size = np.bincount(labels)
    keep = size[labels] >= 128
    index = np.cumsum(size >= 128)
    if index[-1] > 65535:
        raise ValueError("Too many components")
    region = index[labels[keep]]
    # Column counts, height bands, surface flags and connectivity labels.
    columns = np.bincount((keys[keep]//16384).astype(int))
    if columns.max() > 255:
        raise ValueError("Too many overlapping surfaces")
    return (struct.pack("<II", len(columns), len(region)) + columns.astype("u1").tobytes()
            + h[keep].astype("<u2").tobytes() + flags[keep].astype("u1").tobytes() + region.astype("<u2").tobytes())


def prepare(store, lib, mid, worlds, frames):
    (wid, s, e, n, w, *uv), = frames[mid]
    if uv != [0, 0, 1, 1] or worlds[wid]["InstanceType"] != "0":
        raise ValueError("Not a full outdoor frame")
    left, top = np.floor((ZERO-np.array([w, n]))/CELL).astype(int).tolist()
    width, height = (np.ceil((ZERO-np.array([e, s]))/CELL).astype(int)-[left, top]).tolist()
    sources = {}

    def read(key):
        raw = store.read(key)
        sources[key] = terrain["digest"](raw)
        return raw

    def add(faces, kind):
        data = np.ascontiguousarray(faces, dtype="<f4")
        if not np.isfinite(data).all() or not lib.add(handle, ct.c_void_p(data.ctypes.data), len(data), kind):
            raise ValueError("Invalid surface")

    handle = ct.c_void_p(lib.create(left, top, width, height))
    if not handle:
        raise MemoryError()
    records = {}
    try:
        index = chunks(read(int(worlds[wid]["WdtFileDataID"])))["MAID"][0]
        for ty in range(int((ZERO-n)/(STEP*128)), int((ZERO-s)/(STEP*128))+1):
            for tx in range(int((ZERO-w)/(STEP*128)), int((ZERO-e)/(STEP*128))+1):
                tile, obj = struct.unpack_from("<II", index, (ty*64+tx)*32)
                if not tile:
                    continue
                add(ground(chunks(read(tile)), tx, ty), 1)
                for group in chunks(read(obj))["MODF"]:
                    for pos in range(0, len(group), 64):
                        record = group[pos:pos+64]
                        uid = struct.unpack_from("<I", record, 4)[0]
                        x1, _, y1, x2, _, y2 = struct.unpack_from("<6f", record, 32)
                        if ZERO-x1 < e or ZERO-x2 > w or ZERO-y1 < s or ZERO-y2 > n:
                            continue
                        # Doodad selection does not change the static shell.
                        previous = records.setdefault(uid, record)
                        if previous[:58] != record[:58] or previous[60:] != record[60:]:
                            raise ValueError("Conflicting placements")
        for record in records.values():
            for faces, kind in placement(read, record):
                add(faces, kind)
        cells = np.empty((width*height*2, 4), "<u2")
        count = lib.finish(handle, ct.c_void_p(cells.ctypes.data), len(cells))
        if count <= 0:
            raise ValueError("Empty or oversized field")
        print(mid, count, len(records), len(sources))
        raw = compact(cells[:count], width)
        return dict(mapId=mid, world=wid, left=left, top=top, width=width, height=height,
                    sha256=terrain["digest"](raw), sources=sources), raw
    finally:
        lib.release(handle)


def pack(library, folder, surface, target):
    lib = ct.CDLL(str(Path(surface).resolve()))
    lib.create.restype = ct.c_void_p
    lib.add.restype = ct.c_bool
    lib.release.restype = None
    store = Mainline(library, folder)
    worlds, _, frames = terrain["tables"]()
    try:
        with zipfile.ZipFile(target, "w") as archive:
            def write(name, data):
                info = zipfile.ZipInfo(name)
                info.create_system = 0
                archive.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=6)
            cities = []
            for mid in CITIES:
                city, raw = prepare(store, lib, mid, worlds, frames)
                cities.append(city)
                write(f"{mid}.bin", raw)
            write("index.json", json.dumps(dict(client=CLIENT, cities=cities), sort_keys=True))
    finally:
        store.close()


if __name__ == "__main__":
    pack(*sys.argv[1:])
