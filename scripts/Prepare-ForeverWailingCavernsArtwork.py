"""Prepare the exact-build Wailing Caverns client artwork preview."""
import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import re
import runpy
import struct
import zipfile

from PIL import Image
from RetailTerrainChunks import chunks


BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
REVISION = "27f74e296dd2c2c72550a8aa7b0b1d1288dc7a2a"
ADDON_SOURCE = f"https://github.com/Checkov23/ForeverDungeonRoutes/blob/{REVISION}/ForeverDungeonRoutes/Data/Minimaps.lua"
FILES = {
    "Map.csv": "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887",
    "WmoMinimapTexture.csv": "0f4180245b26bf881b06f4f7d16e46e3c21b9d3cab979e1cc39dd568a75c928f",
    "AreaTable.csv": "a27b4d7e8fecd42b8841ab57738fc503417fb8fceeb8015be78755540de060bf",
    "Minimaps-1.8.2.lua": "7f3f362ce39b832c537a0c7ec74290832ef02a81dc01797e0098e05ae4d898b2",
    "791429.wdt": "307a8adb99e832635c68498c5b397f89f4bac831fd45790a1f519b8f9580fce4",
    "7952328.wmo": "3215542ca4034c712e81c465686f371dc7bcc8b757700d9bbd06ed07b2fdc6bd",
    "client-interior-review.json": "9430a5e00e8f24eac7a5c1367066a29f4d603a745310c93d45b9082db22dae68",
}
IMAGE_HASH = "c9f2a416581d922d0080bbc1e44d75eee68ff4a08200011be47860ef15679c68"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def checked(path, expected=None):
    data = path.read_bytes()
    if digest(data) != (expected or FILES[path.name]):
        raise ValueError(f"Unverified Wailing Caverns source {path.name}")
    return data


def prepare(folder, tables, scripts, catalogue_file, sections, output):
    receipt = json.loads(checked(folder / "client-interior-review.json"))
    model = chunks(checked(folder / "7952328.wmo"))
    wdt = chunks(checked(folder / "791429.wdt"))
    placement, = (row for block in wdt["MODF"] for row in struct.iter_unpack("<II12f4H", block))
    if placement[:2] != (7952328, 4294967295) or placement[-2:] != (0, 1024):
        raise ValueError("Unexpected Wailing Caverns model placement")
    model_id, = struct.unpack_from("<I", model["MOHD"][0], 32)
    if model_id != 21066:
        raise ValueError("Unexpected Wailing Caverns model identity")

    def table(name):
        return list(csv.DictReader(io.StringIO(checked(tables / f"{name}.csv").decode("utf-8-sig"))))

    world, = (row for row in table("Map") if row["ID"] == "43")
    area, = (row for row in table("AreaTable") if row["ID"] == "718")
    if (world["MapName_lang"], world["InstanceType"], world["WdtFileDataID"]) != ("Wailing Caverns", "1", "791429") or \
            (area["AreaName_lang"], area["ContinentID"], area["ParentAreaID"]) != ("Wailing Caverns", "43", "0"):
        raise ValueError("Unexpected Wailing Caverns world and area")

    addon = checked(folder / "Minimaps-1.8.2.lua")
    block = re.search(r"\[279\]\s*=\s*\{ -- wailingcaverns[^\n]*\n(.+?)\n\s*\},", addon.decode(), re.S)
    if block is None:
        raise ValueError("Missing published Wailing Caverns view")
    published = [int(file_id) for file_id in re.findall(r"^\s*\{\s*(\d+),", block[1], re.M)]
    textures = table("WmoMinimapTexture")
    tiles = {int(row["FileDataID"]) for row in textures if int(row["WMOID"]) == model_id}
    if len(tiles) != 50 or len(set(published)) != 47 or len(published) != 47 or not set(published) <= tiles:
        raise ValueError("Unexpected Wailing Caverns tile inventory")

    def read(file_id):
        files = [filename for filename in (f"{file_id}.wmo", f"{file_id}.blp") if filename in receipt["files"]]
        filename, = files
        return checked(folder / filename, receipt["files"][filename])

    for file_id in tiles - set(published):
        with Image.open(io.BytesIO(read(file_id))) as tile:
            if tile.convert("RGBA").getchannel("A").getbbox() is not None:
                raise ValueError(f"Unreviewed visible tile {file_id}")

    cave = runpy.run_path(str(scripts / "Prepare-ForeverCaveArtwork.py"))
    render = runpy.run_path(str(scripts / "Prepare-ForeverNativeModelFloor.py"))["render"]
    group_ids = {row["groupId"] for row in receipt["groups"]}
    groups, inventory, exterior, omitted = cave["model_groups"](
        model, {"WmoMinimapTexture": textures}, model_id, group_ids, read, interior_only=True, reviewed_tiles=tiles)
    if inventory != group_ids or {group[0] for group in groups} != group_ids or exterior or omitted or len(groups) != 23:
        raise ValueError("Incomplete Wailing Caverns interior group coverage")
    jpeg, observations, coverage = render(groups, placement[6], minimum_coverage=.98)
    if digest(jpeg) != IMAGE_HASH or observations != receipt["groups"] or coverage != receipt["coverage"]:
        raise ValueError("Unexpected Wailing Caverns rendering")

    owner, = (row for row in json.loads(catalogue_file.read_text(encoding="utf-8")) if row["id"] == 1042523327)
    instance = owner["instance"]
    if (instance["slug"], instance["gameMapId"], instance["parentMapId"], instance["floor"], instance["floorName"]) != \
            ("wailing-caverns", 43, 1413, 1, "Level 1"):
        raise ValueError("Unexpected Wailing Caverns catalogued floor")
    chart = {
        "areaId": 718, "parentMapId": 1413, "name": instance["floorName"], "sha256": digest(jpeg),
        "instanceGameMapId": 43, "instanceFloor": 1, "instanceMapId": owner["id"], "sourceFloor": 279,
        "clientFloorArtwork": True, "interiorSilhouetteCoverage": coverage, "placement": list(placement),
        "sourceModelId": model_id, "groups": observations, "rawFiles": receipt["files"],
    }
    sources = [{"url": ADDON_SOURCE, "sha256": digest(addon)}] + [
        {"url": f"https://wago.tools/db2/{Path(name).stem}/csv?build={BUILD}", "sha256": FILES[name]}
        for name in ("Map.csv", "AreaTable.csv", "WmoMinimapTexture.csv")]
    picture_name = f"instance-section-{owner['id']}-279.jpg"
    with zipfile.ZipFile(sections) as existing:
        catalogue = json.loads(existing.read("manifest.json"))
        if catalogue["clientKey"] != CLIENT:
            raise ValueError("Unexpected dungeon artwork client")
        catalogue["charts"] = [old for old in catalogue["charts"]
                               if (old["instanceMapId"], old["sourceFloor"]) != (owner["id"], 279)] + [chart]
        used = {row["url"] for row in catalogue["sources"]}
        catalogue["sources"].extend(row for row in sources if row["url"] not in used)
        manifest = json.dumps(catalogue, separators=(",", ":")).encode()
        archive_bytes = io.BytesIO()
        with zipfile.ZipFile(archive_bytes, "w") as archive:
            for entry in existing.infolist():
                if entry.filename not in {"manifest.json", picture_name}:
                    archive.writestr(entry, existing.read(entry))
            archive.writestr(zipfile.ZipInfo(picture_name), jpeg)
            archive.writestr(zipfile.ZipInfo("manifest.json"), manifest)
        if archive_bytes.tell() > 6 * 1024 * 1024 or len(catalogue["charts"]) + 1 > 48 or len(manifest) > 272 * 1024:
            raise ValueError("Wailing Caverns preview exceeds the dungeon artwork archive bounds")
    output.write_bytes(archive_bytes.getbuffer())
    print(f"Wailing Caverns: {len(groups)} groups, {len(tiles)} native tiles, {coverage:.1%} silhouette coverage")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("source", "tables", "sections", "output"):
        parser.add_argument(argument, type=Path)
    args = parser.parse_args()
    scripts = Path(__file__).resolve().parent
    catalogue = scripts.parent / "vendor" / "maps" / "instance-catalog.json"
    prepare(args.source, args.tables, scripts, catalogue, args.sections, args.output)
