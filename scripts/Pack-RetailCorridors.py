"""Append exact-build, transit-only cardinal links to an existing Mainline grid."""
import json
from pathlib import Path
import runpy
import sys
import zipfile

import numpy as np

from RetailTerrainSource import CLIENT

build = runpy.run_path(str(Path(__file__).with_name("Build-RetailTerrain.py")))
digest = build["digest"]
# Reviewed geographic coverage on the pinned Mainline UI map assignments.
# These IDs select source extents, never quest, character or service positions.
coverage = {0: (21,37,52), 1: (1,10,70)}


def extent(frames,world):
    allowed = np.zeros((8192,8192),bool)
    for map_id in coverage[world]:
        frame, = [f for f in frames if f["mapId"] == map_id]
        south,east,north,west,*uv = frame["bounds"]
        if frame["world"] != world or uv != [0,0,1,1] or not (south<north and east<west):
            raise ValueError("Invalid terrain extent")
        # Use the same cell centres as the runtime projection.
        start = np.ceil(4095.5-np.array([north,west])/build["STEP"]).astype(int)
        end = np.floor(4095.5-np.array([south,east])/build["STEP"]).astype(int)
        if (start<0).any() or (end>=8192).any():
            raise ValueError("Out-of-grid terrain extent")
        allowed[start[0]:end[0]+1,start[1]:end[1]+1] = True
    return allowed


def corridors(original, revised, allowed):
    """Keep the original tile layout. Only occupancy and east/south links can be added."""
    old = np.frombuffer(original, np.uint8).reshape(-1,10242)
    new = np.frombuffer(revised, np.uint8).reshape(-1,10242)
    if (new.shape != old.shape or not np.array_equal(old[:,:2],new[:,:2])
            or not np.array_equal(old[:,8194:],new[:,8194:])
            or np.any(old[:,2:8194] & ~new[:,2:8194])):
        raise ValueError("Incompatible terrain or water layout")
    delta = (new[:,2:8194] ^ old[:,2:8194]) & 0xdd
    # Check each new link across seams too. Neither endpoint may be water.
    grid = np.zeros((8192,8192),np.uint8)
    for row in new:
        x,y = int(row[0])*128,int(row[1])*128
        bits = row[2:8194].reshape(128,64)
        cells = grid[y:y+128,x:x+128]
        cells[:,::2] = bits & 15
        cells[:,1::2] = bits >> 4
        cells |= np.unpackbits(row[8194:],bitorder="little").reshape(128,128)*16
    links = 0
    for bit,dx,dy in [(4,1,0),(8,0,1)]:
        for shift in (0,1):
            t,i = np.nonzero(delta & (bit << (shift*4)))
            x = new[t,0].astype(int)*128 + (i%64)*2 + shift
            y = new[t,1].astype(int)*128 + i//64
            if (np.any(x+dx >= 8192) or np.any(y+dy >= 8192)
                    or np.any((grid[y,x]&17)!=1) or np.any((grid[y+dy,x+dx]&17)!=1)):
                raise ValueError("Corridor lacks dry ground")
            keep = allowed[y,x] & allowed[y+dy,x+dx]
            delta[t[~keep],i[~keep]] &= 255 ^ (bit << (shift*4))
            links += int(keep.sum())
    for shift in (0,1):
        t,i = np.nonzero(delta & (1 << (shift*4)))
        x = new[t,0].astype(int)*128 + (i%64)*2 + shift
        y = new[t,1].astype(int)*128 + i//64
        outside = ~allowed[y,x]
        delta[t[outside],i[outside]] &= 255 ^ (1 << (shift*4))
    return delta.tobytes(),links


def pack(target, directory):
    stage = target.with_suffix(".corridors.tmp")
    with zipfile.ZipFile(target) as src, zipfile.ZipFile(stage,"w") as out:
        index = json.loads(src.read("index.json"))
        if index["client"] != CLIENT or index["listHash"] != build["LIST_HASH"]:
            raise ValueError("Mismatched Mainline index")
        def add(name,data):
            entry = zipfile.ZipInfo(name)
            entry.create_system = 0
            out.writestr(entry,data,compress_type=zipfile.ZIP_DEFLATED,compresslevel=6)
        for name in src.namelist():
            if name != "index.json" and name not in {f"{w}.corridors" for w in coverage}:
                add(name,src.read(name))
        for wid in coverage:
            world, = [w for w in index["worlds"] if w["world"] == wid]
            before = json.loads(src.read(f"{wid}.json"))
            after = json.loads((directory / f"{wid}.json").read_bytes())
            base = src.read(f"{wid}.bin")
            revised = (directory / f"{wid}.bin").read_bytes()
            # Additional surfaces can cause additional model reads. Pin
            # those receipts too and reject any conflicting original hash.
            if (before["client"] != CLIENT or before["world"] != wid or before["missing"]
                    or before["sha256"] != world["sha256"] or digest(base) != before["sha256"]
                    or after.get("cardinalCorridors") is not True or digest(revised) != after["sha256"]
                    or before.get("cardinalCorridors") or before["liquidHashes"] != build["LIQUID_HASHES"]
                    or any(after.get(k) != v for k,v in before.items()
                           if k not in ("sources","sha256","heightSha256","roads","cells"))
                    or not before["sources"].items() <= after["sources"].items()):
                raise ValueError(f"Unverified terrain generation for world {wid}")
            values, count = corridors(base,revised,extent(index["frames"],wid))
            extra = {k:v for k,v in after["sources"].items() if k not in before["sources"]}
            world.update(corridorSha256=digest(values),corridorLinks=count,corridorSources=extra,
                         corridorMaps=coverage[wid],corridorObserved="2026-12-28")
            add(f"{wid}.corridors",values)
            print(wid,count,"additional links",len(extra),"additional sources")
        add("index.json",json.dumps(index,separators=(",",":")))
    stage.replace(target)


if __name__ == "__main__":
    pack(build["VENDOR"]/"terrain.zip", Path(sys.argv[1]))
