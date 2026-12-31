"""Pack only derived Mainline connectivity and input receipts, never game assets."""
import json
import math
from pathlib import Path
import runpy
import sys
import zipfile

import numpy as np

source = runpy.run_path(str(Path(__file__).with_name("Build-RetailTerrain.py")))
step, vendor, client, digest = (source[k] for k in ("STEP", "VENDOR", "CLIENT", "digest"))


def pack(root, listfile):
    worlds, maps, frames = source["tables"]()
    areas = json.loads((root/"areas.json").read_bytes())
    by_world = {entry["world"]:entry for entry in areas["worlds"]}
    if (areas["client"] != client or len(by_world) != len(areas["worlds"])
            or set(by_world) != {p[0] for group in frames.values() for p in group}):
        raise ValueError("Mismatched terrain area sources")
    source["roads"](listfile)  # Check the classification input, omit unrelated filenames.
    index = dict(client=client, worlds=[], frames=[], listHash=source["LIST_HASH"],
                 observed="2026-12-25",edgeClearance=True,modernDecorations=True,planeClearance=True,cellMasks=True,modelBounds=True,subdividedBounds=True,corridorYards=1,directionalClearance=True,waterMask=True)
    report = ["# Retail world and zone terrain coverage", "", client,
              "", "Counts are candidate cells, the subset with road-like paint and neighbour links. The final column counts links with road paint at both ends. "
              "Map rectangles overlap. Links describe adjacent pairs. They do not establish end-to-end access.",
              "", "| World | UI map | Name | Candidates | Painted | Links | Painted links |", "|---|---|---|---:|---:|---:|---:|"]
    linked_roads = set()
    total_links = 0
    water_cells = 0
    target = vendor / "terrain.zip"
    stage = target.with_suffix(".tmp")
    with zipfile.ZipFile(stage, "w") as archive:
        def add(name, data):
            entry = zipfile.ZipInfo(name)
            entry.create_system = 0
            archive.writestr(entry, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=6)

        for wid in sorted({p[0] for group in frames.values() for p in group}):
            receipt = (root / f"{wid}.json").read_bytes()
            info = json.loads(receipt)
            data = (root / f"{wid}.bin").read_bytes()
            heights = (root / f"{wid}.height").read_bytes()
            if (info["client"] != client or info["world"] != wid or info["missing"] or info.get("cellMasks") is not True
                    or by_world[wid]["sha256"] != info["sha256"]
                    or info.get("modelBounds") is not True or info.get("liquidHashes") != source["LIQUID_HASHES"]
                    or info.get("edgeClearance") is not True or info.get("modernDecorations") is not True
                    or info.get("directionalClearance") is not True or info.get("planeClearance") is not True
                    or info.get("coastalMask") is not True or info.get("directionalSlopes") is not True
                    or info.get("subdividedBounds") is not True or info.get("corridorYards") != 1
                    or len(heights) != 2*info["cells"] or info.get("heightSha256") != digest(heights)
                    or info["wdt"] != int(worlds[wid]["WdtFileDataID"]) or info["sha256"] != digest(data)):
                raise ValueError(f"Unverified world {wid}")
            add(f"{wid}.json",receipt)
            add(f"{wid}.bin",data)
            add(f"{wid}.height",heights)
            index["worlds"].append({k:info[k] for k in ("world","tiles","cells","roads","sha256","heightSha256")})
            boxes = {}
            for area,*parts in by_world[wid]["bounds"]:
                if area <= 0 or area in boxes or not 0 < len(parts) <= 2048 or len(parts)%4:
                    raise ValueError("Invalid area extent")
                for i in range(0,len(parts),4):
                    x,y,right,bottom = parts[i:i+4]
                    if not (0 <= x < right <= 1024 and 0 <= y < bottom <= 1024):
                        raise ValueError("Invalid area rectangle")
                boxes[area] = parts
            index["worlds"][-1]["areas"] = boxes
            grid = np.zeros((8192,8192),np.uint8)
            water_count = 0
            for record in np.frombuffer(data,np.uint8).reshape(info["tiles"],10242):
                x,y = int(record[0])*128,int(record[1])*128
                bits = record[2:8194].reshape(128,64)
                grid[y:y+128,x:x+128:2] = bits & 15
                grid[y:y+128,x+1:x+128:2] = bits >> 4
                water = np.unpackbits(record[8194:],bitorder="little").reshape(128,128)
                if np.any((water == 1) & ((grid[y:y+128,x:x+128] & 3) != 1)):
                    raise ValueError("Invalid water mask")
                water_count += int(water.sum())
            if water_count != info["water"]:
                raise ValueError("Invalid water count")
            water_cells += water_count
            if np.count_nonzero(grid & 1) != info["cells"] or np.count_nonzero(grid & 2) != info["roads"]:
                raise ValueError("Invalid counts")
            y,x = np.nonzero(grid)
            flags = grid[y,x]
            if np.any((flags & 1) == 0):
                raise ValueError("Flag on absent terrain")
            for axis,bit in ((x,4),(y,8)):
                linked = (flags & bit) != 0
                total_links += int(linked.sum())
                if (np.any(axis[linked] == 8191) or
                        np.any((grid[y[linked]+int(bit==8),x[linked]+int(bit==4)] & 1) == 0)):
                    raise ValueError("Edge into missing terrain")
            for mid, group in sorted(frames.items()):
                for world,*bounds in sorted(group):
                    if world != wid:
                        continue
                    south,east,north,west = bounds[:4]
                    def span(a,b):
                        return slice(max(0,math.ceil(4095.5-a/step)),max(0,math.floor(4095.5-b/step)+1))
                    area = grid[span(north,south),span(west,east)]
                    cells,roads = (int(np.count_nonzero(area & bit)) for bit in (1,2))
                    links = int(np.count_nonzero(area[:,:-1] & 4) + np.count_nonzero(area[:-1,:] & 8))
                    painted = 0
                    for segment,bit in ((area,4),(area.T,8)):
                        a,b = segment[:,:-1],segment[:,1:]
                        painted += int(np.count_nonzero(((a & (bit|2)) == (bit|2)) & ((b&2) != 0)))
                    if painted:
                        linked_roads.add(mid)
                    report.append(f"| {wid} | {mid} | {maps[mid]['Name_lang']} | {cells} | {roads} | {links} | {painted} |")
                    if links:
                        index["frames"].append(dict(mapId=mid,world=wid,bounds=bounds,cells=cells,roads=roads))
        add("index.json",json.dumps(index,separators=(",",":")))
    if target.exists() and digest(stage.read_bytes()) == digest(target.read_bytes()):
        stage.unlink()
    else:
        stage.replace(target)
    covered = index["frames"]
    for field in ("mapId","world"):
        print(field,len({f[field] for f in covered}),len({f[field] for f in covered if f["roads"]}))
    print("No connected terrain",[(m,maps[m]["Name_lang"]) for m in set(frames)-{f["mapId"] for f in covered}])
    print("No terrain frame",[(m,r["Name_lang"]) for m,r in maps.items() if m not in frames][:30])
    print("Totals",sum(w["cells"] for w in index["worlds"]),sum(w["roads"] for w in index["worlds"]))
    print(target.stat().st_size,digest(target.read_bytes()))
    report[4:4] = [
        f"{len({f['mapId'] for f in covered})} world and zone maps have linked terrain across "
        f"{len({f['world'] for f in covered})} world IDs. {len(linked_roads)} maps have at least one linked pair "
        f"of painted cells. World grids contain {total_links:,} unique links and {water_cells:,} water cells before cropping.", "",
        "Blue road candidates and green terrain can both form disconnected islands. "
        "See [preparation and limitations](retail-isolation.md#mainline-terrain-preview).", ""]
    report += ["", "## Maps without a linked terrain frame", "",
               "These maps lack a usable transform or connected terrain in this build. No geometry is inferred.", ""]
    linked_maps = {f["mapId"] for f in covered}
    report.extend(f"- {m} {r['Name_lang']}" for m,r in sorted(maps.items()) if m not in linked_maps)
    (vendor.parents[1]/"docs"/"retail-road-coverage.md").write_text("\n".join(report)+"\n",encoding="utf-8")


if __name__ == "__main__":
    pack(Path(sys.argv[1]),Path(sys.argv[2]))
