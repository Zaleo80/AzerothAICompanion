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

from RetailTerrainChunks import alpha, chunks, excluded_cells, swim_cells, visual_only
from RetailTerrainSource import Mainline, CLIENT, BUILD
from RetailTerrainSlopes import NORTH, EAST, SOUTH, WEST, LIMITED, land_faces, passable_edges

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
        worlds = {int(r["ID"]): r for r in read("Map")}
        maps = {int(r["ID"]): r for r in read("UiMap") if r["System"] == "0" and int(r["Type"]) <= 3}
        frames = collections.defaultdict(set)
        standalone = collections.defaultdict(set)
        excluded = set()
        for r in read("UiMapAssignment"):
            mid, wid = int(r["UiMapID"]), int(r["MapID"])
            if mid not in maps:
                continue
            if wid not in worlds:
                excluded.add(mid)
                continue
            bounds = [float(r[k]) for k in ("Region_0","Region_1","Region_3","Region_4",
                                           "UiMin_0","UiMin_1","UiMax_0","UiMax_1")]
            s,e,n,w,l,t,h,b = bounds
            world = worlds[wid]
            if world["InstanceType"] != "0":
                # Only zone views backed by a single independent world. Never
                # borrow parent terrain, project a floor or mix scenario phases.
                if (maps[mid]["Type"] == "3" and world["ParentMapID"] == "-1"
                        and int(world["WdtFileDataID"]) > 0 and s < n and e < w
                        and (float(r["Region_2"]),float(r["Region_5"])) == (-1000000,1000000)
                        and (l,t,h,b) == (0,0,1,1) and r["WMODoodadPlacementID"] == r["WMOGroupID"] == "0"):
                    standalone[mid].add((wid,*bounds))
                else:
                    excluded.add(mid)
                continue
            if s < n and e < w and 0 <= l < h <= 1 and 0 <= t < b <= 1:
                frames[mid].add((wid, *bounds))
        for mid, group in standalone.items():
            if len(group) == 1 and mid not in excluded and mid not in frames:
                frames[mid] = group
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


def triangle_planes(tris):
    """Unit normals in yard coordinates. A degenerate face keeps its whole box."""
    normal = np.cross(tris[:,1]-tris[:,0], tris[:,2]-tris[:,0])
    length = np.linalg.norm(normal,axis=1)
    normal[length <= 1e-8] = 0
    normal /= np.where(length > 1e-8,length,1)[:,None]
    return np.column_stack((normal,np.sum(normal*tris[:,0],axis=1)))


def triangle_bounds(tris, planes=False):
    """Cover a long sloping wall with smaller conservative boxes."""
    for depth in range(4):
        boxes = np.column_stack((tris.min(1),tris.max(1)))
        if planes:
            boxes = np.column_stack((boxes,triangle_planes(tris),tris.reshape(len(tris),9)))
        # Bound work per group. Keep the entire unsplit box at the limit.
        if depth == 3 or len(tris) > 65536:
            yield boxes
            return
        large = np.max(boxes[:,3:6]-boxes[:,:3],axis=1) > STEP
        if not large.any():
            yield boxes
            return
        yield boxes[~large]
        a,b,c = tris[large].transpose(1,0,2)
        ab,bc,ca = (a+b)/2,(b+c)/2,(c+a)/2
        tris = np.concatenate([np.stack(vertices,axis=1) for vertices in
            ((a,ab,ca),(ab,b,bc),(ca,bc,c),(ab,bc,ca))])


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
        result.extend(triangle_bounds(tris,planes=True))
    boxes = np.concatenate(result)
    if not len(boxes) or not np.isfinite(boxes).all():
        return None
    boxes[:,[0,2,3,5]] /= STEP
    return boxes


def blocked_arms(boxes, rows, x, y):
    """Mask the centre-to-edge corridors intersected by a box in this cell."""
    margin = 1 / STEP
    left = boxes[rows,0] <= x+.5+margin
    right = boxes[rows,3] >= x+.5-margin
    top = boxes[rows,2] <= y+.5+margin
    bottom = boxes[rows,5] >= y+.5-margin
    vertical, horizontal = left & right, top & bottom
    return ((vertical & top).astype(np.uint8)*NORTH | (horizontal & right).astype(np.uint8)*EAST
            | (vertical & bottom).astype(np.uint8)*SOUTH | (horizontal & left).astype(np.uint8)*WEST)


def refine_arms(arms, pieces, rows, x, y, floor, head):
    """Reject a candidate obstacle only on a strictly separating axis."""
    # The box test already rejected distant faces. Keep the same one-yard
    # clearance, including the square surrounding the centre, at every height.
    hit = np.flatnonzero(arms)
    if not len(hit):
        return
    nx, nz, ny, offset = pieces[rows[hit],6:10].T
    low, high = floor[hit].astype(float), head[hit].astype(float)
    distance = nx*((x[hit]+.5)*STEP) + ny*((y[hit]+.5)*STEP) + nz*((low+high)*.5) - offset
    # Project each half-corridor onto the unit normal. Strict separation
    # with a small rounding margin is sufficient, overlap keeps the block.
    margin = 1.0
    shift = (STEP/2-margin)/2
    radius = margin*(np.abs(nx)+np.abs(ny)) + np.abs(nz)*(high-low)*.5 + .001
    for bit, delta in ((NORTH,-ny),(EAST,nx),(SOUTH,ny),(WEST,-nx)):
        clear = np.abs(distance+delta*shift) > radius + np.abs(delta)*shift
        arms[hit[clear]] &= np.uint8(15 ^ bit)


    # A finite face may stop short even when its infinite plane cuts an arm.
    # Test the three edges against each coordinate axis. Degenerate triangles
    # keep the box and each chunk bounds the temporary projection arrays.
    pending = hit[(arms[hit] != 0) & ((nx != 0) | (ny != 0) | (nz != 0))]
    for start in range(0,len(pending),8192):
        take = pending[start:start+8192]
        vertices = pieces[rows[take],10:19].reshape(-1,3,3)
        lower,upper = floor[take].astype(float),head[take].astype(float)
        centre = np.column_stack(((x[take]+.5)*STEP,(lower+upper)*.5,(y[take]+.5)*STEP))
        extents = np.column_stack((np.ones(len(take)),(upper-lower)*.5,np.ones(len(take))))
        edge = vertices[:,[1,2,0]]-vertices
        delta = vertices-centre[:,None,:]
        opposite = vertices[:,[2,0,1]]-centre[:,None,:]
        # In each 2D projection both edge vertices have the same dot product.
        # Compare that value and the opposite vertex with the box interval.
        for u,v in ((0,2),(0,1),(2,1)):
            a,b = edge[:,:,v],-edge[:,:,u]
            first = delta[:,:,u]*a + delta[:,:,v]*b
            last = opposite[:,:,u]*a + opposite[:,:,v]*b
            lo,hi = np.minimum(first,last),np.maximum(first,last)
            radius = np.abs(a)*extents[:,u,None] + np.abs(b)*extents[:,v,None] + .001*np.hypot(a,b)
            for bit,axis,sign in ((NORTH,2,-1),(EAST,0,1),(SOUTH,2,1),(WEST,0,-1)):
                extra = sign*2*shift*(a if axis==u else b if axis==v else 0)
                clear = (lo > radius+np.maximum(extra,0)) | (hi < -radius+np.minimum(extra,0))
                arms[take[np.any(clear,axis=1)]] &= np.uint8(15 ^ bit)


def restrict_arms(valid, faces, swim, obstacles):
    # A new through-cell must have two clear, slope-qualified arms. Water
    # retains its whole-cross clearance requirement. Never re-enable a hole.
    touched = obstacles != 0
    faces[touched] &= ~obstacles[touched]
    faces[touched] |= LIMITED
    valid[touched] &= ~swim[touched] & (np.bitwise_count(faces[touched] & 15) >= 2)


LIQUID_HASHES = {
    "LiquidType":"78a284c89674dd466de97a3653f2edd74f5df3a012f7238bfc935be92eb8feba",
    "LiquidMaterial":"c208176c146f5b81f0e4031d003e5abadf29aff88c38ddd57c0dc82ee47c87cb",
    "LiquidObject":"d44e0f65727e36c7966e8d3242546d41c2bc8169f6202800c98f6c5ef25a7065",
}


def water_objects(directory):
    def rows(name):
        data = (directory/(name+".csv")).read_bytes()
        if digest(data) != LIQUID_HASHES[name]:
            raise ValueError(f"Expected {BUILD} {name}")
        return csv.DictReader(io.StringIO(data.decode("utf-8-sig")))
    materials = {r["ID"] for r in rows("LiquidMaterial") if r["LVF"] == "0" and r["Flags"] == "1"}
    types = list(rows("LiquidType"))
    kinds = {r["ID"] for r in types if r["Name"] in ("Water","Slow Water","Fast Water")
             and r["MaterialID"] in materials and r["SpellID"] == r["SoundBank"] == "0" and r["Flags"] == "15"}
    objects = {int(r["ID"]):int(r["LiquidTypeID"]) for r in rows("LiquidObject")
               if int(r["ID"]) > 42 and r["LiquidTypeID"] in kinds and float(r["FlowSpeed"]) == 0}
    if any(r["ID"] == "2" and r["Name"] == "Ocean" and r["MaterialID"] in materials
           and r["SoundBank"] == "1" and r["SpellID"] == "0" and r["Flags"] == "1039" for r in types):
        objects[42] = 2
    return objects


def tile(read, tx, ty, ids, textures, large_alpha, structures, decoration, objects, corridors=False):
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
    if len(base["MH2O"]) > 1:
        raise ValueError("Ambiguous liquid tables")
    excluded = np.zeros(256, dtype="<u8")
    surface = np.full((256,8,8), np.nan, np.float32)
    for k, mc in enumerate(base["MCNK"]):
        flags,cx,cy = struct.unpack_from("<III",mc)
        wx,wy,z = struct.unpack_from("<3f",mc,104)
        if (cx != k % 16 or cy != k // 16 or abs(wx-(4096-ty*128-cy*8)*STEP) > .02
                or abs(wy-(4096-tx*128-cx*8)*STEP) > .02):
            raise ValueError("Coordinate mismatch")
        excluded[k] = excluded_cells(mc,water,k)
        if excluded[k]:
            for y,x,level in swim_cells(mc,water,k,objects):
                surface[k,y,x] = level
        if mc[128:132] != b"TVCM" or struct.unpack_from("<I",mc,132)[0] != 580:
            continue
        heights[k] = np.frombuffer(mc,dtype="<f4",count=145,offset=136)+z
        if indices and large_alpha:
            paved[k] = paving(art["MCNK"][k],indices)

    def grid(a):
        return a.reshape(16,16,8,8).transpose(0,2,1,3).reshape(128,128)

    samples = heights[:,CORNERS]
    blocked = np.unpackbits(excluded.view(np.uint8),bitorder="little").reshape(256,8,8)
    land, faces = land_faces(samples,blocked,corridors)
    valid = grid(land)
    faces = grid(faces)
    floor = grid(samples.min(axis=3))
    head = grid(samples.max(axis=3)) + 2.5
    levels = grid(surface)
    swim = np.isfinite(levels) & (levels >= grid(samples[:,:,:,4])) & (head <= levels+4)
    valid |= swim
    faces[swim] = 0
    floor[swim] = levels[swim]-2
    head[swim] = levels[swim]+2.5
    def block(left,low,top,right,high,bottom):
        area = np.s_[max(0,int(top)-ty*128):min(128,int(bottom)-ty*128+1),
                     max(0,int(left)-tx*128):min(128,int(right)-tx*128+1)]
        valid[area] &= (head[area] < low) | (floor[area] > high)

    obstacles = np.zeros_like(faces)
    for group in models["MODF"]:
        for offset in range(0,len(group),64):
            x,low,y,x2,high,y2 = struct.unpack_from("<6f",group,offset+32)
            if not (0 <= x <= x2 <= 35000 and 0 <= y <= y2 <= 35000):
                raise ValueError("Invalid structure")
            left,top = max(0,int(x/STEP)-tx*128),max(0,int(y/STEP)-ty*128)
            right,bottom = min(128,int(x2/STEP)-tx*128+1),min(128,int(y2/STEP)-ty*128+1)
            if right > left and bottom > top:
                boxes = structures(group[offset:offset+64])
                if boxes is None:
                    block(int(x/STEP),low,int(y/STEP),int(x2/STEP),high,int(y2/STEP))
                else:
                    inside = ((boxes[:,0] < (tx+1)*128) & (boxes[:,3] >= tx*128)
                            & (boxes[:,2] < (ty+1)*128) & (boxes[:,5] >= ty*128))
                    pieces = boxes[inside]
                    if not len(pieces):
                        continue
                    # Large pieces retain the entire box. For small ones check
                    # both centre lines as well as the full vertical clearance.
                    starts = np.maximum(0,pieces[:,[0,2]].astype(int)-[tx*128,ty*128])
                    ends = np.minimum(127,pieces[:,[3,5]].astype(int)-[tx*128,ty*128])
                    widths = ends-starts+1
                    lengths = widths.prod(axis=1)
                    for bounds in pieces[lengths>1024]:
                        block(*bounds[:6])
                    small = lengths<=1024
                    lengths = lengths[small]
                    steps = np.arange(lengths.sum()) - np.repeat(lengths.cumsum()-lengths,lengths)
                    rows = np.repeat(np.flatnonzero(small),lengths)
                    px = starts[rows,0]+steps%widths[rows,0]
                    py = starts[rows,1]+steps//widths[rows,0]
                    hit = (head[py,px] >= pieces[rows,1]) & (floor[py,px] <= pieces[rows,4])
                    px, py = px[hit], py[hit]
                    arms = blocked_arms(pieces,rows[hit],px+tx*128,py+ty*128)
                    refine_arms(arms,pieces,rows[hit],px+tx*128,py+ty*128,floor[py,px],head[py,px])
                    np.bitwise_or.at(obstacles,(py,px),arms)
    restrict_arms(valid,faces,swim,obstacles)
    for group in models["MDDF"]:
        positions = np.frombuffer(group,dtype=np.dtype("u4,u4,f4,f4,f4,f4,f4,f4,u2,u2"))
        x = (positions["f2"].astype(float)/STEP).astype(int)-tx*128
        y = (positions["f4"].astype(float)/STEP).astype(int)-ty*128
        take = (x>=0)&(x<128)&(y>=0)&(y<128)
        for i in np.flatnonzero(take):
            if not valid[y[i],x[i]]:
                continue
            if int(positions["f9"][i]) in (0x40,0x240) and decoration(int(positions["f0"][i])):
                continue
            valid[y[i],x[i]] = False
    if not valid.any():
        return None
    z = np.where(valid, np.rint(np.where(swim,levels,grid(samples[:,:,:,4]))*100), INVALID).astype("<i4")
    return z, grid(paved)&valid&~swim, swim&valid, faces


def extract(store, wid, wdt_id, names, out, objects, corridors=False):
    sources = {}
    def read(key):
        data = store.read(key)
        sources[key] = digest(data)
        return data

    @functools.lru_cache(maxsize=16384)
    def decoration(key):
        try:
            return visual_only(read(key))
        except (OSError,struct.error):
            return False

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
            item = tile(read,x,y,ids,names,large_alpha,structures,decoration,objects,corridors)
        except (ValueError,OSError,IndexError,struct.error) as error:
            missing[str(error)] += 1
            continue
        if item is not None:
            tiles[x,y] = item
    # Compute each undirected edge once, including tile seams. No interpolation across gaps.
    raw = bytearray()
    elevations = bytearray()
    count = paved_count = 0
    wet_count = 0
    edges = {}
    for (x,y),(z,paved,swim,faces) in sorted(tiles.items()):
        valid = z != INVALID
        flags = np.zeros(z.shape,np.uint8)
        for axis,neighbor,bit in [(1,(x+1,y),4),(0,(x,y+1),8)]:
            nxt = np.roll(z,-1,axis)
            edge = (slice(None),-1) if axis else (-1,slice(None))
            first = (slice(None),0) if axis else (0,slice(None))
            nxt[edge] = tiles[neighbor][0][first] if neighbor in tiles else INVALID
            wet = np.roll(swim,-1,axis)
            wet[edge] = tiles[neighbor][2][first] if neighbor in tiles else False
            limit = np.where(swim & wet,50,np.where(swim | wet,125,250))
            adjacent = np.roll(faces,-1,axis)
            adjacent[edge] = tiles[neighbor][3][first] if neighbor in tiles else 0
            flags |= (valid & (nxt != INVALID) & passable_edges(faces,adjacent,axis)
                      & (np.abs(z.astype(np.int64)-nxt) <= limit)).astype(np.uint8)*bit
        edges[x,y] = flags
    for (x,y),(z,paved,swim,faces) in sorted(tiles.items()):
        flags = edges[x,y]
        linked = (flags & 12) != 0
        linked[:,1:] |= (flags[:,:-1] & 4) != 0
        linked[1:,:] |= (flags[:-1,:] & 8) != 0
        if (x-1,y) in edges:
            linked[:,0] |= (edges[x-1,y][:,-1] & 4) != 0
        if (x,y-1) in edges:
            linked[0,:] |= (edges[x,y-1][-1,:] & 8) != 0
        valid = (z != INVALID) & (((faces & LIMITED) == 0) | linked)
        paved &= valid
        count += int(valid.sum())
        paved_count += int(paved.sum())
        wet_count += int(swim.sum())
        flags |= valid.astype(np.uint8) + paved.astype(np.uint8)*2
        raw += bytes([x,y]) + (flags[:,::2] | (flags[:,1::2]<<4)).tobytes()
        raw += np.packbits(swim,bitorder="little").tobytes()
        # Quarter-yard bands for linked and isolated candidates only. Preserve
        # row-major order so the runtime can index them from the validity mask.
        bands = np.rint(z[valid].astype(np.float64)/25)
        if np.any(np.abs(bands) > 32767):
            raise ValueError(f"Unrepresentable surface height in world {wid}")
        elevations += bands.astype("<i2").tobytes()
    meta = dict(client=CLIENT,world=wid,wdt=wdt_id,tiles=len(tiles),cells=count,roads=paved_count,cellMasks=True,
                modelBounds=True,subdividedBounds=True,corridorYards=1,directionalClearance=True,planeClearance=True,modernDecorations=True,edgeClearance=True,water=wet_count,coastalMask=True,directionalSlopes=True,
                heightSha256=digest(elevations),liquidHashes=LIQUID_HASHES,missing=missing,sha256=digest(raw),sources=sources)
    if corridors:
        meta["cardinalCorridors"] = True
    (out / f"{wid}.bin").write_bytes(raw)
    (out / f"{wid}.height").write_bytes(elevations)
    (out / f"{wid}.json").write_text(json.dumps(meta,separators=(",",":")))
    print(wid,len(tiles),count,paved_count,dict(list(missing.items())[:3]),flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for key in ["library","retail","listfile","out"]:
        parser.add_argument(key,type=Path)
    parser.add_argument("--worlds",nargs="+",type=int)
    parser.add_argument("--liquids",type=Path,required=True)
    parser.add_argument("--corridors",action="store_true",help="Prepare a separate transit grid for continental walks")
    args = parser.parse_args()
    worlds, maps, frames = tables()
    names = roads(args.listfile)
    objects = water_objects(args.liquids)
    source = Mainline(args.library,args.retail)
    try:
        for world in sorted({p[0] for group in frames.values() for p in group}):
            if not args.worlds or world in args.worlds:
                extract(source,world,int(worlds[world]["WdtFileDataID"]),names,args.out,objects,args.corridors)
    finally:
        source.close()

