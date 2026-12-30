"""Add original Forever encounter terrain to the regional map previews."""

import argparse
import io
import json
from pathlib import Path
import runpy
import struct
import zipfile

from PIL import Image, ImageOps

from NativeTerrainDetail import terrain_areas
from RetailTerrainChunks import chunks


# Physical world, UI parent, area, WDT, instance type, number of original tiles.
ENCOUNTERS = (
    (2789, 1419, 15531, 5922434, 2, 9, "The Tainted Scar", "Blasted Lands", "tainted-scar",
     "8ca0183f1543a0aceaa4bba951e904baa73495b47ff218b7cd2362829322e9df",
     "https://foreverbase.org/en/db/instance/the-tainted-scar/"),
    (2791, 1447, 15532, 5930564, 2, 20, "Storm Cliffs", "Azshara", "storm-cliffs",
     "7a869508dd0dca0a64208fd6a94ee46afeffc073e1987abf5176d9c549888021",
     "https://foreverdb.net/dungeons/overview"),
    (2804, 1451, 15825, 6081492, 2, 9, "The Crystal Vale", "Silithus", "crystal-vale",
     "fce52c9eddd98730b97218ae315cc128dec469f42b48303babb120688af62ac7",
     "https://foreverdb.net/dungeons/overview"),
    (3049, 2482, 16870, 7580104, 1, 9, "Archimonde's Fall", "Mount Hyjal", "archimondes-fall",
     "89397fe096e0576e29b4a172fb5a4687578c801dd89574eef12d18a66424c24a",
     "https://www.zockify.com/forever/taldramir/"),
)


def render(directory, wdt_id, area_id, expected_tiles, file_index_hash, digest):
    index = (directory / "files.json").read_bytes()
    if digest(index) != file_index_hash:
        raise ValueError(f"Unverified terrain source list for {wdt_id}")
    files = json.loads(index)

    def read(file_id, extension):
        name = f"{file_id}.{extension}"
        data = (directory / name).read_bytes()
        if digest(data) != files[name]:
            raise ValueError(f"Unverified terrain file {name}")
        return data

    wdt = chunks(read(wdt_id, "wdt"))
    grid, = wdt["MAID"]
    main, = wdt["MAIN"]
    if len(grid) != 64 * 64 * 32 or len(main) != 64 * 64 * 8:
        raise ValueError(f"Invalid terrain index for {wdt_id}")
    tiles = []
    for i, ids in enumerate(struct.iter_unpack("<8I", grid)):
        adt, *_, texture = ids
        flags, = struct.unpack_from("<I", main, i * 8)
        if adt or texture or flags & 1:
            if not adt or not texture or not (flags & 1):
                raise ValueError(f"Missing native terrain or texture in cell {i} of {wdt_id}")
            tiles.append((i % 64, i // 64, adt, texture))

    if len(tiles) != expected_tiles:
        raise ValueError(f"Unexpected number of terrain tiles for {wdt_id}")
    left, top = (min(tile[i] for tile in tiles) for i in (0, 1))
    right, bottom = (max(tile[i] for tile in tiles) + 1 for i in (0, 1))
    if expected_tiles != (right - left) * (bottom - top):
        raise ValueError(f"Incomplete terrain grid for {wdt_id}")
    original = Image.new("RGB", ((right - left) * 512, (bottom - top) * 512))
    for x, y, adt, texture in tiles:
        if {area for _, _, area in terrain_areas(adt, lambda id: read(id, "adt"))} != {area_id}:
            raise ValueError(f"Unexpected encounter area assignment for {adt}")
        with Image.open(io.BytesIO(read(texture, "blp"))) as tile:
            if tile.format != "BLP" or tile.size != (512, 512):
                raise ValueError(f"Malformed encounter texture {texture}")
            original.paste(tile.convert("RGB"), ((x - left) * 512, (y - top) * 512))

    picture = ImageOps.contain(original, (1002, 668), Image.Resampling.LANCZOS)
    frame = Image.new("RGB", (1002, 668), (22, 26, 29))
    frame.paste(picture, ((frame.width - picture.width) // 2, (frame.height - picture.height) // 2))
    output = io.BytesIO()
    frame.save(output, "JPEG", quality=94, optimize=True)
    return output.getvalue(), tiles, files


def prepare(source, tables_directory, archive_path, output):
    producer = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverCaveArtwork.py")))
    build, client, digest = (producer[key] for key in ("BUILD", "CLIENT", "digest"))
    table_hashes = {name: producer["TABLES"][name] for name in ("Map", "AreaTable", "UiMap", "UiMapAssignment")}
    tables = producer["read_tables"](tables_directory, table_hashes)
    replacements = {}
    for world, parent, area, wdt, kind, expected_tiles, name, parent_name, folder, index_hash, reference in ENCOUNTERS:
        world_row, = (r for r in tables["Map"] if r["ID"] == str(world) and r["Directory"] == str(world)
                      and r["MapName_lang"] == name and r["InstanceType"] == str(kind) and r["WdtFileDataID"] == str(wdt))
        area_row, = (r for r in tables["AreaTable"] if r["ID"] == str(area) and r["AreaName_lang"] == name
                     and r["ContinentID"] == world_row["ID"] and r["ParentAreaID"] == "0")
        parent_row, = (r for r in tables["UiMap"] if r["ID"] == str(parent) and r["Name_lang"] == parent_name
                       and r["System"] == "0" and r["Type"] == "3")
        assignment, = (r for r in tables["UiMapAssignment"] if r["UiMapID"] == parent_row["ID"]
                       and r["OrderIndex"] == "0" and r["MapID"] != world_row["ID"])
        if any(r["MapID"] == world_row["ID"] for r in tables["UiMapAssignment"]):
            raise ValueError(f"Unexpected authored map for {name}")

        picture, tiles, files = render(source / f"{folder}-{build.rsplit('.', 1)[1]}", wdt, area, expected_tiles,
                                       index_hash, digest)
        receipt = {"areaId": int(area_row["ID"]), "parentMapId": parent, "parentAssignmentId": int(assignment["ID"]),
                   "name": name, "terrainMinimap": True, "positioned": False, "sha256": digest(picture),
                   "nativeGameMapId": world, "wdtFileId": wdt, "sourceFiles": files,
                   "sourceAreaChunks": expected_tiles * 256, "tiles": tiles, "sourceReference": reference}
        replacements[f"terrain-{area}.jpg"] = (receipt, picture)
        print(f"{parent_name}: {name} has all {len(tiles)} native Forever terrain tiles.")

    bundle = io.BytesIO()
    with zipfile.ZipFile(archive_path) as archive, zipfile.ZipFile(bundle, "w") as updated:
        manifest = json.loads(archive.read("manifest.json"))
        if (manifest["clientKey"], manifest["build"]) != (client, build):
            raise ValueError("Unexpected Forever terrain archive")
        for entry in archive.infolist():
            if entry.filename != "manifest.json" and entry.filename not in replacements:
                updated.writestr(entry, archive.read(entry))
        charts = manifest["charts"]
        manifest["charts"] = [chart for chart in charts if
                              not chart.get("terrainMinimap") or chart.get("instanceGameMapId") or
                              f"terrain-{chart['areaId']}.jpg" not in replacements]
        for name, (receipt, picture) in replacements.items():
            manifest["charts"].append(receipt)
            updated.writestr(zipfile.ZipInfo(name), picture)
        urls = [target[-1] for target in ENCOUNTERS]
        urls.append(f"https://wago.tools/api/casc/7580104?version={build}")
        for url in dict.fromkeys(urls):
            if all(item["url"] != url for item in manifest["sources"]):
                manifest["sources"].append({"url": url})
        updated.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")), zipfile.ZIP_DEFLATED)
    output.write_bytes(bundle.getbuffer())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("exact_tables", type=Path)
    parser.add_argument("existing_archive", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    prepare(args.source, args.exact_tables, args.existing_archive, args.output)
