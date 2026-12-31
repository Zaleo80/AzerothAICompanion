"""Complete the exact Forever Underbelly chart with the client model's floor textures."""

import argparse
from contextlib import closing
from functools import lru_cache, partial
import hashlib
import io
import json
from pathlib import Path
import runpy
import zipfile

from PIL import Image, ImageChops

from MapArchiveStorage import MapArchiveStorage
from ModelArtworkRaster import render_opaque_model_floor


SCRIPTS = Path(__file__).resolve().parent
ENTRY = "instance-interior-2959-16560.jpg"
ORIGINAL_SHA256 = "56dc87cf532954dcbaf2483020603541079a15343bca7706546a89a38ca2623e"
COMPLETED_SHA256 = "05a491ad367de38f26d69f4d6202cf802dc88872850c42c165d6296cd8da58c3"
OUTDOOR_SOURCE_SHA256 = {
    775971: "160452dec4c2b0ae4cbe7468ce52fee91ac7ec521d2cb0f28e955def0d087137",
    777743: "04d0e68d18d755c9a992fce0eaa90dfb609ea54f404299e65bd3bc1e786033dc",
}
MATERIAL_SHA256 = {
    127353: "bfb1ef0fe61795cd9a9f5b21c791b48f335c016121e52d74ceba194acbf32a82",
    127515: "633c5c7be97c68b6ec9215426a35e974291df706ac7cecfe7bb4371ac4fd2082",
    128986: "2a304d1008166bd320a48942565423aadcdb48790a11783d15d2c92c20cd250a",
    128999: "8b97e1f170a8195c65fe6de140ab7348bff3289997e1817ad64756c8fdbe0103",
    129376: "cd0545b2de602c0e57e900a081bbd6f2790cf25c0dad3a54110a0395c2ca3075",
    129566: "d581db3e4ef9ae7b0989b7968a691e51f9a6a8f80e6a8d562cbbf9538511e09d",
    235100: "c4083a5b61f1dd60da569abd6f421c407b057b9670474bf08d4d8ba6803aa7d6",
    235102: "c28ae0f3533511248801436410a258e8d0f533ef732932f11a354cad43a92fa3",
    235103: "57dd1a54ee5112c4dc978fa9f1397789c4e9264d130677e909be410907bd4bdc",
    235104: "5ff3ecd4000af1792e9cfa7be123c37f77546653ca73846720c8e0ca94bd38cb",
    235105: "30a397e9d0755022e4a5c2047e1956b01b8fc94ec7ac4ce164c87d109e99cec9",
    235106: "db57a3c6cad81673dc174cd69db0f9e9ead087e03731a35ae7908aa329a9f218",
    235108: "5f416aacf59f31e41c143f9b120d8c97a1c34da1eb824bbe477356d3769a2512",
    235109: "3dc0b9063b187257d4387845f08994437afe78e4542ba0eb78f0d2a11a75aa00",
    235110: "8387940ddc4803ac1feb262cd4b74629bb00331a3cf42feb1d7c0a86c9b562fd",
    235233: "af0378b327e788a63bb21acc5951fd36aa3e80f64770933ee6b184d763c35fec",
    1032669: "8c2e38d476120d0841797603bd62263a560a48d9353c5f21665a2adeb65df985",
    1032670: "864651a7602e788318059784d5b09687b7c98ccc1df2e06e141acdd059f0103d",
    1032671: "d26535e264d2827740984565022722b0cd393cce1a6ef6437dd7716c992da365",
    1032673: "e05e20c9bb4a112e3c4e3ed6f3a03c0cd50ee69fcc0f1e862b186f3df170b84b",
    1032674: "dcc4ac6d08221d0a71fb953db691b14f6915c7035687686c87108bedd8a6599e",
}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def complete_floor(root, groups, project, original, footprint, *, read_texture):
    rendered, materials = render_opaque_model_floor(root, (raw for _, _, raw, _ in groups),
                                                     project, original.size, read_texture)
    if materials != MATERIAL_SHA256.keys():
        raise ValueError("Unexpected Underbelly material inventory")
    model_mask = rendered.getchannel("A").point(lambda alpha: 255 if alpha == 255 else 0)
    red, green, blue = original.convert("RGB").split()
    low = ImageChops.darker(ImageChops.darker(red, green), blue)
    high = ImageChops.lighter(ImageChops.lighter(red, green), blue)
    # The reviewed tiles use near-white fill where the original floor is absent.
    pale = low.point(lambda value: 255 if value >= 228 else 0)
    neutral = ImageChops.subtract(high, low).point(lambda value: 255 if value <= 12 else 0)
    white = ImageChops.multiply(pale, neutral)
    unseen = ImageChops.lighter(white, ImageChops.invert(original.getchannel("A")))
    replacement = ImageChops.multiply(ImageChops.multiply(unseen, footprint.convert("L")), model_mask)
    count = replacement.histogram()[255]
    reviewed_pixels = footprint.histogram()[255]
    if (count, reviewed_pixels) != (108058, 473646):
        raise ValueError("Unexpected Underbelly material coverage")
    return Image.composite(rendered, original, replacement), {
        "materialFill": {"replacedPixels": count, "footprintPixels": reviewed_pixels,
                         "sourceUrlTemplate": "https://wago.tools/api/casc/{fileId}?version=1.60.1.71619",
                         "textures": MATERIAL_SHA256},
    }


def outdoor_placement(producer, tables, receipt, read):
    area_id, parent_id, assignment_id = 279, receipt["parentMapId"], 46726
    wdt, objects, cell, identity = 775971, 777743, (31, 31), 65105198
    world, = (row for row in tables["Map"] if row["ID"] == "0" and row["InstanceType"] == "0")
    area, = (row for row in tables["AreaTable"] if row["ID"] == str(area_id) and row["ContinentID"] == world["ID"])
    parent, = (row for row in tables["UiMapAssignment"] if row["ID"] == str(assignment_id))
    if (parent["UiMapID"], parent["MapID"], parent["AreaID"], parent["OrderIndex"]) != (
            str(parent_id), world["ID"], area["ParentAreaID"], "0"):
        raise ValueError("Outdoor Dalaran does not belong to the reviewed Alterac Mountains frame")

    def checked(file_id):
        data = read(file_id)
        if digest(data) != OUTDOOR_SOURCE_SHA256.get(file_id):
            raise ValueError(f"Unexpected outdoor Dalaran source file {file_id}")
        return data

    placement = producer["placed_world_model"](world, wdt, objects, cell, identity, receipt["wmoFileId"], checked)
    dungeon = receipt["placement"]
    groups = {int(row["WMOGroupID"]) for row in tables["WMOAreaTable"]
              if row["WMOID"] == str(receipt["wmoId"]) and row["NameSetID"] == str(placement[16])
              and row["AreaTableID"] == area["ID"] and row["AreaName_lang"] in {"The Underbelly", "Cantrips & Crows", "Sewer"}}
    if (placement[1] == dungeon[1] or placement[2:] != tuple(dungeon[2:])
            or groups != {group["groupId"] for group in receipt["groups"]}):
        raise ValueError("Outdoor Dalaran does not share the verified Underbelly floor")
    return {"areaId": area_id, "wdtFileId": wdt, "objectSourceId": objects, "placementId": identity,
            "parentAssignmentId": assignment_id, "objectTile": cell, "nativePlacement": placement,
            "sourceFiles": OUTDOOR_SOURCE_SHA256}


def prepare(library, game, tables_path, layout_path, material_path, baseline, output):
    producer = runpy.run_path(str(SCRIPTS / "Prepare-ForeverCaveArtwork.py"))
    build = producer["BUILD"]
    catalogue = json.loads((SCRIPTS.parent / "vendor/maps/instance-catalog.json").read_bytes())
    tables = producer["read_tables"](tables_path)
    positions = producer["forever_world_map_positions"](layout_path)
    if baseline.resolve() == output.resolve():
        raise ValueError("Use a separate output archive")

    def read_texture(file_id):
        material = (material_path / f"{file_id}.blp").read_bytes()
        if digest(material) != MATERIAL_SHA256.get(file_id):
            raise ValueError(f"Unexpected Forever {build} material {file_id}")
        return material

    with zipfile.ZipFile(baseline) as archive:
        manifest = json.loads(archive.read("manifest.json"))
        if (manifest["clientKey"], manifest["build"]) != (producer["CLIENT"], build):
            raise ValueError("Unexpected Forever artwork archive build")
        chart, = (entry for entry in manifest["charts"]
                  if (entry.get("instanceGameMapId"), entry.get("areaId")) == (2959, 16560))
        if chart["sha256"] not in (ORIGINAL_SHA256, COMPLETED_SHA256) or digest(archive.read(ENTRY)) != chart["sha256"]:
            raise ValueError("Unexpected baseline Underbelly illustration")
        with closing(MapArchiveStorage(library, game, "wowf", "_forever_", build)) as client:
            @lru_cache(maxsize=256)
            def read(file_id):
                data = client.read(file_id)
                if digest(data) != chart["sourceFiles"].get(str(file_id)):
                    raise ValueError(f"Unexpected Underbelly source file {file_id}")
                return data

            picture, receipt = producer["dalaran_underbelly"](
                tables, catalogue, read, positions, complete_artwork=partial(complete_floor, read_texture=read_texture))
            outside = outdoor_placement(producer, tables, receipt, client.read)

        fill = receipt.pop("materialFill")
        if receipt.pop("sha256") != COMPLETED_SHA256 or any(chart.get(key) != value for key, value in receipt.items()):
            raise ValueError("Recreated Underbelly chart differs from the reviewed sources")
        chart.update({"sha256": COMPLETED_SHA256, "materialFill": fill, "outdoorPlacement": outside})

        bundle = io.BytesIO()
        with zipfile.ZipFile(bundle, "w") as completed:
            metadata = json.dumps(manifest, separators=(",", ":")).encode()
            if len(metadata) > 660 * 1024 or len(archive.infolist()) > 237:
                raise ValueError("Forever cave artwork exceeds the loader limits")
            for entry in archive.infolist():
                if entry.filename == ENTRY:
                    contents = picture
                elif entry.filename == "manifest.json":
                    contents = metadata
                else:
                    contents = archive.read(entry)
                completed.writestr(entry, contents)
        if bundle.tell() > 22 * 1024 * 1024:
            raise ValueError("Forever cave artwork archive exceeds the loader size limit")
        output.write_bytes(bundle.getbuffer())
    print(f"Added original textures on {fill['replacedPixels']} reviewed Underbelly pixels.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("library", "game", "tables", "layout", "materials", "baseline", "output"):
        parser.add_argument(name, type=Path)
    arguments = parser.parse_args()
    prepare(arguments.library, arguments.game, arguments.tables, arguments.layout, arguments.materials,
            arguments.baseline, arguments.output)
