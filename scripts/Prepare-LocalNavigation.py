"""Convert pinned GPL Shortest Path Forever data to bounded native .NET tiles (build time only).

No game files, game process, credentials or provider are accessed. Upstream's documented collision
decoder is used unmodified; the output excludes old-build road preferences and inferred game facts.
"""
import base64
import hashlib
import io
import json
import math
from pathlib import Path
import re
import struct
import sys
import types
import zipfile

ROOT = Path(__file__).resolve().parent.parent
PIN = "06c540a994c72d355e9caf27f7054fb67c7e37fa"
ARCHIVE_HASH = "ae2666cd939426d79e203f2cb95fbdbba221b4f26a9d6a8889a8d02559a08b68"
CLIENT = "Forever/1.60.1/71139"
source = Path(sys.argv[1]).resolve()
archive = source.parent / "source.zip"
if hashlib.sha256(archive.read_bytes()).hexdigest() != ARCHIVE_HASH:
    raise ValueError("Pinned upstream source archive checksum mismatch")
sys.path.insert(0, str(source / "tools"))
# Upstream imports Linux's resource solely for bake metrics. This conversion does
# no native bake and never calls those metrics; Windows needs no resource package.
if sys.platform == "win32":
    sys.modules["resource"] = types.SimpleNamespace(RUSAGE_SELF=0)
from pack_nav import read_packed  # noqa: E402
from refresh_nav_graph import decode, Reader  # noqa: E402
from baker import gen_nav as nav  # noqa: E402

out = ROOT / "vendor" / "local-navigation"
out.mkdir(parents=True, exist_ok=True)
for name in ("LICENSE", "THIRD_PARTY.md"):
    content = (source / name).read_bytes()
    if name == "THIRD_PARTY.md":
        # Describe the upstream feature without suggesting a chat command.
        content = re.sub(rb"journeys after `/\w+`", b"journeys after a UI reload", content)
    (out / name).write_bytes(content)
if not (ROOT / "LICENSE").exists():
    (ROOT / "LICENSE").write_bytes((source / "LICENSE").read_bytes())

def graph(raw, cells, k, ny):
    n, p = nav.graph_directory(raw)
    def take(stream):
        value, p[stream] = nav.graph_read_varint(raw, p[stream])
        return value
    def signed(stream):
        v = take(stream)
        return v // 2 if not v % 2 else -v // 2 - 1 + (v % 2)
    # Zigzag: odd 1 => -1, 3 => -2.
    def zig(stream):
        v = take(stream)
        return v // 2 if v % 2 == 0 else -(v // 2) - 1
    mode = take(2)
    meta = []
    for i in range(n):
        cell, layer, component, degree, suffix = (take(j) for j in range(5))
        meta.append((nav.graph_cell(cell, cells), layer, degree, degree-suffix))
    result = []
    cs = nav.T / cells
    for i, (cell, layer, degree, base) in enumerate(meta):
        x, y = divmod(cell, cells)
        edges, previous = [], {}
        for e in range(degree):
            if e == base: previous = {}
            offset = raw[p[5]]; p[5] += 1
            target = zig(6) + previous.get(offset, i if offset == 4 else 0)
            previous[offset] = target
            walk, swim = zig(7), zig(8)
            dx, dy = offset // 3 - 1, offset % 3 - 1
            if offset == 4:
                tx, ty = divmod(meta[target][0], cells)
                ax, ay = abs(tx-x), abs(ty-y)
                length = max(ax, ay) + (math.sqrt(2)-1)*min(ax, ay)
            else: length = math.sqrt(2) if dx and dy else 1
            if e < base:
                edges.append(((k + dx*ny + dy if offset != 4 else k)*4096+target,
                              math.floor(length*cs+0.5)+walk+swim))
        result.append((cell, layer, edges))
    return result

frames = []
zones = (source / "Data" / "Zones.lua").read_text()
for map_id, row in re.findall(r"\[(\d+)\] = \{([^\n]+)\}", zones):
    fields = dict(re.findall(r"(map|minX|minY|maxX|maxY) = (-?[\d.]+)", row))
    if len(fields) == 5:
        frames.append(dict(id=int(map_id), **{k:int(v) if k == "map" else float(v) for k,v in fields.items()}))
metadata = dict(schema=1, clientKey=CLIENT, sourceCommit=PIN, sourceArchiveSha256=ARCHIVE_HASH,
                sourceUrl=f"https://github.com/cjber/shortest-path-forever/tree/{PIN}",
                license="GPL-3.0-or-later", roadPreferenceIncluded=False, frames=frames, maps=[])
candidate = out / "world-navigation.tmp"
with zipfile.ZipFile(candidate, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
    for map_id in (0, 1, 2991):
        header, fields, _, _ = read_packed(source / "Nav" / f"Nav{map_id}.lua", map_id)
        if "local wowf 1.60.1.71139," not in header or "\tformat = 4," not in header:
            raise ValueError("Walking data build or format mismatch")
        # Old-build road ratios are neither loaded nor promoted to current evidence.
        nav.read_roads = lambda _: {}
        grid, masks = decode(header, fields, map_id)
        c, gh = nav.CELLS, nav.GH
        size = nav.GW * gh
        map_meta = dict(id=map_id, cx0=nav.CX0, cy0=nav.CY0, nx=nav.NX, ny=nav.NY, cells=c,
                        clusters=len(fields["grid"]), headerSha256=hashlib.sha256(header.encode()).hexdigest())
        metadata["maps"].append(map_meta)
        def global_cell(k, lc):
            return (k//nav.NY*c + lc//c)*gh + k%nav.NY*c + lc%c
        def global_id(node):
            return nav.cell_of(node)*64 + (nav.FLOOR_LAYER[node-size] if node >= size else 0)
        for key in sorted(fields["grid"]):
            k = key-1
            cells = [global_cell(k, lc) for lc in range(c*c)]
            floors = nav.FLOORS_OF.get(k, [])
            local = {n:i+c*c for i,n in enumerate(floors)}
            ground = bytearray(c*c)
            if key in fields["terrain"]:
                r, lc = Reader(fields["terrain"][key]), -1
                while r.pos < len(r.values):
                    s = r.take(); lc += s+1 if s<63 else 64+r.take(3)
                    layer = r.take(); ground[lc] = layer if layer<63 else 255
            payload = io.BytesIO()
            def put(fmt, *v): payload.write(struct.pack("<"+fmt, *v))
            put("iii", 1, c*c, len(floors))
            payload.write(bytes(grid[n] for n in cells)); payload.write(bytes(masks[n] for n in cells)); payload.write(ground)
            for n in cells: put("f", nav.BASE_Z[n])
            for n in floors:
                cell = nav.cell_of(n); gx,gy = divmod(cell,gh)
                put("HBf", (gx%c)*c+gy%c, nav.value_of(grid,n), nav.FLOOR_Z[n-size])
            links=[]
            for n in nav.LINKED_OF.get(k, []):
                gx,gy=divmod(nav.cell_of(n),gh)
                source_local = local[n] if n>=size else (gx%c)*c+gy%c
                for target,cost in nav.LINKS[n].items():
                    # Preserve ordinary directed steps; cliff/drop shortcuts require separate authorization/evidence.
                    if cost is not None: continue
                    links.append((source_local,global_id(target)))
            put("i",len(links))
            for a,b in links: put("iq",a,b)
            rows=graph(base64.b64decode(fields["graph"][key]+"="*(-len(fields["graph"][key])%4)),c,k,nav.NY)
            put("i",len(rows))
            for lc,layer,edges in rows:
                put("HBi",lc,layer,len(edges))
                for target,cost in edges: put("if",target,cost)
            z.writestr(f"{map_id}/{k}.bin",payload.getvalue())
        print(f"Converted map {map_id}: {len(fields['grid'])} verified clusters",flush=True)
    z.writestr("manifest.json",json.dumps(metadata,separators=(",",":")))
candidate.replace(out / "world-navigation.zip")
metadata["outputSha256"]=hashlib.sha256((out/"world-navigation.zip").read_bytes()).hexdigest()
(out/"manifest.json").write_text(json.dumps(metadata,indent=2)+"\n")
print("Prepared native local routing data; no game files or AI accessed.")
