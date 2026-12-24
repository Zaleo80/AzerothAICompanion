"""Derive search extents from area IDs in the exact terrain inputs."""
import collections
import hashlib
import json
from pathlib import Path
import struct
import sys

from RetailTerrainChunks import chunks
from RetailTerrainSource import CLIENT, Mainline


def rectangles(points):
    """Merge runs only when their horizontal coverage matches exactly."""
    rows = collections.defaultdict(list)
    for x,y in points:
        rows[y].append(x)
    boxes = []
    latest = {}
    for y, row in sorted(rows.items()):
        row.sort()
        left = right = row[0]
        for x in row[1:] + [None]:
            if x == right+1:
                right = x
                continue
            previous = latest.get((left,right))
            if previous and previous[3] == y:
                previous[3] += 1
            else:
                latest[left,right] = [left,y,right+1,y+1]
                boxes.append(latest[left,right])
            left = right = x
    return boxes


def extract(store, root, world):
    receipt = json.loads((root/f"{world}.json").read_bytes())
    if receipt["world"] != world or receipt["client"] != CLIENT or receipt["missing"]:
        raise ValueError("Invalid area source")
    def verified(key):
        data = store.read(key)
        if hashlib.sha256(data).hexdigest() != receipt["sources"].get(str(key)):
            raise ValueError(f"Unverified terrain source {key}")
        return chunks(data)
    maid = verified(receipt["wdt"])["MAID"][0]
    points = collections.defaultdict(set)
    for tile in range(4096):
        key = struct.unpack_from("<I",maid,tile*32)[0]
        if not key or str(key) not in receipt["sources"]:
            continue
        parts = verified(key)["MCNK"]
        if len(parts) != 256:
            raise ValueError("Incomplete area tile")
        for i,part in enumerate(parts):
            x,y = struct.unpack_from("<II",part,4)
            if (x,y) != (i%16,i//16):
                raise ValueError("Area chunk mismatch")
            area = struct.unpack_from("<I",part,52)[0]
            if area:
                points[area].add((tile%64*16+x,tile//64*16+y))
    bounds = []
    for area,cells in sorted(points.items()):
        parts = rectangles(cells)
        if len(parts) <= 512:
            bounds.append([area,*[v for box in parts for v in box]])
    return dict(world=world,sha256=receipt["sha256"],bounds=bounds)


if __name__ == "__main__":
    library, retail, root = map(Path,sys.argv[1:])
    store = Mainline(library,retail)
    try:
        result = []
        for world in sorted(int(p.stem) for p in root.glob("*.bin") if p.stem.isdecimal()):
            result.append(extract(store,root,world))
            print(world,len(result[-1]["bounds"]),flush=True)
        (root/"areas.json").write_text(json.dumps(dict(client=CLIENT,worlds=result),separators=(",",":")))
    finally:
        store.close()
