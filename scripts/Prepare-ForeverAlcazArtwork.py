"""Prepare the exact-build Alcaz Prison and Maximum Security artwork previews."""

import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import runpy
import struct
import zipfile

from PIL import Image, ImageChops

from ForeverInstanceArtworkArchive import write_instance_previews
from ForeverMapUtilsLayouts import LAYOUT, read_layout
from RetailTerrainChunks import chunks


BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
WORLD = 2994
WDT = 7244526
MODEL_FILE = 7490002
MODEL = 20008
PLACEMENT = 65701213
SCRIPTS = Path(__file__).resolve().parent
CATALOGUE = SCRIPTS.parent / "vendor" / "maps" / "instance-catalog.json"
ADDON = "https://www.curseforge.com/wow/addons/maputils/files/10708285"
ADDON_HASH = "feabd9e887ffa4bc38d19cbc778aa9953687fe40d095dc46b29406cd4e6dce12"
LAYOUT_HASH = "25c179e0b4e9f077b949714acdcd72c7dc8375d83b25fee58d9cc7c99f5ddc31"
SOURCE_HASHES = {
    "alcaz-placement-proof.json": "e3b5a8bf2944781a8a8f9b21b8c2d752c1247d0fa76256d9863c4b2b231d3974",
    "alcaz-model-group-proof.json": "6c6ab880a27002f550e0164b4d33928728f9ba14b66210b8735f2a2a58c8e4a4",
    "alcaz-native-verified-images.json": "6d7d491fd1f0cb540fd8d3e1307842f9286b03108fd1119227201805e1178c45",
}
MODEL_HASH = "bb0e0544a79b582ee79eb3b2655aadb0d11216595f9925738ddd527b0234847d"
TABLE_HASHES = {
    "WmoMinimapTexture.csv": "0f4180245b26bf881b06f4f7d16e46e3c21b9d3cab979e1cc39dd568a75c928f",
    "WMOAreaTable.csv": "7c7d993af2639e903e429613e260b5871a99262d7777dc0cfc8063f695fd71f2",
}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def checked(path, expected):
    data = path.read_bytes()
    if digest(data) != expected:
        raise ValueError(f"Unverified Alcaz Prison input: {path.name}")
    return data


def prepare(addon, native, tables, sections, output):
    placement_proof, group_proof, views = (json.loads(checked(native / name, sha)) for name, sha in SOURCE_HASHES.items())
    placement_record = placement_proof["placements"][str(PLACEMENT)]
    wdt = chunks(checked(native / f"{WDT}.wdt", placement_proof["wdtSha256"]))
    column, row = placement_record["index"]
    object_file = placement_record["file"]
    if object_file not in struct.unpack_from("<3I", wdt["MAID"][0], (row * 64 + column) * 32)[1:]:
        raise ValueError("Alcaz Prison object tile is absent from the source world")
    object_tile = chunks(checked(native / f"{object_file}.obj", placement_record["sha"]))
    placement, = (record for payload in object_tile["MODF"] for record in struct.iter_unpack("<II12f4H", payload)
                  if record[:2] == (MODEL_FILE, PLACEMENT))
    if list(placement) != placement_record["placement"] or placement[-2:] != (0, 1024):
        raise ValueError("Unexpected Alcaz Prison model placement")
    root = chunks(checked(native / f"{MODEL_FILE}.wmo", MODEL_HASH))
    if struct.unpack_from("<I", root["MOHD"][0], 32)[0] != MODEL:
        raise ValueError("Unexpected Alcaz Prison model identity")

    with zipfile.ZipFile(io.BytesIO(checked(addon, ADDON_HASH))) as archive:
        data = archive.read(LAYOUT)
    if digest(data) != LAYOUT_HASH:
        raise ValueError("Unexpected MapUtils Alcaz Prison layout")
    _, layout = read_layout(data.decode(), WORLD, WORLD)
    published = {entry[0] for entry in layout}
    rows = {Path(name).stem: list(csv.DictReader(io.StringIO(checked(tables / name, sha).decode("utf-8-sig"))))
            for name, sha in TABLE_HASHES.items()}
    textures = {int(item["FileDataID"]) for item in rows["WmoMinimapTexture"] if int(item["WMOID"]) == MODEL}
    if len(published) != 30 or published != textures:
        raise ValueError("The published Alcaz Prison textures differ from the native model")

    cave = runpy.run_path(str(SCRIPTS / "Prepare-ForeverCaveArtwork.py"))
    terrain = runpy.run_path(str(SCRIPTS / "Prepare-ForeverDungeonExteriors.py"))
    world, = (row for row in terrain["table"](tables, "Map.csv") if int(row["ID"]) == WORLD)
    if (world["MapName_lang"], world["InstanceType"], int(world["WdtFileDataID"])) != ("Alcaz Prison", "1", WDT):
        raise ValueError("Unexpected Alcaz Prison physical world")
    renderer = cave["INSTANCE_ART"]
    maps = json.loads(CATALOGUE.read_bytes())
    charts, pictures = [], {}

    def read(file_id):
        entry = group_proof["files"][str(file_id)]
        return checked(native / entry["name"], entry["sha256"])

    for floor, view in enumerate(views, 1):
        named = {int(row["WMOGroupID"]) for row in rows["WMOAreaTable"] if int(row["WMOID"]) == MODEL
                 and row["NameSetID"] == "0" and row["AreaName_lang"] == view["name"]}
        groups, _, exterior, _ = cave["model_groups"](root, rows, MODEL, named, read, interior_only=True, reviewed_tiles=published)
        rendered_groups = []
        for group, bounds, raw, texture in groups:
            if group == 80425:
                aligned = Image.new("RGBA", texture.size)
                aligned.paste(texture, (6, -1))
                outline = renderer["silhouette"](raw, texture.size, bounds[0], bounds[1] + (texture.height - 1) / 2)
                visible = renderer["opacity"](aligned)
                if (ImageChops.logical_and(outline, visible).histogram()[255],
                        ImageChops.logical_or(outline, visible).histogram()[255]) != (3237, 3284):
                    raise ValueError("Unexpected source texture alignment for Alcaz Prison group 80425")
                texture = aligned
            rendered_groups.append((group, bounds, raw, texture))
        if len(rendered_groups) != view["groupCount"] or exterior:
            raise ValueError("Unexpected Alcaz Prison named floor group identities")
        image, _, coverage = renderer["render"](rendered_groups, placement[6], minimum_coverage=.95)
        if digest(image) != view["jpeg"] or coverage != view["coverage"]:
            raise ValueError("Unexpected Alcaz Prison floor image")

        row, = (entry for entry in maps if (entry["instance"]["gameMapId"], entry["instance"]["floor"]) == (WORLD, floor))
        instance = row["instance"]
        if (instance["clientKey"], instance["kind"], instance["parentMapId"]) != ("Forever/1.60.1/71139", "Dungeon", 1445):
            raise ValueError("Unexpected Alcaz Prison atlas identity")
        evidence = {
            "nativeLabel": view["name"], "roomCount": view["groupCount"], "silhouetteCoverage": coverage,
            "wdt": WDT, "wdtSha256": placement_proof["wdtSha256"], "placement": PLACEMENT,
            "modelFile": MODEL_FILE, "modelSha256": MODEL_HASH, "sourceReceipts": SOURCE_HASHES,
        }
        if view["trim"] is not None:
            evidence["verifiedTextureOffset"] = view["trim"]
        pictures[f"instance-section-{row['id']}-{WORLD}.jpg"] = image
        charts.append({"areaId": 16620, "parentMapId": instance["parentMapId"], "name": instance["floorName"],
                       "sha256": digest(image), "instanceGameMapId": WORLD, "instanceFloor": floor,
                       "instanceMapId": row["id"], "sourceFloor": WORLD, "clientFloorArtwork": True, "evidence": evidence})

    output.write_bytes(sections.read_bytes())
    sources = [{"url": ADDON, "sha256": ADDON_HASH, "layoutEntry": LAYOUT, "layoutSha256": LAYOUT_HASH},
               {"url": f"https://wago.tools/api/casc/{WDT}?version={BUILD}", "sha256": placement_proof["wdtSha256"]}]
    sources.extend({"url": f"https://wago.tools/db2/{Path(name).stem}/csv?build={BUILD}", "sha256": sha}
                   for name, sha in TABLE_HASHES.items())
    write_instance_previews(output, CLIENT, charts, pictures, sources)
    print("Prepared exact client artwork for both Alcaz Prison floors.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("maputils", "native", "tables", "sections", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    prepare(args.maputils, args.native, args.tables, args.sections, args.output)
