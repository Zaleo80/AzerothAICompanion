"""Offline Retail terrain preparation. Never invoked by the companion."""
import argparse
import collections
import csv
import functools
import hashlib
import io
import json
from pathlib import Path
import re
import struct
import zipfile

import numpy as np

from RetailTerrainChunks import alpha, chunks
from RetailTerrainSource import Mainline, CLIENT, BUILD

VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "retail"
LIST_HASH = "39e7d0aab1e32a9303b0ccbb628a22870342d9fbc0233d9178c5fdf589aaf37f"
STEP = 100 / 24
INVALID = -2147483648
CORNERS = np.array([0, 1, 17, 18, 9]) + np.arange(8)[:, None, None] * 17 + np.arange(8)[:, None]


def digest(data):
    return hashlib.sha256(data).hexdigest()


def tables():
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        receipts = {r["file"]: r for r in json.loads(archive.read("manifest.json"))}
        def read(name):
            raw = archive.read(name+".csv")
            receipt = receipts[name+".csv"]
            if receipt["url"] != f"https://wago.tools/db2/{name}/csv?build={BUILD}" or digest(raw) != receipt["sha256"].lower():
                raise ValueError("Mismatched Retail table")
            return list(csv.DictReader(io.StringIO(raw.decode("utf-8-sig"))))
        worlds = {int(r["ID"]): r for r in read("Map") if r["InstanceType"] == "0"}
        maps = {int(r["ID"]): r for r in read("UiMap") if r["System"] == "0" and int(r["Type"]) <= 3}
        frames = collections.defaultdict(set)
        for r in read("UiMapAssignment"):
            mid, wid = int(r["UiMapID"]), int(r["MapID"])
            if mid not in maps or wid not in worlds:
                continue
            bounds = [float(r[k]) for k in ("Region_0","Region_1","Region_3","Region_4",
                                           "UiMin_0","UiMin_1","UiMax_0","UiMax_1")]
            s,e,n,w,l,t,h,b = bounds
            if s < n and e < w and 0 <= l < h <= 1 and 0 <= t < b <= 1:
                frames[mid].add((wid, *bounds))
        return worlds, maps, frames


def roads(path):
    with path.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != LIST_HASH:
            raise ValueError("Expected reviewed texture name index")
    result = {}
    with path.open(encoding="utf-8") as lines:
        for line in lines:
            if ";tileset/" not in line:
                continue
            key, name = line.strip().split(";",1)
            base = name.split("/")[-1]
            if re.search("road|path|cobble|paving|pavement|street|walkway|sidewalk|causeway|highway",base):
                result[int(key)] = name
    return result


def paving(paint, road_indices):
    layers = chunks(paint)
    values = list(struct.iter_unpack("<4I", layers["MCLY"][0]))
    if not any(row[0] in road_indices for row in values):
        return False
    weights = np.full(4096, 255 if values[0][0] in road_indices else 0, dtype=np.uint16)
    for index, flags, offset, _ in values[1:]:
        if not flags & 256:
            return False
        mask = np.frombuffer(alpha(layers["MCAL"][0][offset:], flags & 512), dtype=np.uint8)
        weights *= 255 - mask
        weights //= 255
        if index in road_indices:
            weights += mask
    return weights.reshape(8,8,8,8).sum(axis=(1,3)) >= 64 * 135


def structure_bounds(read, record):
    # Zone-scale scenery can enclose an entire map. Refine its bounds only
    # when the transformed Mainline model matches the placement extents.
    key,_,x,z,y,pitch,yaw,roll,*tail = struct.unpack("<II12f4H",record)
    flags,_,_,scale = tail[6:]
    if not flags & 8:
        return None
    root = chunks(read(key))
    header = root["MOHD"][0]
    count = struct.unpack_from("<I",header,4)[0]
    corners = np.array(np.meshgrid(*np.array(struct.unpack_from("<6f",header,36)).reshape(2,3).T)).reshape(3,-1).T
    a,b,c = np.radians([roll,yaw,pitch])
    ca,cb,cc = np.cos([a,b,c])
    sa,sb,sc = np.sin([a,b,c])
    rot = np.array([[cb,0,sb],[0,1,0],[-sb,0,cb]]) @ np.array([[1,0,0],[0,cc,-sc],[0,sc,cc]]) @ np.array([[ca,-sa,0],[sa,ca,0],[0,0,1]])
    def transform(points):
        return points[:,[1,2,0]] @ rot.T * (scale/1024 if flags & 4 else 1) + [x,z,y]
    box = transform(corners)
    if not np.allclose([box.min(0),box.max(0)],np.reshape(tail[:6],(2,3)),atol=.5,rtol=0):
        return None
    if not 0 < count <= 512:
        return None
    result = []
    for group in struct.unpack_from(f"<{count}I",root["GFID"][0]):
        fields = chunks(chunks(read(group))["MOGP"][0][68:])
        vertices = transform(np.frombuffer(fields["MOVT"][0],"<f4").reshape(-1,3))
        indices = np.frombuffer(fields["MOVI"][0],"<u2").reshape(-1,3)
        tris = vertices[indices]
        result.append(np.column_stack((tris.min(1),tris.max(1))))
    boxes = np.concatenate(result)
    if not len(boxes) or not np.isfinite(boxes).all():
        return None
    boxes[:,[0,2,3,5]] = np.floor(boxes[:,[0,2,3,5]] / STEP)
    return boxes


def tile(read, tx, ty, ids, textures, large_alpha, structures, threshold):
    terrain, obj, _, tex = ids
    art = chunks(read(tex))
    if not art["MDID"] or not art["MDID"][0]:
        return None
    ids = np.frombuffer(art["MDID"][0], dtype="<u4")
    indices = {i for i, v in enumerate(ids) if int(v) in textures}
    base = chunks(read(terrain))
    models = chunks(read(obj))
    if len(base["MCNK"]) != 256 or len(art["MCNK"]) != 256 or len(models["MCNK"]) != 256:
        raise ValueError("Incomplete tile")
    heights = np.full((256,145), np.nan, np.float32)
    paved = np.zeros((256,8,8), np.bool_)
    water = base["MH2O"][0] if base["MH2O"] else bytes(3072)
    for k, mc in enumerate(base["MCNK"]):
        flags,cx,cy = struct.unpack_from("<III",mc)
        wx,wy,z = struct.unpack_from("<3f",mc,104)
        if (cx != k % 16 or cy != k // 16 or abs(wx-(4096-ty*128-cy*8)*STEP) > .02
                or abs(wy-(4096-tx*128-cx*8)*STEP) > .02):
            raise ValueError("Coordinate mismatch")
        if struct.unpack_from("<I",water,k*12+4)[0] or any(mc[20:28] if flags & 65536 else mc[60:62]):
            continue
        if mc[128:132] != b"TVCM" or struct.unpack_from("<I",mc,132)[0] != 580:
            continue
        heights[k] = np.frombuffer(mc,dtype="<f4",count=145,offset=136)+z
        if indices and large_alpha:
            paved[k] = paving(art["MCNK"][k],indices)

    def grid(a):
        return a.reshape(16,16,8,8).transpose(0,2,1,3).reshape(128,128)

    samples = heights[:,CORNERS]
    valid = grid(np.ptp(samples,axis=3) <= 2.5)
    floor = grid(samples.min(axis=3))
    head = grid(samples.max(axis=3)) + 2.5
    def block(left,low,top,right,high,bottom):
        area = np.s_[max(0,int(top)-ty*128):min(128,int(bottom)-ty*128+1),
                     max(0,int(left)-tx*128):min(128,int(right)-tx*128+1)]
        valid[area] &= (head[area] < low) | (floor[area] > high)

    for group in models["MODF"]:
        for offset in range(0,len(group),64):
            x,low,y,x2,high,y2 = struct.unpack_from("<6f",group,offset+32)
            if not (0 <= x <= x2 <= 35000 and 0 <= y <= y2 <= 35000):
                raise ValueError("Invalid structure")
            left,top = max(0,int(x/STEP)-tx*128),max(0,int(y/STEP)-ty*128)
            right,bottom = min(128,int(x2/STEP)-tx*128+1),min(128,int(y2/STEP)-ty*128+1)
            if right > left and bottom > top:
                boxes = structures(group[offset:offset+64]) if max(x2-x,y2-y) > threshold else None
                if boxes is None:
                    block(int(x/STEP),low,int(y/STEP),int(x2/STEP),high,int(y2/STEP))
                else:
                    inside = ((boxes[:,0] < (tx+1)*128) & (boxes[:,3] >= tx*128)
                            & (boxes[:,2] < (ty+1)*128) & (boxes[:,5] >= ty*128))
                    pieces = boxes[inside]
                    if not len(pieces):
                        continue
                    # Batch small triangle boxes. A single cell is blocked if any box
                    # overlaps its vertical span, including head clearance.
                    starts = np.maximum(0,pieces[:,[0,2]].astype(int)-[tx*128,ty*128])
                    ends = np.minimum(127,pieces[:,[3,5]].astype(int)-[tx*128,ty*128])
                    widths = ends-starts+1
                    lengths = widths.prod(axis=1)
                    for bounds in pieces[lengths>1024]:
                        block(*bounds)
                    small = lengths<=1024
                    lengths = lengths[small]
                    steps = np.arange(lengths.sum()) - np.repeat(lengths.cumsum()-lengths,lengths)
                    rows = np.repeat(np.flatnonzero(small),lengths)
                    px = starts[rows,0]+steps%widths[rows,0]
                    py = starts[rows,1]+steps//widths[rows,0]
                    hit = (head[py,px] >= pieces[rows,1]) & (floor[py,px] <= pieces[rows,4])
                    valid[py[hit],px[hit]] = False
    for group in models["MDDF"]:
        positions = np.frombuffer(group,dtype=np.dtype("u4,u4,f4,f4,f4,f4,f4,f4,u2,u2"))
        x = (positions["f2"].astype(float)/STEP).astype(int)-tx*128
        y = (positions["f4"].astype(float)/STEP).astype(int)-ty*128
        take = (x>=0)&(x<128)&(y>=0)&(y<128)
        valid[y[take],x[take]] = False
    if not valid.any():
        return None
    z = np.where(valid, np.rint(grid(samples[:,:,:,4])*100), INVALID).astype("<i4")
    return z, grid(paved)&valid


def extract(store, wid, wdt_id, names, out, frames):
    # Refine smaller structures when a single bounding box could obscure a small inset.
    thresholds = {}
    for group in frames.values():
        for world,s,e,n,w,*_ in group:
            scale = max(120,min(n-s,w-e)/2)
            if world != wid or scale >= 500:
                continue
            for tx in range(int(32-w/STEP/128),int(32-e/STEP/128)+1):
                for ty in range(int(32-n/STEP/128),int(32-s/STEP/128)+1):
                    thresholds[tx,ty] = min(scale,thresholds.get((tx,ty),500))
    sources = {}
    def read(key):
        data = store.read(key)
        sources[key] = digest(data)
        return data

    @functools.lru_cache(maxsize=32)
    def structures(record):
        try:
            return structure_bounds(read,record)
        except (ValueError,OSError,IndexError,struct.error):
            return None

    wdt = chunks(read(wdt_id))
    maid = wdt["MAID"][0]
    if len(maid) != 4096*32:
        raise ValueError("Invalid Mainline world index")
    large_alpha = bool(struct.unpack_from("<I",wdt["MPHD"][0])[0] & 8)
    tiles = {}
    missing = collections.Counter()
    for i in range(4096):
        ids = struct.unpack_from("<4I",maid,i*32)
        if not ids[0]:
            continue
        x,y = i%64,i//64
        try:
            item = tile(read,x,y,ids,names,large_alpha,structures,thresholds.get((x,y),500))
        except (ValueError,OSError,IndexError,struct.error) as error:
            missing[str(error)] += 1
            continue
        if item is not None:
            tiles[x,y] = item
    # Compute each undirected edge once, including tile seams. No interpolation across gaps.
    raw = bytearray()
    count = paved_count = 0
    for (x,y),(z,paved) in sorted(tiles.items()):
        valid = z != INVALID
        count += int(valid.sum())
        paved_count += int(paved.sum())
        flags = valid.astype(np.uint8) + paved.astype(np.uint8)*2
        for axis,neighbor,bit in [(1,(x+1,y),4),(0,(x,y+1),8)]:
            nxt = np.roll(z,-1,axis)
            edge = (slice(None),-1) if axis else (-1,slice(None))
            first = (slice(None),0) if axis else (0,slice(None))
            nxt[edge] = tiles[neighbor][0][first] if neighbor in tiles else INVALID
            flags |= (valid & (nxt != INVALID) & (np.abs(z.astype(np.int64)-nxt) <= 250)).astype(np.uint8)*bit
        raw += bytes([x,y]) + (flags[:,::2] | (flags[:,1::2]<<4)).tobytes()
    meta = dict(client=CLIENT,world=wid,wdt=wdt_id,tiles=len(tiles),cells=count,roads=paved_count,
                missing=missing,sha256=digest(raw),sources=sources)
    (out / f"{wid}.bin").write_bytes(raw)
    (out / f"{wid}.json").write_text(json.dumps(meta,separators=(",",":")))
    print(wid,len(tiles),count,paved_count,dict(list(missing.items())[:3]),flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for key in ["library","retail","listfile","out"]:
        parser.add_argument(key,type=Path)
    parser.add_argument("--worlds",nargs="+",type=int)
    args = parser.parse_args()
    worlds, maps, frames = tables()
    names = roads(args.listfile)
    source = Mainline(args.library,args.retail)
    try:
        for world in sorted({p[0] for group in frames.values() for p in group}):
            if not args.worlds or world in args.worlds:
                extract(source,world,int(worlds[world]["WdtFileDataID"]),names,args.out,frames)
    finally:
        source.close()

