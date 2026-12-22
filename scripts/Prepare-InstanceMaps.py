"""Prepare offline Forever instance references from public, attributed source snapshots.

Run Download-InstanceMapSources.ps1 first, then pass its directory as the sole argument.
Only factual map positions are imported; source routes, tactics and recommendations are excluded.
"""
import csv
import hashlib
import io
import json
import pathlib
import re
import sys
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[1]
DEST = ROOT / "vendor/maps"
CLIENT = "Forever/1.60.1/71139"


def journal_data(raw):
    text = raw.decode("utf-8-sig")
    flight = "".join(json.loads(chunk) for chunk in re.findall(
        r'self\.__next_f\.push\(\[1,("(?:[^"\\]|\\.)*")\]\)', text))
    start = flight.find('"d":{')
    if start < 0:
        raise ValueError("Journal data format changed")
    return json.JSONDecoder().raw_decode(flight[start + 4:])[0]


def normalize(name):
    return re.sub(r"[^a-z0-9]", "", name.lower().removeprefix("the "))


def prepare(source):
    current = {int(row["ID"]): row for row in csv.DictReader(
        (source / "Map.csv").read_text(encoding="utf-8-sig").splitlines())}
    atlas_raw = (source / "instances.js").read_bytes()
    atlas = json.loads(atlas_raw.decode().split(" = ", 1)[1].rstrip(";\n"))
    identities = atlas["instances"]
    maps, sources, used, gaps = [], [], set(), []

    def provenance(url, raw):
        item = {"url": url, "sha256": hashlib.sha256(raw).hexdigest()}
        if item not in sources:
            sources.append(item)

    provenance("https://wago.tools/db2/Map/csv?build=1.60.1.71139", (source / "Map.csv").read_bytes())
    provenance("https://foreverwowmap.com/data/instances.js", atlas_raw)

    def make(slug, name, kind, game_id, parent, index, label, url, art_url, raw_art, points, source_build=None, unplaced=None):
        if game_id not in current or current[game_id]["InstanceType"] != ("2" if kind == "Raid" else "1"):
            raise ValueError("Instance identity does not match the pinned client: " + slug)
        # These are private display identifiers, never client UiMap IDs or routing destinations.
        map_id = 1_000_000_000 + int.from_bytes(hashlib.sha256(f"{slug}:{index}".encode()).digest()[:4], "big") % 900_000_000
        if map_id in used:
            raise ValueError("Instance display ID collision")
        used.add(map_id)
        image = Image.open(io.BytesIO(raw_art)).convert("RGB")
        if image.width < 600 or image.height < 400:
            raise ValueError("Unexpected instance artwork dimensions")
        image.resize((1002, 668), Image.Resampling.LANCZOS).save(DEST / f"{map_id}.jpg", quality=92)
        for point in points:
            point["mapId"] = map_id
            if not (0 <= point["x"] <= 1 and 0 <= point["y"] <= 1):
                raise ValueError("Invalid source boss coordinates")
        maps.append({"id": map_id, "name": f"{kind} · {name} — {label}", "imageSource": art_url,
                     "sourceUrl": url, "artSha256": hashlib.sha256((DEST / f"{map_id}.jpg").read_bytes()).hexdigest(),
                     "points": points, "instance": {"slug": slug, "name": name, "kind": kind,
                     "gameMapId": game_id, "parentMapId": parent, "floor": index, "floorName": label,
                     "clientKey": CLIENT, "sourceBuild": source_build, "unplacedBosses": unplaced or []}})

    for path in sorted(source.glob("journal-*.html")):
        # The downloader uses the canonical slug; exploratory aliases are not inputs.
        data = journal_data(path.read_bytes())
        if path.stem != "journal-" + data["slug"]:
            continue
        slug, name = data["slug"], data["name"]
        url = "https://foreverjournal.pro/dungeon/" + slug
        provenance(url, path.read_bytes())
        key = normalize(name)
        candidates = [i for i in identities if i["kind"] == "dungeon" and
                      (normalize(i["name"]) == key or normalize(i["name"]) in key or normalize(i["id"]) == normalize(slug))]
        if not candidates:
            raise ValueError("Unresolved instance identity: " + name)
        identity = max(candidates, key=lambda i: len(normalize(i["name"])))
        ref = data.get("map") or {}
        available = {index for index, art in enumerate(ref.get("floors", []), 1)
                     if (source / pathlib.PurePosixPath(art).name).exists()}
        placed = {boss["name"] for boss in ref.get("bosses", []) if boss["floor"] in available}
        unplaced = sorted({boss["name"] for boss in data["bosses"]} - placed)
        if not ref.get("floors"):
            gaps.append({"instance": name, "reason": "Source publishes no floor diagram."})
        for index, art in enumerate(ref.get("floors", []), 1):
            if not (source / pathlib.PurePosixPath(art).name).exists():
                gaps.append({"instance": name, "floor": index, "reason": "Published artwork URL is unavailable.", "url": "https://foreverjournal.pro" + art})
                continue
            points = []
            for number, boss in enumerate(ref.get("bosses", [])):
                if boss["floor"] != index:
                    continue
                row = next((b for b in data["bosses"] if b["name"] == boss["name"]), {})
                notes = f"{name} · {ref['floorLabels'][index - 1]}. Published encounter position on this floor diagram."
                if row.get("rare"):
                    notes += " Rare encounter; presence is not guaranteed."
                points.append({"id": f"instance:{slug}:boss:{number}", "name": boss["name"],
                               "category": "Boss", "x": boss["x"], "y": boss["y"],
                               "source": "Forever Dungeon Journal · Exehn", "sourceUrl": url,
                               "notes": notes})
            art_url = "https://foreverjournal.pro" + art
            provenance(art_url, (source / pathlib.PurePosixPath(art).name).read_bytes())
            make(slug, name, "Dungeon", identity["mapID"], data.get("entrance", {}).get("mapID") or identity["parentZone"],
                 index, ref["floorLabels"][index - 1], url, art_url, (source / pathlib.PurePosixPath(art).name).read_bytes(), points, unplaced=unplaced)

    # Raid diagrams are explicitly dated snapshots from an earlier Forever build. Do not silently
    # relabel their positions as current-build observations. Current Map.csv verifies identity only.
    for instance in identities:
        if instance["kind"] != "raid" and instance["id"] != "blackrock-spire":
            continue
        slug = instance["id"]
        art_url = "https://foreverwowmap.com/" + instance["image"]
        image_raw = (source / pathlib.PurePosixPath(instance["image"]).name).read_bytes()
        composite = Image.open(io.BytesIO(image_raw))
        for index, floor in enumerate(instance["floors"], 1):
            points = [{"id": f"instance:{slug}:boss:{number}", "name": boss["name"], "category": "Boss",
                       "x": boss["x"] / 100, "y": boss["y"] / 100,
                       "source": "Forever Map · build " + atlas["source"]["forever_build"],
                       "sourceUrl": "https://foreverwowmap.com/#d=" + slug,
                       "notes": f"{floor['name']}. Reference position from Forever build {atlas['source']['forever_build']}; current layout and encounter availability are unverified."}
                      for number, boss in enumerate(instance["bosses"]) if boss["floor"] == floor["uiMapID"]]
            cropped = composite.crop((0, floor["y0"], floor["w"], floor["y0"] + floor["h"]))
            buffer = io.BytesIO(); cropped.save(buffer, format="PNG")
            make(slug, instance["name"], "Raid" if instance["kind"] == "raid" else "Dungeon", instance["mapID"], instance["parentZone"], index, floor["name"],
                 "https://foreverwowmap.com/#d=" + slug, art_url, buffer.getvalue(), points, atlas["source"]["forever_build"],
                 sorted({e['name'] for e in instance['encounters']} - {b['name'] for b in instance['bosses']}))
        provenance(art_url, image_raw)

    (DEST / "instance-catalog.json").write_text(json.dumps(sorted(maps, key=lambda m: m["name"]), indent=2, ensure_ascii=False), encoding="utf-8")
    (DEST / "instance-sources.json").write_text(json.dumps({"clientKey": CLIENT, "observedOn": "2026-12-04", "sources": sources, "gaps": gaps}, indent=2), encoding="utf-8")
    print(f"Prepared {len(maps)} instance floors with {sum(len(m['points']) for m in maps)} boss markers.")


if __name__ == "__main__":
    prepare(pathlib.Path(sys.argv[1]))
