"""Prepare display-only Retail map images from exact Mainline minimap tiles."""

import argparse
import csv
from dataclasses import dataclass
import hashlib
import io
import json
import math
import re
import runpy
from pathlib import Path
import struct
import zipfile

from PIL import Image, ImageChops, ImageDraw, ImageEnhance, ImageFont, ImageOps

from ModelArtworkRaster import render_layered_model_floor, render_opaque_model_floor
from NativeTerrainDetail import terrain_areas, terrain_detail
from RetailInteriorPreview import render_sections, room_canvas
from RetailTerrainChunks import chunks
from RetailTerrainSource import BUILD


VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "retail"
MAP_INPUTS = {1515: ".", 1643: ".", 1715: ".", 1762: ".", 2063: "overview-2063", 2668: "great-sea-2668"}
TERRAIN_VERSIONS = {76: "azshara-76", 1317: "azshara-76",
                    108: "legacy-exploration-108", 194: "legacy-exploration-194",
                    **dict.fromkeys((91, 112, 397, 519, 1537, 1576, 2162), "alterac-variants-terrain"),
                    **dict.fromkeys((92, 93, 623, 837, 1339, 1366, 1383), "brawl-variants-terrain"),
                    943: "stromgarde-warfront-terrain", 1044: "stromgarde-warfront-terrain",
                    1203: "darkshore-warfront-terrain", 1332: "darkshore-warfront-terrain",
                    1333: "darkshore-warfront-terrain", 1338: "darkshore-warfront-terrain",
                    1045: "thros", 1960: "legacy-wdt-art-review/scenario-review/maw-introduction-terrain-review",
                    2070: "arathi-story-and-return", 2146: "tyrs-fall", 2228: "tyrs-black-empire",
                    2257: "arathi-story-and-return", 2372: "arathi-story-and-return", 2451: "arathi-story-and-return",
                    2716: "jaina-lorewalking", 2717: "jaina-lorewalking", 2718: "jaina-lorewalking"}
TERRAIN_VERSIONS_WITH_NATIVE_VOID = {91, 943, 1044, 1045, 1203, 1332, 1333, 1338, 1537, 2070, 2146, 2162, 2372, 2451}
TERRAIN_VERSION_RECEIPTS = {
    91: "3615AE1C16AE5A088EF8902A78B05034DE0342A0872D55705BE5BE1B61535A0B",
    92: "2DBDA06D851E56642C796AA3EDAD40EFB8D2F3A86211C9ABFFB831860A98F9CA",
    93: "85973DB99B82876AB681A1E14DE88C555609F80C39B694C41B5F88D062BB97E1",
    112: "4AE4BAA2029C0883CEF57E6D78E6339D0023855A060922389D4B9F142A897F8F",
    397: "973E03414750E8A3FCD506C054235354C972E00FBD18A49A732A9D57100EDA47",
    519: "DFD8ACEC24361499EBEAFA46C55DE8DC1576157871B8CF4DD7B1F60AC7186516",
    623: "B0EA2C56D00C8A2384FFD28B9963F69844095033D5F0D336651E3D5D41F87140",
    837: "E611DB98AA7F1C38BBC7535C2E5EFD041D33911D9DE6F839613DFC820B53C34F",
    943: "D08A5A14221D82D90003FB7F2C8C051B1133D179B1FB27B7404C29AEF76502C8",
    1044: "C7784170B4C2C1536656013EC13581FE53E065237879FC1A5FFE6E5E2D316CD1",
    1203: "65E124473C2F036E746AA8594375E2B932FE770F2947CB1EDF34B4023F6E1325",
    1332: "EA1C9D3F619388D2981FFBCACCB36EC04B0AB8EED5AAA81A86413C6BB8D94B0F",
    1333: "4FF4E5D009B3D8B3A9B165F6F2F674B2A5D14FFF0CE52AF7CE6C645FE145A301",
    1338: "F3BC570CAE1CD1505B019094E9A76DF47B0478A7D2FE8D591D811F4BA9809EC3",
    1339: "60AD64CA9F14CFBA5ABBAE67B50B66F028E6092002B73AE2AB1189F53F5E7C22",
    1366: "2BC5396899ED8FC31A81EE78ADCF8042E0F003CD3338299C608942F5A316EABE",
    1383: "59307582203D3E45D84D9CBC12FB1D5A4494AED5E07446E0739CACC72863032A",
    1537: "1926C6D5D34C32D2682BAA87441AF442B55991E158866735C05344B7463BD4EA",
    1576: "DA4A3AD24F2D8A94705616518731EC13AA4EAA25EDCC645068064CA2ADE36667",
    2162: "CC773FB9F9DE01EA10E467596D0CE9FA639CBA1929BABE6A49321CEFF1AD3093",
}
TERRAIN_VERSIONS_FIT_TO_FOOTPRINT = {1045, 2070}
TERRAIN_VERSION_SHARED_ASSIGNMENTS = {2257: (67564, 67616)}
TERRAIN_VERSION_MODEL_ANCHORS = {2228: (44733890, 4892444, ((67436, 68662), (67437, 68663)))}
# Reviewed outdoor areas and their own Nazjatar frame. Only Gate of the Queen is the raid entrance.
TERRAIN_DETAILS = (
    ((10546, 1355, (517, 430, 541, 446), 81), 1515),
    ((11383, 1355, (516, 456, 537, 470), 41), None),
)
TERRAIN_DETAIL_FILES = "BECB1980A47A734BF00BE7B41005C3D26A82F208E927282E55ACEC12CD3ECCE9"
MALDRAXXUS_TERRAIN_DETAILS = (
    ((13340, 1536, (578, 380, 599, 394), 71), None),
    ((12777, 1536, (530, 414, 566, 438), 259), None),
)
MALDRAXXUS_TERRAIN_DETAIL_FILES = "23187ADE619F64A1A8056C7C9212B77F959A450158CE4C2950D0403661D85347"
TILE_YARDS = 1600 / 3
TILE_PIXELS = 512
WDT_GRID = 64
FRAME_SIZE = (1002, 668)
LARGE_MINIMAP_FRAMES = {2063: (3006, 2004), 2668: (3006, 2004)}


def digest(data):
    return hashlib.sha256(data).hexdigest().upper()


def read_table(archive, name, manifest):
    file = name + ".csv"
    receipt = manifest[file]
    original = archive.read(file)
    if (digest(original) != receipt["sha256"].upper()
            or receipt["url"] != f"https://wago.tools/db2/{name}/csv?build={BUILD}"):
        raise ValueError(f"Mismatched {name} source")
    return list(csv.DictReader(io.StringIO(original.decode("utf-8-sig"))))


def checked(path, expected):
    data = path.read_bytes()
    if digest(data) != expected.upper():
        raise ValueError(f"Mismatched source file {path.name}")
    return data


def painted_minimap_layer(pixels):
    red, green, blue, alpha = pixels.split()
    maximum = ImageChops.lighter(ImageChops.lighter(red, green), blue)
    pixels.putalpha(ImageChops.multiply(alpha, maximum.point(lambda value: 255 if value else 0)))
    return pixels


def render(source, receipt, row, *, artwork_layer=False, fit_native_footprint=False, frame_size=FRAME_SIZE):
    west, north, east, south = (32 - float(row[f"Region_{i}"]) / TILE_YARDS for i in (4, 3, 1, 0))
    if not (all(math.isfinite(edge) for edge in (west, north, east, south))
            and west < east and north < south
            and math.isclose((east - west) / (south - north), 1.5, abs_tol=.005)):
        raise ValueError(f"Invalid frame for {row['UiMapID']}")
    left, top = math.floor(west), math.floor(north)
    width, height = math.ceil(east) - left, math.ceil(south) - top
    if width * height > 8192:
        raise ValueError(f"Oversized frame for {row['UiMapID']}")
    expected_cells = {(x, y) for y in range(top, top + height) for x in range(left, left + width)}
    inside = {(x, y) for x, y in expected_cells if 0 <= x < WDT_GRID and 0 <= y < WDT_GRID}
    tiles = receipt["tiles"]
    empty = receipt.get("noIndex", [])
    outside = receipt.get("outsideGrid", [])
    cells = {(x, y) for x, y, _, _ in tiles} | {tuple(cell) for cell in empty}
    if (receipt.get("unavailable") or len(tiles) + len(empty) != len(cells) or cells != inside
            or len(outside) != len(expected_cells - inside)
            or {tuple(cell) for cell in outside} != expected_cells - inside):
        raise ValueError(f"Incomplete frame for {row['UiMapID']}")

    wdt = checked(source / f"{receipt['wdtFileId']}.wdt", receipt["wdtHash"])
    wdt_chunks = chunks(wdt)
    maid, = wdt_chunks["MAID"]
    main, = wdt_chunks["MAIN"]
    if len(maid) != WDT_GRID ** 2 * 32 or len(main) != WDT_GRID ** 2 * 8:
        raise ValueError("Unexpected WDT map index")
    # MAID stores the minimap FileDataID as the last member of each tile entry.
    def minimap_id(x, y):
        return struct.unpack_from("<I", maid, (y * WDT_GRID + x) * 32 + 28)[0]

    for x, y in empty:
        index = y * WDT_GRID + x
        terrain_id, = struct.unpack_from("<I", maid, index * 32)
        flags, = struct.unpack_from("<I", main, index * 8)
        if minimap_id(x, y) or terrain_id or flags & 1:
            raise ValueError(f"Unmatched empty cell for {row['UiMapID']}")
    # Keep overview assembly bounded while preserving the original tile positions.
    tile_pixels = receipt.get("tilePixels", TILE_PIXELS)
    if tile_pixels not in (256, TILE_PIXELS):
        raise ValueError(f"Unexpected minimap tile size for {row['UiMapID']}")
    working_pixels = tile_pixels if len(expected_cells) <= 256 else 64
    canvas = Image.new("RGBA", (width * working_pixels, height * working_pixels),
                       (0, 0, 0, 0) if artwork_layer else (19, 23, 23, 255))
    for x, y, file_id, sha256 in tiles:
        if file_id <= 0 or file_id != minimap_id(x, y):
            raise ValueError(f"Unmatched minimap tile {file_id}")
        data = checked(source / f"{file_id}.blp", sha256)
        with Image.open(io.BytesIO(data)) as tile:
            if tile.format != "BLP" or tile.size != (tile_pixels, tile_pixels):
                raise ValueError(f"Unexpected minimap tile {file_id}")
            pixels = tile.convert("RGBA")
            if artwork_layer:
                pixels = painted_minimap_layer(pixels)
            if working_pixels != tile_pixels:
                pixels = pixels.resize((working_pixels, working_pixels), Image.Resampling.LANCZOS)
            canvas.alpha_composite(pixels, ((x - left) * working_pixels, (y - top) * working_pixels))
    # Fractional crop edges preserve the published world rectangle across the full display frame.
    box = tuple(edge * working_pixels for edge in (west - left, north - top, east - left, south - top))
    if artwork_layer:
        return canvas.resize(FRAME_SIZE, Image.Resampling.LANCZOS, box)
    if fit_native_footprint:
        # This display-only view fits the indexed terrain and leaves the published map frame untouched.
        native_bounds = (max(west, min(tile[0] for tile in tiles)), max(north, min(tile[1] for tile in tiles)),
                         min(east, max(tile[0] for tile in tiles) + 1), min(south, max(tile[1] for tile in tiles) + 1))
        receipt["displayBoundsInTiles"] = native_bounds
        crop = tuple(round((edge - origin) * working_pixels)
                     for edge, origin in zip(native_bounds, (left, top, left, top)))
        fitted = ImageOps.contain(canvas.convert("RGB").crop(crop), FRAME_SIZE, Image.Resampling.LANCZOS)
        image = Image.new("RGB", FRAME_SIZE, (19, 23, 23))
        image.paste(fitted, ((image.width - fitted.width) // 2, (image.height - fitted.height) // 2))
    else:
        image = canvas.convert("RGB").resize(frame_size, Image.Resampling.LANCZOS, box)
    if all(low == high for low, high in image.getextrema()):
        raise ValueError(f"Blank minimap frame for {row['UiMapID']}")
    buffer = io.BytesIO()
    image.save(buffer, "JPEG", quality=92, optimize=True)
    return buffer.getvalue()


def terrain_details(detail_source, checksum, targets, tables, manifest, maps, linked, *,
                    outside_parent_chunks=None, tile_pixels=512):
    hashes = json.loads(checked(detail_source / "source-files.json", checksum))
    detail_sources = [manifest[name + ".csv"] for name in ("Map", "UiMap", "UiMapAssignment", "AreaTable")]

    def read_native(file_id):
        file_hash = hashes[str(file_id)]
        data = checked(detail_source / f"{file_id}.casc", file_hash)
        artwork_files[file_id] = file_hash
        return data

    for target, related_ui in targets:
        artwork_files = {}
        outside = outside_parent_chunks.get(target[0], 0) if outside_parent_chunks else 0
        jpeg, native = terrain_detail(tables, target, read_native, expected_outside_parent=outside, tile_pixels=tile_pixels)
        if related_ui is not None and (int(maps[related_ui]["ParentUiMapID"]) != native["parentMapId"]
                                      or maps[related_ui]["Type"] != "4" or related_ui in linked):
            raise ValueError(f"Unverified relationship to raid overview {related_ui}")
        receipt = native | {"build": BUILD, "mapId": native["parentMapId"], "gameMapId": native["mapId"],
                            "assignmentId": native["parentAssignmentId"], "terrainAreaId": native["areaId"],
                            "relatedUiMapId": related_ui, "positioned": True, "sha256": digest(jpeg),
                            "sourceFiles": artwork_files, "sources": detail_sources}
        print(f"Prepared {native['name']} from {native['areaChunks']} native terrain chunks.")
        yield native["areaId"], receipt, jpeg


COILED_ISLE_TERRAIN_FILES = "58E999DC1964E186FB787EDAF474A7D8E70982E2B1AF4B23645164CB249C8C4C"
COILED_ISLE_TERRAIN_DETAILS = (
    ((16787, 2512, (765, 339, 825, 379), 565), None),  # The Forum
    ((16769, 2512, (841, 302, 859, 314), 44), None),  # Zail'Zar Span
    ((16771, 2512, (891, 352, 912, 366), 158), None),  # The Altar of Wrath
    ((16774, 2512, (855, 324, 894, 350), 337), None),  # Tokka's Landing
    ((16775, 2512, (866, 300, 899, 322), 194), None),  # Ofi's Hut
    ((16776, 2512, (876, 301, 918, 329), 435), None),  # Mlurkkr Mire
    ((16777, 2512, (899, 313, 911, 321), 28), None),  # Cloudlight Beacon
    ((16778, 2512, (892, 315, 925, 337), 248), None),  # Wreck of Paku's Talon
    ((16779, 2512, (883, 289, 913, 309), 344), None),  # Wreck of Torga's Beak
    ((16780, 2512, (859, 332, 943, 388), 872), None),  # The Whispering Marsh
    ((16781, 2512, (890, 336, 917, 354), 215), None),  # The Ring of Glory
    ((16782, 2512, (896, 343, 908, 351), 36), None),  # Defiant Ring
    ((16783, 2512, (856, 351, 892, 375), 398), None),  # Wreck of Gral's Belly
    ((16784, 2512, (854, 365, 902, 397), 749), None),  # Gnarldor Isle
    ((16785, 2512, (829, 343, 871, 371), 330), None),  # Gate of the Eastern Fang
    ((16786, 2512, (790, 350, 823, 372), 169), None),  # Gate of the Western Fang
    ((16788, 2512, (788, 371, 830, 399), 251), None),  # Wreck of Sethraliss's Scale
    ((16789, 2512, (758, 312, 884, 396), 2641), None),  # The Fangs
    ((16790, 2512, (836, 368, 857, 382), 80), None),  # Path of Whispers
    ((16791, 2512, (826, 322, 865, 348), 59), None),  # Gate of the Serpent's Eye
    ((16792, 2512, (828, 324, 858, 344), 195), None),  # Venom Rise
    ((16793, 2512, (818, 287, 860, 315), 360), None),  # Blistering Terrace
    ((16795, 2512, (836, 299, 890, 335), 577), None),  # The Serpent's Tail
    ((16824, 2512, (893, 385, 905, 393), 21), None),  # Tooth of Sargoth
    ((16830, 2512, (852, 331, 864, 339), 21), None),  # Tokka's Folly
    ((16897, 2512, (874, 259, 919, 289), 746), None),  # Diver's Arch
)


LEGACY_EXPLORATION_TERRAIN_FILES = "B445E927167863FF796C5B7C04377577951B858A74569FF04013241EF699901C"
LEGACY_EXPLORATION_TERRAIN_512 = (
    ((1256, 76, (674, 420, 740, 464), 1052), None),  # The Ruined Reaches
    ((3978, 108, (408, 626, 429, 640), 52), None),  # Lower Veil Shil'ak
    ((3976, 108, (399, 619, 426, 637), 56), None),  # Veil Ala'rak
    ((3974, 108, (390, 618, 408, 630), 29), None),  # Veil Harr'ik
    ((3975, 108, (400, 621, 415, 631), 28), None),  # Terokk's Rest
    ((3697, 108, (331, 590, 397, 634), 1093), None),  # The Bone Wastes
)

LEGACY_EXPLORATION_TERRAIN_256 = (
    ((4767, 194, (451, 751, 478, 769), 125), None),  # Bilgewater Port
    ((4771, 194, (458, 761, 470, 769), 32), None),  # Drudgetown
    ((4770, 194, (457, 760, 463, 764), 6), None),  # First Bank of Kezan
    ((4768, 194, (449, 748, 464, 758), 50), None),  # Gallywix's Villa
    ((4766, 194, (471, 762, 483, 770), 36), None),  # Kaja'mine
    ((4822, 194, (463, 757, 472, 763), 12), None),  # Kajaro Field
    ((4773, 194, (457, 753, 469, 761), 22), None),  # Swindle Street
    ((4772, 194, (456, 744, 483, 762), 131), None),  # The Slick
)

def legacy_exploration_terrain_details(source, output):
    names = ("Map", "UiMap", "UiMapAssignment", "AreaTable")
    folder = source / "legacy-exploration-terrain-review"
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        tables = {name: read_table(archive, name, manifest) for name in names}
    ordinary = terrain_details(folder, LEGACY_EXPLORATION_TERRAIN_FILES, LEGACY_EXPLORATION_TERRAIN_512,
                               tables, manifest, {}, set(), outside_parent_chunks={1256: 32})
    kezan = terrain_details(folder, LEGACY_EXPLORATION_TERRAIN_FILES, LEGACY_EXPLORATION_TERRAIN_256,
                            tables, manifest, {}, set(), tile_pixels=256)
    write_overviews(output, *ordinary, *kezan)



def coiled_isle_terrain_details(source, output):
    names = ("Map", "UiMap", "UiMapAssignment", "AreaTable")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        tables = {name: read_table(archive, name, manifest) for name in names}
    details = terrain_details(source / "coiled-isle-terrain-review", COILED_ISLE_TERRAIN_FILES,
                              COILED_ISLE_TERRAIN_DETAILS, tables, manifest, {}, set())
    write_overviews(output, *details)


def maldraxxus_terrain_details(source, output):
    names = ("Map", "UiMap", "UiMapAssignment", "AreaTable")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        tables = {name: read_table(archive, name, manifest) for name in names}
    details = terrain_details(source / "maldraxxus-terrain-details", MALDRAXXUS_TERRAIN_DETAIL_FILES,
                              MALDRAXXUS_TERRAIN_DETAILS, tables, manifest, {}, set())
    write_overviews(output, *details, etheric_vault_overview(source, tables, manifest))


def etheric_vault_overview(source, tables, manifest):
    folder = source / "maldraxxus-terrain-details" / "etheric-vault"
    model_tools = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailModelMinimaps.py")))
    floor_tools = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverNativeModelFloor.py")))
    area, wdt, obj = 11462, 2852007, 2863622
    assignments = {int(row["ID"]): row for row in tables["UiMapAssignment"]}
    assignment = assignments[47601]
    world, = (row for row in tables["Map"] if row["ID"] == "2222")
    if world["WdtFileDataID"] != str(wdt) or (assignment["UiMapID"], assignment["MapID"], assignment["AreaID"]) != (
            "1536", "2222", str(area)):
        raise ValueError("Unexpected Etheric Vault geographic frame")
    wdt_hash = "71988D6406CBFE80DF431CD776B7F997A476ADCAA66F86BEDBF210AD3813499C"
    object_hash = "A31F956BF6E51B32528050C7752D42269CB96D85193AD1368DBBC715C4EC0FA9"
    objects = chunks(checked(folder / f"{obj}.obj", object_hash))
    placement, = (record for block in objects["MODF"] for record in struct.iter_unpack("<II12f4H", block)
                  if record[:2] == (3041321, 26343933))
    if placement[16:] != (3, 1024):
        raise ValueError("Unexpected Etheric Vault model placement")
    verify_indexed_model_placement(folder, wdt, wdt_hash, (33, 25), obj, object_hash, placement)
    reference = "https://warcraft.wiki.gg/wiki/Forgotten_Mementos"
    verify_scenario_model_anchor({"mapId": 1536, "parentReferenceAssignmentId": 47601,
                                  "mapPoints": [(0.2455, 0.3174)]}, placement, assignments, assignment)
    model = {"modelId": 13403, "modelFileId": 3041321,
             "modelHash": "4BFB65D0B793E23E091AC77398C521CB77520FBB4E51250A20B58C23F69FAD66"}
    root = model_tools["checked_root"](folder, model)
    area_source = checked(source / "WMOAreaTable.csv", model_tools["AREAS"])
    names = {int(row["WMOGroupID"]): row["AreaName_lang"]
             for row in csv.DictReader(io.StringIO(area_source.decode("utf-8-sig")))
             if (row["WMOID"], row["NameSetID"], row["AreaTableID"]) == ("13403", "3", "0")}
    if names.pop(-1, None) != "Etheric Vault":
        raise ValueError("Unexpected name for the placed vault model")
    texture_source = checked(source / "WmoMinimapTexture.csv", model_tools["TEXTURES"])
    textures = {}
    for row in csv.DictReader(io.StringIO(texture_source.decode("utf-8-sig"))):
        if row["WMOID"] == "13403":
            textures.setdefault((13403, int(row["GroupNum"])), {})[row["ID"]] = row
    reviewed = json.loads(checked(folder / "etheric-vault-groups-review.json",
                                  "DD40A10E3A7C6AC8ED7AFD389772EF58835792400F72C0A29F367A5FED86553E"))
    if {item["group"]["groupId"] for item in reviewed} != set(names) - {63322}:
        raise ValueError("Unexpected Etheric Vault room inventory")
    panels = []
    for item in reviewed:
        group = item["group"]
        panel, reason = model_tools["checked_group_panel"](folder, root, model["modelId"], group, textures)
        raw, = chunks(checked(folder / f"{group['fileId']}.wmo", group["sha256"]))["MOGP"]
        if reason is not None or not struct.unpack_from("<I", raw, 8)[0] & 0x2000:
            raise ValueError("Unverified Etheric Vault interior group")
        x, y = group["bounds"][:2]
        footprint = floor_tools["silhouette"](raw, panel.size, x, y + panel.height / 2, rendered_faces_only=True)
        painted = floor_tools["opacity"](panel)
        common = ImageChops.logical_and(footprint, painted).histogram()[255]
        if common / footprint.histogram()[255] < .93 or common != painted.histogram()[255]:
            raise ValueError("Etheric Vault texture does not fit the rendered room")
        panels.append((group, panel))
    canvas = room_canvas(panels).rotate(placement[6] - 90, Image.Resampling.BICUBIC, expand=True)
    jpeg = floor_tools["encode_diagram"](canvas)
    receipt = {"mapId": 1536, "gameMapId": 2222, "terrainAreaId": area, "build": BUILD, "positioned": False,
               "wdtFileId": wdt, "wdtSha256": wdt_hash, "assignmentId": 47601, "modelGroupId": 62200,
               "modelPlacementId": placement[1], "objectFileId": obj, "objectSha256": object_hash,
               "sha256": digest(jpeg), "model": model, "placement": placement, "groups": reviewed, "reference": reference,
               "sources": [manifest[name + ".csv"] for name in ("Map", "UiMapAssignment")] +
                          [{"url": f"https://wago.tools/db2/{table}/csv?build={BUILD}", "sha256": model_tools[key]}
                           for table, key in (("WMOAreaTable", "AREAS"), ("WmoMinimapTexture", "TEXTURES"))]}
    return area, receipt, jpeg


@dataclass(frozen=True)
class UnassignedOverview:
    map_id: int
    map_type: str
    world_id: int
    directory: str
    area_id: int
    wdt_id: int
    source_file: str
    source_hash: str
    tiles: int
    area_chunks: int
    parent_id: int | None = None
    parent_assignment: str | None = None


DARKSHORE_OVERVIEW = UnassignedOverview(
    1343, "6", 2131, "DarkshoreOutdoorPhase", 10288, 2393025,
    "darkshore-2131-native-sources.zip", "049562CE41295878633D931B92705ADE3E4058AC0A92CCD9F7E7BE49595F2DF6",
    89, 2613, parent_id=62, parent_assignment="46024")
SOLESA_OVERVIEW = UnassignedOverview(
    1523, "3", 2246, "2246", 10887, 2994815,
    "solesa-2246-native-sources.zip", "8F979A70CA9BA36ACD97D20A528E4468C91D186F5484B54EFC4D879558D711ED",
    1, 256)


def unassigned_overview(source, output, target):
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        names = ("UiMap", "UiMapAssignment", "Map", "UiMapXMapArt", "AreaTable")
        maps, assignments, worlds, links, areas = (read_table(archive, name, manifest) for name in names)
    ui_map, = (row for row in maps if int(row["ID"]) == target.map_id
               and row["System"] == "0" and row["Type"] == target.map_type)
    name = ui_map["Name_lang"]
    world, = (row for row in worlds if int(row["ID"]) == target.world_id and row["MapName_lang"] == name
              and row["Directory"] == target.directory and row["InstanceType"] == "0"
              and int(row["WdtFileDataID"]) == target.wdt_id)
    area, = (row for row in areas if int(row["ID"]) == target.area_id and row["ContinentID"] == world["ID"])
    parent_evidence = {}
    if target.parent_id is not None:
        parent_assignment, = (row for row in assignments if row["ID"] == target.parent_assignment
                              and int(row["UiMapID"]) == target.parent_id and row["AreaID"] == area["ID"]
                              and row["MapID"] == world["ParentMapID"])
        parent_evidence = {"parentReferenceAssignmentId": int(parent_assignment["ID"])}
    elif area["ParentAreaID"] != "0" or area["AreaName_lang"].casefold() != name.casefold():
        raise ValueError(f"Unverified area identity for {name}")
    if any(row["UiMapID"] == ui_map["ID"] for row in assignments + links):
        raise ValueError(f"{name} has its own published viewport or illustration")

    original = checked(source / target.source_file, target.source_hash)
    with zipfile.ZipFile(io.BytesIO(original)) as archive:
        inventory = json.loads(archive.read("manifest.json"))
        if (inventory["build"], inventory["world"], inventory["worldName"], inventory["wdt"]) != (
                BUILD, target.world_id, name, target.wdt_id):
            raise ValueError(f"Unexpected native terrain source for {name}")
        jpeg = render_unassigned_terrain(archive, inventory, target.area_id,
                                         expected_tiles=target.tiles, expected_area_chunks=target.area_chunks)

    receipt = {"mapId": target.parent_id or target.map_id, "relatedUiMapId": target.map_id,
               "gameMapId": target.world_id, "wdtFileId": target.wdt_id, "terrainAreaId": target.area_id,
               "name": name, "positioned": False, "build": BUILD, **parent_evidence, "sha256": digest(jpeg),
               "nativeSourceSha256": target.source_hash, "wdtSha256": inventory["wdtSha256"],
               "tiles": inventory["terrain"], "sources": [manifest[name + ".csv"] for name in names]}
    write_overview(output, target.area_id, receipt, jpeg)
    print(f"Prepared {name} from {len(inventory['terrain'])} exact Mainline tiles.")


def headless_horseman_overview(source, output):
    source_url = "https://worldofwarcraft.blizzard.com/en-us/news/24310656/hallows-end-brings-frights-delights-and-haunting-rewards"
    tables = ("UiMap", "UiMapAssignment", "Map", "AreaTable")
    world_id, wdt_id, area_id = 2645, 5169538, 14872
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        maps, assignments, worlds, areas = (
            {int(row["ID"]): row for row in read_table(archive, name, manifest)} for name in tables)
    world, area = worlds[world_id], areas[area_id]
    if (world["InstanceType"] != "1" or int(world["WdtFileDataID"]) != wdt_id
            or area["ContinentID"] != str(world_id) or area["ParentAreaID"] != "0"
            or any(row["MapID"] == str(world_id) for row in assignments.values())):
        raise ValueError("Unexpected Headless Horseman world identity")
    parents = []
    for map_id, assignment_id, area_row, seasonal_area in ((436, 67361, 6386, 14873), (435, 67366, 6384, 14874)):
        parent, assignment = maps[map_id], assignments[assignment_id]
        if (parent["System"] != "0" or parent["Type"] != "4" or parent["Name_lang"] != area["AreaName_lang"]
                or assignment["UiMapID"] != str(map_id) or assignment["OrderIndex"] != "0"
                or assignment["MapID"] != "1004" or assignment["AreaID"] != str(area_row)
                or areas[seasonal_area]["ParentAreaID"] != str(area_id)
                or areas[seasonal_area]["AreaName_lang"] != areas[area_row]["AreaName_lang"]):
            raise ValueError("Unverified Scarlet Monastery floor")
        parents.append({"mapId": map_id, "parentReferenceAssignmentId": assignment_id})
    queue = checked(source / "LFGDungeons.csv", "34C36B0376F4B638F0AEC37D89966786EB57C9C188B0B534989A4961AB5A70F6")
    entry, = (row for row in csv.DictReader(io.StringIO(queue.decode("utf-8-sig"))) if row["ID"] == "285")
    if (entry["Name_lang"], entry["MapID"], entry["DifficultyID"]) != ("The Headless Horseman", "1004", "19"):
        raise ValueError("Unexpected holiday queue identity")

    native = checked(source / "headless-horseman-2645-native-source.zip",
                     "B4BBDAC133D58FE3A5A7C4FFCA701ABBD8E3D39330B16722A37DE248E4C5EC53")
    crop = (64, 560, 656, 1440)
    with zipfile.ZipFile(io.BytesIO(native)) as archive:
        inventory = json.loads(archive.read("inventory.json"))
        if (inventory["build"], inventory["world"], inventory["wdt"]) != (BUILD, world_id, wdt_id):
            raise ValueError("Unexpected native Headless Horseman terrain")
        jpeg = render_unassigned_terrain(archive, inventory, area_id, expected_tiles=6,
                                         expected_area_chunks=1435, pixel_crop=crop)
    identity = parents[0] | {"gameMapId": world_id, "terrainAreaId": area_id, "wdtFileId": wdt_id,
                             "name": world["MapName_lang"], "displayName": entry["Name_lang"], "build": BUILD,
                             "additionalParents": parents[1:]}
    sources = [manifest[name + ".csv"] for name in tables]
    sources.append({"url": f"https://wago.tools/db2/LFGDungeons/csv?build={BUILD}", "sha256": digest(queue)})
    receipt = identity | {"positioned": False, "sha256": digest(jpeg), "nativeSourceSha256": digest(native),
                          "wdtSha256": inventory["wdtSha256"], "queueId": 285, "crop": crop,
                          "tiles": inventory["terrain"], "sources": sources, "geographySource": source_url}
    write_overviews(output, (area_id, receipt, jpeg), catalogue=("seasonal-catalogue.json", [identity]))
    print("Prepared the Headless Horseman terrain from six exact Mainline tiles.")


def scarlet_halls_story_overview(source, output):
    maps = (432, 2438)
    world_id, wdt_id, area_id = 2857, 6374630, 16170
    names = ("UiMap", "UiMapAssignment", "Map", "AreaTable", "UiMapXMapArt")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        ui, assignments, worlds, areas, links = (read_table(archive, name, manifest) for name in names)
    expected_ui = ("Scarlet Halls", "18", "0", "4")
    if {int(row["ID"]): tuple(row[k] for k in ("Name_lang", "ParentUiMapID", "System", "Type"))
            for row in ui if int(row["ID"]) in maps} != dict.fromkeys(maps, expected_ui):
        raise ValueError("Unexpected Scarlet Halls UI maps")
    if {int(row["UiMapID"]): int(row["UiMapArtID"]) for row in links
            if int(row["UiMapID"]) in maps and row["PhaseID"] == "0"} != dict.fromkeys(maps, 444):
        raise ValueError("Unexpected Scarlet Halls illustrations")
    world = next(row for row in worlds if int(row["ID"]) == world_id)
    area = next(row for row in areas if int(row["ID"]) == area_id)
    if (world["InstanceType"], int(world["WdtFileDataID"]), area["ContinentID"], area["ParentAreaID"],
            area["AreaName_lang"]) != ("0", wdt_id, str(world_id), "0", expected_ui[0]):
        raise ValueError("Unexpected Scarlet Halls story terrain identity")

    fields = ("WMOGroupID", "UiMin_0", "UiMin_1", "UiMax_0", "UiMax_1", *(f"Region_{i}" for i in range(6)))
    guards = ((432, 1001, 805031, 805044, 7068593), (2438, world_id, wdt_id, 6374750, 59944558))
    expected_groups = [32591, 32593, 32595, 32596, 32597, 32598, 32601, 32602, 32603, 32604]
    frame_rows = []
    for map_id, physical, _, _, placement in guards:
        rows = [row for row in assignments if int(row["UiMapID"]) == map_id]
        if (sorted(int(row["WMOGroupID"]) for row in rows) != expected_groups
                or any((int(row["MapID"]), int(row["WMODoodadPlacementID"])) != (physical, placement) for row in rows)):
            raise ValueError("Unexpected Scarlet Halls floor assignments")
        frame_rows.append(sorted(tuple(row[k] for k in fields) for row in rows))
    if frame_rows[0] != frame_rows[1]:
        raise ValueError("Scarlet Halls map versions use different viewports")

    quest_blobs = checked(source / "QuestPOIBlob.csv",
                          "0D52B24FDAE74FC09B19AC303D1FE3143DFE7FAB7AAE8120C783491149951521")
    chapter = {"86842", "86843", "86844"}
    places = [row for row in csv.DictReader(io.StringIO(quest_blobs.decode("utf-8-sig")))
              if row["QuestID"] in chapter and row["MapID"] == str(world_id)]
    if {r["QuestID"] for r in places} != chapter or {r["UiMapID"] for r in places} != {"2438"}:
        raise ValueError("The Scarlet Halls quest records point to a different map")

    original = checked(source / "scarlet-halls-story-2857-native-source.zip",
                       "8E7013D57D0F2F84B2E7B5C1D33CAA2003C9336B931BBD59185D1837EC34B18E")
    crop = (1380, 220, 1700, 800)
    placements = []
    with zipfile.ZipFile(io.BytesIO(original)) as archive:
        inventory = json.loads(archive.read("inventory.json"))
        if (inventory["build"], inventory["world"], inventory["wdt"]) != (BUILD, world_id, wdt_id):
            raise ValueError("Unexpected Scarlet Halls native source")
        for _, _, wdt, obj, placement in guards:
            wdt_bytes = archive.read(f"{wdt}.wdt")
            grid, = chunks(wdt_bytes)["MAID"]
            if struct.unpack_from("<I", grid, (29 * 64 + 30) * 32 + 4) != (obj,):
                raise ValueError("Unexpected Scarlet Halls object tile")
            obj_bytes = archive.read(f"{obj}.obj")
            model, = (item for block in chunks(obj_bytes)["MODF"]
                      for item in struct.iter_unpack("<II12f4H", block) if item[:2] == (579147, placement))
            placements.append({"wdtFileId": wdt, "wdtSha256": digest(wdt_bytes), "objectAdtId": obj,
                               "objectAdtSha256": digest(obj_bytes), "model": model})
        if placements[0]["model"][2:] != placements[1]["model"][2:]:
            raise ValueError("Scarlet Halls map versions use different model transforms")
        jpeg = render_unassigned_terrain(archive, inventory, area_id, expected_tiles=15,
                                         expected_area_chunks=3826, pixel_crop=crop)
    receipt = {"mapId": 2438, "gameMapId": world_id, "terrainAreaId": area_id, "wdtFileId": wdt_id,
               "name": "Arator · The Path of Light · Terrain", "build": BUILD, "positioned": False,
               "sha256": digest(jpeg), "nativeSourceSha256": digest(original), "crop": crop,
               "tiles": inventory["terrain"], "placements": placements, "groups": expected_groups,
               "questPoiBlobIds": [int(row["ID"]) for row in places],
               "sources": [manifest[name + ".csv"] for name in names] + [
                   {"url": f"https://wago.tools/db2/QuestPOIBlob/csv?build={BUILD}", "sha256": digest(quest_blobs)}],
               "geographySource": "https://www.wowhead.com/quest=86843/light-miswielded"}
    write_overview(output, area_id, receipt, jpeg)
    print("Prepared the Scarlet Halls story terrain from 15 exact Mainline tiles.")


PILLAR_TABLES = {
    "QuestPOIBlob": "0D52B24FDAE74FC09B19AC303D1FE3143DFE7FAB7AAE8120C783491149951521",
    "QuestPOIPoint": "A7DAC704E6445BB45ADD8F14BC1A5631F864C552F38991D37D68F2EFB40ADCA6",
    "WMOAreaTable": "0701A426F4A17BD755761B30D3616C533A35268B02DECCB64D2BD596D98E8E93",
    "WmoMinimapTexture": "15807A771AAD984A8D37D3E692A866D33BDADAEF04373003DBB0E62F95E2E1DB",
}


@dataclass(frozen=True)
class PillarPlacement:
    cell: tuple[int, int]
    object_id: int
    object_hash: str
    placement_id: int
    name_set: int


PILLAR_VOSH = PillarPlacement((34, 30), 4920894, "9AED6257D024127D3C857CB52521FE4DC1511124567AB5268D4179861255F263",
                             44247940, 1)
PILLAR_XESH = PillarPlacement((34, 36), 4921644, "04AD1A0757CA23680802F454B0456E9DEAC0F9CA39C801A55E9E7F4FAD8FE886",
                             43938138, 2)


def pillar_rows(source, name):
    return csv.DictReader(io.StringIO(checked(source / f"{name}.csv", PILLAR_TABLES[name]).decode("utf-8-sig")))


def underground_quest_overviews(source, output):
    names = ("UiMap", "UiMapAssignment", "Map", "AreaTable", "UiMapXMapArt")
    world, wdt, continent, alternate, root_area, zone, cave = 2601, 4914790, 2274, 2275, 14665, 2255, 14946
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        ui, assignments, physical, areas, links = (
            {int(row["ID"]): row for row in read_table(archive, name, manifest)} for name in names)
    if (ui[continent]["Name_lang"], ui[alternate]["Name_lang"], ui[alternate]["Type"], ui[alternate]["System"],
            physical[world]["MapName_lang"], physical[world]["WdtFileDataID"], physical[world]["InstanceType"],
            areas[root_area]["ContinentID"], areas[root_area]["ParentAreaID"], areas[root_area]["AreaName_lang"]) != (
            "Khaz Algar", "11.0 - Underground [Deprecated]", "6", "0",
            "Khaz Algar", str(wdt), "0", str(world), "0", "Khaz Algar"):
        raise ValueError("Unexpected underground map identity")
    for assignment_id, map_id, area_id, order in ((67665, continent, 0, 1), (67562, zone, 14752, 0)):
        row = assignments[assignment_id]
        if tuple(int(row[k]) for k in ("UiMapID", "MapID", "AreaID", "OrderIndex")) != (map_id, world, area_id, order):
            raise ValueError("Unexpected Khaz Algar reference frame")
    if any(row["UiMapID"] == str(alternate) for row in (*assignments.values(), *links.values())):
        raise ValueError("The underground map has its own published viewport or illustration")

    quest_blobs = {int(row["ID"]): row for row in pillar_rows(source, "QuestPOIBlob") if row["QuestID"] == "79356"}
    for blob_id, map_id in ((505957, alternate), (505956, zone)):
        if tuple(int(quest_blobs[blob_id][key]) for key in ("UiMapID", "MapID", "ObjectiveID", "ObjectiveIndex")) != (
                map_id, world, 446685, 0):
            raise ValueError("Unexpected underground quest location")
    points = [row for row in pillar_rows(source, "QuestPOIPoint") if row["QuestPOIBlobID"] == "505957"]
    if [int(row["ID"]) for row in points] != list(range(1105517, 1105524)) or quest_blobs[505957]["NumPoints"] != "7":
        raise ValueError("Unexpected underground quest point inventory")
    raw_source = checked(source / "khaz-algar-2601-native-source.zip",
                         "CE0C4534EB458F943A13B60D512636B57E483AF313FCF19155B9DB025CD26B62")
    with zipfile.ZipFile(io.BytesIO(raw_source)) as archive:
        raw_inventory = archive.read("inventory.json")
        raw_wdt = archive.read(f"{wdt}.wdt")
        inventory = json.loads(raw_inventory)
        if (inventory["build"], inventory["world"], inventory["wdt"], inventory["missing"]) != (BUILD, world, wdt, []):
            raise ValueError("Unexpected underground terrain source")
        inventory["terrain"] = [{"x": x, "y": y, "adtId": adt, "tileId": tile, "tileSha256": checksum}
                                for x, y, adt, tile, checksum in inventory["terrain"]]
        terrain = render_unassigned_terrain(archive, inventory, None, expected_tiles=768, expected_area_chunks=0)
    version_id = {"mapId": continent, "relatedUiMapId": alternate, "gameMapId": world,
                  "terrainAreaId": root_area, "wdtFileId": wdt, "build": BUILD, "positioned": False}
    sources = [manifest[name + ".csv"] for name in names] + [
        {"url": f"https://wago.tools/db2/{name}/csv?build={BUILD}", "sha256": checksum}
        for name, checksum in PILLAR_TABLES.items()]
    geography = "https://thewowdb.com/quest/antifungal-firestarter-79356/"
    receipt = version_id | {"name": "Underground · Client terrain", "questPoiBlobId": 505957, "terrainTileCount": 768,
                            "sha256": digest(terrain), "wdtSha256": digest(raw_wdt), "sourceInventorySha256": digest(raw_inventory),
                            "nativeSourceSha256": digest(raw_source), "parentReferenceAssignmentId": 67665,
                            "geographySource": geography, "sources": sources}

    if (areas[cave]["AreaName_lang"], areas[cave]["ContinentID"], areas[cave]["ParentAreaID"]) != (
            "Pillar-nest Vosh", str(world), "14752"):
        raise ValueError("Unexpected Pillar-nest Vosh identity")
    overview, root, group, evidence = pillar_nest_model(source, raw_wdt, points, cave, PILLAR_VOSH)
    lower_locations = ((0.561, 0.180), (0.563, 0.171))
    lower, lower_evidence = pillar_lower_chamber(source, root, group, evidence["placement"], assignments[67562],
                                                 lower_locations)
    panel = pillar_chamber_panels(overview, lower, evidence["placement"])
    lower_sources = [
        "https://worldofwarcraft.blizzard.com/en-us/news/24179881/",
        "https://warcraft.wiki.gg/wiki/Peculiar_Gem",
        "https://warcraft.wiki.gg/wiki/Eye_of_the_Void_%28Azj-Kahet%29",
    ]
    detail = {"mapId": zone, "gameMapId": world, "terrainAreaId": cave, "wdtFileId": wdt, "build": BUILD,
              "positioned": False, "name": "Pillar-nest Vosh · Interior", "modelGroupId": 70335,
              "modelPlacementId": PILLAR_VOSH.placement_id, "sha256": digest(panel), "wdtSha256": digest(raw_wdt),
              "questPoiBlobId": 505957, "geographySource": geography,
              "lowerChamber": {"mapId": zone, "locations": lower_locations, "sources": lower_sources, **lower_evidence},
              "sources": sources, **evidence}
    write_overviews(output, (root_area, receipt, terrain), (cave, detail, panel))
    print("Prepared all 768 Khaz Algar (Underground) terrain tiles and both Pillar-nest Vosh chambers.")


def pillar_nest_model(source, raw_wdt, points, area_id, spec):
    model_id, group_id = 5172615, 70335
    position, obj_id = spec.cell, spec.object_id
    maid, = chunks(raw_wdt)["MAID"]
    if obj_id not in struct.unpack_from("<3I", maid, (position[1] * WDT_GRID + position[0]) * 32)[1:]:
        raise ValueError("Missing pillar-nest object tile")
    obj = checked(source / f"{obj_id}.obj", spec.object_hash)
    placement, = (item for block in chunks(obj)["MODF"] for item in struct.iter_unpack("<II12f4H", block)
                  if item[:2] == (model_id, spec.placement_id))
    if placement[5] != 0 or placement[7] != 0 or placement[-2:] != (spec.name_set, 1024):
        raise ValueError("Unexpected pillar-nest transform")
    name_set, = (row for row in pillar_rows(source, "WMOAreaTable") if row["WMOID"] == "15799"
                 and row["WMOGroupID"] == "70335" and int(row["NameSetID"]) == spec.name_set)
    if int(name_set["AreaTableID"]) != area_id:
        raise ValueError("The placed model has a different named area")
    texture_rows = {row["ID"]: row for row in pillar_rows(source, "WmoMinimapTexture")
                    if row["WMOID"] == "15799" and row["GroupNum"] == "1"}
    model = {"modelFileId": model_id, "modelId": 15799,
             "modelHash": "193E47DF5046563AB750B4FDF4572BE5523973B1407882A9AECF33707D1F65AE"}
    group_hash = "0FA16C4E9A4A08D9A8964B4B80176901580068877BAD732C81E8FC3FBF74601B"
    group, = chunks(checked(source / "5174373.wmo", group_hash))["MOGP"]
    bounds = struct.unpack_from("<6f", group, 12)
    tile_hashes = {
        5406702: "99F1BE1CE5F08B13520021CB1295C5FDF2D0D5CD48026412AD15BE73D5AADA7C",
        5406704: "183796AA2649EA2743A2C51ECA256C5748D9B7280D6957E2A2CC6F6C37E1DA3D",
        5406706: "D306AD10B556A0FC6DC0C22EEDD8653A7E25317E3479EF8E3A9BC60FA60CE750",
        5406708: "D5E1D8922004BCE4F5F607B8CD5B194A3EDE915E2F96255E00809A44781A7349",
    }
    tiles = [{"row": row, "sha256": tile_hashes[int(row["FileDataID"])], "size": [256, 256]}
             for row in texture_rows.values()]
    if {int(row["FileDataID"]) for row in texture_rows.values()} != tile_hashes.keys():
        raise ValueError("Unexpected pillar-nest tile inventory")
    model_source = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailModelMinimaps.py")))
    model_group = {"groupId": group_id, "groupNumber": 1, "fileId": 5174373, "bounds": list(bounds),
                   "sha256": group_hash, "tiles": tiles, "missing": []}
    root = model_source["checked_root"](source, model)
    panel, _ = model_source["checked_group_panel"](source, root, model["modelId"], model_group,
                                                   {(model["modelId"], 1): texture_rows})
    if panel is None or panel.size != (512, 512):
        raise ValueError("Incomplete pillar-nest model view")
    overlap = model_source["model_tile_overlap"](source, model_group, panel)
    if overlap < .98:
        raise ValueError("Pillar-nest tiles do not align with the native cave")
    s, c = math.sin(math.radians(placement[6])), math.cos(math.radians(placement[6]))
    half_world = WDT_GRID / 2 * TILE_YARDS
    for point in points:
        x, y, z = (int(point[axis]) for axis in ("X", "Y", "Z"))
        east, south = half_world - y, half_world - x
        if (math.floor(east / TILE_YARDS), math.floor(south / TILE_YARDS)) != position:
            raise ValueError("Quest point lies outside the cave's native tile")
        dx, dy = east - placement[2], south - placement[4]
        local_x, local_y = s * dx + c * dy, c * dx - s * dy
        pixel_x, pixel_y = int(2 * (local_x - bounds[0])), panel.height - int(2 * (local_y - bounds[1]))
        if (not bounds[2] <= z - placement[3] <= bounds[5] or not 0 <= pixel_x < panel.width
                or not 0 <= pixel_y < panel.height or panel.getpixel((pixel_x, pixel_y))[3] <= 64):
            raise ValueError("The original cave artwork omits a quest point")
    return panel, root, group, {"objectAdtId": obj_id, "objectAdtSha256": digest(obj), "placement": placement,
                                "modelFileId": model_id, "modelSha256": model["modelHash"], "groupFileId": 5174373,
                                "groupSha256": group_hash, "nativeFootprintOverlap": round(overlap, 4), "tiles": tiles,
                                "questPointIds": [int(point["ID"]) for point in points]}


def pillar_nest_xesh_overview(source, output):
    world, wdt, city, area = 2601, 4914790, 2216, 14948
    names = ("UiMap", "UiMapAssignment", "Map", "AreaTable")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        ui, assignments, physical, areas = (
            {int(row["ID"]): row for row in read_table(archive, name, manifest)} for name in names)
    frame = assignments[67404]
    if (ui[city]["Name_lang"], ui[city]["System"], frame["UiMapID"], frame["MapID"], frame["AreaID"],
            frame["OrderIndex"], physical[world]["WdtFileDataID"], areas[area]["AreaName_lang"],
            areas[area]["ContinentID"], areas[area]["ParentAreaID"]) != (
            "City of Threads - Lower", "0", str(city), str(world), "14753", "0", str(wdt),
            "Pillar-nest Xesh", str(world), "14753"):
        raise ValueError("Unexpected Pillar-nest Xesh source frame")
    quests = {506207: "79954", 506267: "79956", 506268: "79956", 506495: "79956", 506518: "79956", 506519: "79956"}
    references = {int(row["ID"]): row for row in pillar_rows(source, "QuestPOIBlob") if int(row["ID"]) in quests}
    if references.keys() != quests.keys() or any(
            (row["UiMapID"], row["MapID"], row["QuestID"], row["NumPoints"]) != (str(city), str(world), quests[key], "1")
            for key, row in references.items()):
        raise ValueError("Unexpected Pillar-nest Xesh quest records")
    points = [row for row in pillar_rows(source, "QuestPOIPoint") if int(row["QuestPOIBlobID"]) in quests]
    if sorted(int(row["QuestPOIBlobID"]) for row in points) != sorted(quests):
        raise ValueError("Incomplete Pillar-nest Xesh quest points")
    raw_wdt = checked(source / f"{wdt}.wdt", "60850E9F868220CFEBE3D9F8783C2FF710151590E8B4448D5FB25BA93E790427")
    overview, root, group, evidence = pillar_nest_model(source, raw_wdt, points, area, PILLAR_XESH)

    addon_url = "https://www.curseforge.com/wow/addons/handynotes-the-war-within/files/9959286"
    addon = checked(source / "HandyNotes_TheWarWithin-v177.zip",
                    "FB490C4A0B9828F8EE801616FBE6647756EA8678AB66BD783A1D2E638F2AE980")
    with zipfile.ZipFile(io.BytesIO(addon)) as archive:
        addon_location = archive.read("HandyNotes_TheWarWithin/zones/azj_kahet.lua")
    book = re.search(rb"cotl\.nodes\[(\d+)\] = NoHarmFromReading\(\{\s+label = '\{achievement:40632\}'", addon_location)
    if book is None or book[1] != b"68195603":
        raise ValueError("Unexpected Pillar-nest Xesh lower chamber reference")
    book_location = (0.6819, 0.5603)
    lower, lower_evidence = pillar_lower_chamber(source, root, group, evidence["placement"], frame, (book_location,))
    result = pillar_chamber_panels(overview, lower, evidence["placement"])
    sources = [manifest[name + ".csv"] for name in names] + [
        {"url": f"https://wago.tools/db2/{name}/csv?build={BUILD}", "sha256": checksum}
        for name, checksum in PILLAR_TABLES.items()]
    sources.append({"url": addon_url, "sha256": digest(addon), "locationTableSha256": digest(addon_location)})
    receipt = {"mapId": city, "gameMapId": world, "terrainAreaId": area, "wdtFileId": wdt, "build": BUILD,
               "positioned": False, "name": "Pillar-nest Xesh · Interior", "modelGroupId": 70335,
               "modelPlacementId": PILLAR_XESH.placement_id, "sha256": digest(result), "wdtSha256": digest(raw_wdt),
               "questPoiBlobIds": list(quests),
               "lowerChamber": {"cityMapId": city, "addonLocation": book_location, **lower_evidence},
               "sources": sources, **evidence}
    write_overview(output, area, receipt, result)
    print("Prepared the original Pillar-nest Xesh cave and its lower chamber.")


def pillar_chamber_panels(overview, lower, placement):
    angle = placement[6] - 90
    image = Image.new("RGB", (1002, 568), (24, 26, 28))
    draw = ImageDraw.Draw(image)
    font = ImageFont.load_default(size=17)
    for center, title, source_view in ((251, "Cave", overview), (751, "Lower chamber", lower)):
        north = source_view.rotate(angle, Image.Resampling.BICUBIC, expand=True)
        fitted = ImageOps.contain(north.crop(north.getbbox()), (448, 480), Image.Resampling.LANCZOS)
        image.paste(fitted, (center - fitted.width // 2, 42 + (480 - fitted.height) // 2), fitted)
        draw.text((center, 15), title, anchor="mt", fill=(232, 223, 204), font=font)
    encoded = io.BytesIO()
    image.save(encoded, "JPEG", quality=94, optimize=True)
    return encoded.getvalue()


def pillar_lower_chamber(source, root, group, placement, frame, locations):
    liquid, = chunks(group[68:])["MLIQ"]
    vx, vy, tx, ty, x, y, z, material = struct.unpack_from("<4I3fH", liquid)
    if (vx, vy, tx, ty, material, len(liquid)) != (12, 12, 11, 11, 3, 1303):
        raise ValueError("Unexpected pillar-nest pool grid")
    heights = [v for v, in struct.iter_unpack("<4xf", liquid[30:30 + vx * vy * 8])]
    if any(height != z for height in heights) or set(liquid[-tx * ty:]) != {64}:
        raise ValueError("Unexpected pillar-nest pool surface")
    step = TILE_YARDS / 128
    south, east, north, west = (float(frame[f"Region_{i}"]) for i in (0, 1, 3, 4))
    half = WDT_GRID / 2 * TILE_YARDS
    radians = math.radians(placement[6])
    c, s = math.cos(radians), math.sin(radians)
    for u, v in locations:
        world_x = north + v * (south - north)
        world_y = west + u * (east - west)
        dx, dy = half - world_y - placement[2], half - world_x - placement[4]
        local_x, local_y = s * dx + c * dy, c * dx - s * dy
        if not (x < local_x < x + tx * step and y < local_y < y + ty * step):
            raise ValueError("The reviewed lower chamber reference is outside the native pool")
    texture_hashes = {
        5245749: "416D10086367AC73AE5F3439F2484F79EBD377B06AECFF0CFE5538A08EBE070B",
        5382840: "B1E577AD4AFCB23D21C9D7F9815F487F688CA331E3EFE2FE79265F6622986D77",
        5382841: "9AE81E36DCE99B1576EB7A7447C3A25DD1807680E8EF10C8ACC13244EA68E29B",
        5222599: "FAE6176725E2B91835CDE6F8EB34639F0C0ED643DF25EA390D7EF0ED6DC6C7A2",
        5222596: "1B30E5BC2FAAA49E599AEF233ECB9C15BE648434164D1FEC5118892DF94A513C",
    }

    def project(x, y):
        return 40 + 5 * (x - 70), 40 + 5 * (15 - y)

    def read_texture(file_id):
        return checked(source / f"{file_id}.blp", texture_hashes[file_id])

    elevation = (-32, -8)
    lower, depth, materials = render_layered_model_floor(root, group, project, (512, 512), read_texture, elevation)
    if not materials or not lower.getbbox():
        raise ValueError("The pillar-nest cutaway did not render")
    x0, y0 = project(x, y + ty * step)
    x1, y1 = project(x + tx * step, y)
    water = Image.new("RGBA", lower.size)
    for row in range(math.ceil(y0), math.floor(y1)):
        for col in range(math.ceil(x0), math.floor(x1)):
            floor = depth[row * lower.width + col]
            if math.isfinite(floor) and floor < z:
                water.putpixel((col, row), (42, 97, 103, 148))
    lower.alpha_composite(water)
    return lower, {"modelElevation": elevation,
                   "liquidOrigin": [x, y, z], "liquidSize": [tx, ty],
                   "materialSha256": {file: texture_hashes[file] for file in sorted(materials)}}


def dracthyr_overview(source, output):
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        names = ("UiMap", "UiMapAssignment", "Map", "AreaTable")
        maps, assignments, worlds, areas = (read_table(archive, name, manifest) for name in names)
    reach, = (row for row in maps if row["ID"] == "2118" and row["Name_lang"] == "The Forbidden Reach")
    creche, = (row for row in maps if row["ID"] == "2373" and row["System"] == "0" and row["Type"] == "4"
               and row["ParentUiMapID"] == reach["ID"])
    world, = (row for row in worlds if row["ID"] == "2785" and row["Directory"] == "2785"
              and row["CosmeticParentMapID"] == "2444" and row["WdtFileDataID"] == "5903065")
    area, = (row for row in areas if row["ID"] == "15509" and row["ContinentID"] == world["ID"]
             and row["AreaName_lang"] == reach["Name_lang"])
    mode, = (row for row in areas if row["ID"] == "15780" and row["ContinentID"] == world["ID"]
             and row["AreaName_lang"] == "Forbidden Reach - (11.0.5 Version) - Dracthyr for All")
    assignment_ids = sorted(int(row["ID"]) for row in assignments if row["UiMapID"] == creche["ID"]
                            and row["MapID"] == world["ID"] and row["WMODoodadPlacementID"] == "50255962")
    if assignment_ids != list(range(68461, 68468)):
        raise ValueError("Unexpected War Creche introductory-world assignments")

    original = checked(source / "candidate-physical-world-2785-native-source.zip",
                       "8A0E61028840EE3537FC56DB47A7C5C1796F57BA25553A5B2A48E170902F78F3")
    area_id = int(area["ID"])
    with zipfile.ZipFile(io.BytesIO(original)) as archive:
        inventory = json.loads(archive.read("inventory.json"))
        if (inventory["build"], inventory["gameMapId"], inventory["areaId"], inventory["wdt"]) != (
                BUILD, int(world["ID"]), area_id, int(world["WdtFileDataID"])):
            raise ValueError("Unexpected Dracthyr introductory terrain source")
        jpeg = render_unassigned_terrain(archive, inventory, area_id, expected_tiles=56, expected_area_chunks=14336)
    receipt = {"mapId": int(reach["ID"]), "gameMapId": inventory["gameMapId"], "wdtFileId": inventory["wdt"],
               "terrainAreaId": area_id, "modeAreaId": int(mode["ID"]), "referenceUiMapId": int(creche["ID"]),
               "referenceAssignmentIds": assignment_ids, "name": "Dracthyr starting area", "positioned": False,
               "build": BUILD, "sha256": digest(jpeg), "nativeSourceSha256": digest(original),
               "wdtSha256": inventory["wdtSha256"], "tiles": inventory["terrain"],
               "sources": [manifest[name + ".csv"] for name in names]}
    write_overview(output, area_id, receipt, jpeg)
    print(f"Prepared the Dracthyr starting area from {len(inventory['terrain'])} exact Mainline tiles.")


@dataclass(frozen=True)
class AssignedVariantTerrain:
    parent_map: int
    assignment: int
    world: int
    wdt: int
    area: int
    art: int
    tiles: int
    area_chunks: int
    label: str
    source_name: str
    source_sha256: str
    world_type: int = 5
    sample_area: int | None = None
    assignment_area: int | None = None
    tile_bounds: tuple[int, int, int, int] | None = None
    variant_type: int = 6


ASSIGNED_VARIANT_TERRAIN = {
    1334: AssignedVariantTerrain(123, 45906, 2118, 2334062, 10176, 128, 24, 1162,
        "Battle for Wintergrasp", "wintergrasp-battleground", "06B0C091DE791CE9DCDDAB9F8BA8E9D69472545699B8DD424EA8F757B15F9693",
        world_type=3),
    1478: AssignedVariantTerrain(588, 46798, 1191, 939189, 8485, 611, 28, 435,
        "Epic Battleground", "ashran-battleground", "66DE7CF07DCED026B6B58E0E577220EB3C9525A7A5219C4BC099BB8DD6E7D6EE",
        world_type=3, sample_area=7444),
    1603: AssignedVariantTerrain(1565, 48064, 2303, 3221063, 12924, 1338, 6, 1109,
        "Battle for Tirna Glayn", "tirna-glayn", "B1C37AAAD0039B8399F81395047CCD4771FFFBB49A34E4C25466DC3CC30BE739"),
    1688: AssignedVariantTerrain(1525, 50730, 2278, 3074621, 13556, 1306, 27, 292,
        "The Master of Lies", "revendreth-finale", "E45DA9AF72CD3BCCBF45A5E343FE9095CE52F2A7CEC5C617CE454961056DF185",
        sample_area=12829, assignment_area=0, tile_bounds=(17, 34, 21, 37)),
    1689: AssignedVariantTerrain(1536, 50731, 2362, 3446043, 13313, 1323, 20, 1440,
        "Assault on the House of Rituals", "maldraxxus-covenant-finale", "E5E01AD9E7E409E7D4A8BD812EA9893A286426D4ABA9267085308C76475AB0FD"),
    2005: AssignedVariantTerrain(1565, 65697, 2464, 3994581, 13619, 1338, 9, 2304,
        "Battle of Ardenweald", "battle-of-ardenweald", "926B208F4AC6BCF86B9AB11114648A28701F0F1B9F1E965C23386D1270F851E2"),
    2605: AssignedVariantTerrain(2393, 69553, 3071, 7725080, 16948, 1932, 16, 575,
        "Aqir Attack", "silvermoon-aqir-attack", "5A0D9E3A4EF54C4D81555FBB4ABE96930DE0E996E44BA70305C3F0B4E17DF6C7",
        variant_type=3),
}


def assigned_variant_overviews(source, output, variant_ids):
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        names = ("UiMap", "UiMapAssignment", "Map", "AreaTable", "UiMapXMapArt")
        maps, assignments, worlds, areas, art = (read_table(archive, name, manifest) for name in names)
    maps = {int(row["ID"]): row for row in maps}
    worlds = {int(row["ID"]): row for row in worlds}
    areas = {int(row["ID"]): row for row in areas}
    by_assignment = {int(row["ID"]): row for row in assignments}
    art_ids = {row["UiMapID"]: row["UiMapArtID"] for row in art if row["PhaseID"] == "0"}
    overviews = []
    for variant_id in variant_ids:
        spec = ASSIGNED_VARIANT_TERRAIN[variant_id]
        standard, variant = maps[spec.parent_map], maps[variant_id]
        world, area, assignment = worlds[spec.world], areas[spec.area], by_assignment[spec.assignment]
        parent, = (row for row in assignments if row["UiMapID"] == standard["ID"] and row["OrderIndex"] == "0")
        assignment_area = str(spec.assignment_area) if spec.assignment_area is not None else area["ID"]
        if (standard["Type"] != "3" or variant["Type"] != str(spec.variant_type)
                or standard["System"] != "0" or variant["System"] != "0"
                or standard["Name_lang"] != variant["Name_lang"] or standard["ParentUiMapID"] != variant["ParentUiMapID"]
                or world["InstanceType"] != str(spec.world_type) or world["CosmeticParentMapID"] != parent["MapID"]
                or world["WdtFileDataID"] != str(spec.wdt) or area["ContinentID"] != world["ID"]
                or area["ParentAreaID"] != "0" or area["AreaName_lang"] != variant["Name_lang"]
                or (assignment["UiMapID"], assignment["MapID"], assignment["AreaID"], assignment["OrderIndex"])
                   != (variant["ID"], world["ID"], assignment_area, "0")
                or art_ids[standard["ID"]] != str(spec.art) or art_ids[variant["ID"]] != str(spec.art)):
            raise ValueError(f"Unexpected map and terrain sources for {spec.label}")

        sample = areas[spec.sample_area or spec.area]
        if spec.sample_area and (sample["ParentAreaID"], sample["ContinentID"]) != (area["ID"], world["ID"]):
            raise ValueError(f"Unexpected terrain area for {spec.label}")
        original = checked(source / f"{spec.source_name}-native-source.zip", spec.source_sha256)
        with zipfile.ZipFile(io.BytesIO(original)) as archive:
            inventory = json.loads(archive.read("inventory.json"))
            if (inventory["build"], inventory["gameMapId"], inventory["areaId"], inventory["wdt"]) != (
                    BUILD, spec.world, spec.area, spec.wdt):
                raise ValueError(f"Unexpected native terrain source for {spec.label}")
            jpeg = render_unassigned_terrain(archive, inventory, int(sample["ID"]),
                                             expected_tiles=spec.tiles, expected_area_chunks=spec.area_chunks,
                                             tile_bounds=spec.tile_bounds)
        receipt = {"mapId": spec.parent_map, "referenceUiMapId": variant_id,
                   "gameMapId": spec.world, "wdtFileId": spec.wdt, "terrainAreaId": spec.area,
                   "referenceAssignmentId": spec.assignment, "name": f"{spec.label} · Terrain",
                   "positioned": False, "build": BUILD, "sha256": digest(jpeg), "nativeSourceSha256": digest(original),
                   "wdtSha256": inventory["wdtSha256"], "tiles": inventory["terrain"],
                   "sources": [manifest[name + ".csv"] for name in names]}
        if spec.sample_area:
            receipt["sampleAreaId"] = spec.sample_area
        if spec.tile_bounds:
            receipt["tileBounds"] = spec.tile_bounds
        overviews.append((spec.area, receipt, jpeg))
        print(f"Prepared {spec.label} terrain from {spec.tiles} exact Mainline tiles.")
    write_overviews(output, *overviews)


def tirisfal_artifact_overviews(source, output):
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        names = ("UiMap", "UiMapAssignment", "Map", "AreaTable")
        maps, assignments, worlds, areas = (read_table(archive, name, manifest) for name in names)
    parent, = (row for row in maps if row["ID"] == "18" and row["Name_lang"] == "Tirisfal Glades")
    native_world, = (row for row in worlds if row["ID"] == "1539" and row["InstanceType"] == "5"
                     and row["Directory"] == "Artifact-AcquisitionArmsHolyShadow" and row["CosmeticParentMapID"] == "0"
                     and row["WdtFileDataID"] == "1281459")
    parent_assignment, = (row for row in assignments if row["ID"] == "39351" and row["UiMapID"] == parent["ID"]
                          and row["MapID"] == native_world["CosmeticParentMapID"] and row["AreaID"] == "85")
    exterior, = (row for row in areas if row["ID"] == "8044" and row["ContinentID"] == native_world["ID"]
                 and row["AreaName_lang"] == parent["Name_lang"])
    tomb, = (row for row in areas if row["ID"] == "7978" and row["ParentAreaID"] == parent_assignment["AreaID"]
             and row["AreaName_lang"] == "Keeper's Rest")
    common = {"mapId": int(parent["ID"]), "gameMapId": int(native_world["ID"]), "wdtFileId": int(native_world["WdtFileDataID"]),
              "build": BUILD, "positioned": False, "parentReferenceAssignmentId": int(parent_assignment["ID"]),
              "sources": [manifest[name + ".csv"] for name in names]}
    terrain = checked(source / "candidate-physical-world-1539-native-source.zip",
                      "B0E72878F3E3771B214EFF6AF543DCD9DD8D615F1107C9CB90CBA7CE23AB940D")
    tile_bounds = 26, 26, 30, 30
    with zipfile.ZipFile(io.BytesIO(terrain)) as archive:
        inventory = json.loads(archive.read("inventory.json"))
        if (inventory["build"], inventory["gameMapId"], inventory["wdt"]) != (BUILD, common["gameMapId"], common["wdtFileId"]):
            raise ValueError("Unexpected artifact scenario terrain source")
        outside = render_unassigned_terrain(archive, inventory, 85, expected_tiles=32, expected_area_chunks=1619,
                                            tile_bounds=tile_bounds)
    exterior_id, tomb_id = int(exterior["ID"]), int(tomb["ID"])
    outside_receipt = common | {"terrainAreaId": exterior_id, "name": "Tyr's Fall · Artifact scenario",
                                "sha256": digest(outside), "nativeSourceSha256": digest(terrain),
                                "wdtSha256": inventory["wdtSha256"], "tileBounds": tile_bounds,
                                "tiles": [tile for tile in inventory["terrain"] if 26 <= tile["x"] < 30 and 26 <= tile["y"] < 30]}
    interior = checked(source / "candidate-tomb-of-tyr-native-interior-source.zip",
                        "D77AB2EDAC46362BFE4420CB84D35603BBD04E772418EB028E3AA7D09FB0213A")
    model_tools = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverCaveArtwork.py")))
    with zipfile.ZipFile(io.BytesIO(interior)) as archive:
        model_source = json.loads(archive.read("inventory.json"))
        if (model_source["build"], model_source["gameMapId"], model_source["wdt"]) != (BUILD, common["gameMapId"], common["wdtFileId"]):
            raise ValueError("Unexpected artifact scenario model source")
        files = {int(Path(name).stem): name for name in model_source["sources"]}

        def read(file_id):
            name = files[file_id]
            data = archive.read(name)
            if digest(data).lower() != model_source["sources"][name]:
                raise ValueError(f"Mismatched artifact scenario model source {file_id}")
            return data

        placement = model_tools["placed_world_model"](native_world, common["wdtFileId"], 1281414, (27, 27), 13652729, 1261548, read)
        root = chunks(read(1261548))
        model_id, = struct.unpack_from("<I", root["MOHD"][0], 32)
        if model_id != 10302 or placement[-2:] != (1, 1024):
            raise ValueError("Unexpected Tomb of Tyr model or placement")
        named_groups = {int(row["WMOGroupID"]) for row in model_source["nameRecords"] if row["AreaTableID"] == tomb["ID"]
                        and row["WMOID"] == str(model_id) and row["NameSetID"] == str(placement[-2]) and int(row["WMOGroupID"]) > 0}
        groups, found, exterior_groups, lod = model_tools["model_groups"](
            root, {"WmoMinimapTexture": model_source["textureRecords"]}, model_id, named_groups, read, interior_only=True)
        if named_groups != set(range(48266, 48271)) or found != named_groups or exterior_groups != [48268]:
            raise ValueError("Unexpected Tomb of Tyr group inventory")
        inside, rendered, coverage = model_tools["INSTANCE_ART"]["render"](
            groups, placement[6], omit_misaligned=True, minimum_coverage=.9)
        if {group["groupId"] for group in rendered} != named_groups - set(exterior_groups):
            raise ValueError("Unexpected Tomb of Tyr texture coverage")
    inside_receipt = common | {"terrainAreaId": tomb_id, "name": "Tomb of Tyr · Interior", "nativePlacement": placement,
                               "objectAdtId": 1281414, "nativeModelId": model_id, "groups": rendered, "coverage": coverage,
                               "exteriorGroupsOmitted": exterior_groups, "omittedLodLevels": lod, "sha256": digest(inside),
                               "nativeSourceSha256": digest(interior), "nativeSources": model_source["sources"]}
    write_overviews(output, (exterior_id, outside_receipt, outside), (tomb_id, inside_receipt, inside))
    print("Prepared the exterior and interior of the Tirisfal artifact scenario from exact Mainline artwork.")


def arena_overviews(source, output):
    review = json.loads(checked(source / "arena-geography-and-native-art-reviewed.json",
                                "72422EAC72CBC02F09209DCC98BF630A9947BF971B84367F8DB29EC4B536FD29"))
    if review["sourceBuild"] != BUILD:
        raise ValueError("Unexpected arena review build")
    names = ("UiMap", "UiMapAssignment", "Map", "AreaTable")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        maps, assignments, worlds, areas = (
            {int(row["ID"]): row for row in read_table(archive, name, manifest)} for name in names)
    assigned_worlds = {int(row["MapID"]) for row in assignments.values()}
    queue_tables = {}
    for table in ("BattlemasterList", "BattlemasterListXMap"):
        url = f"https://wago.tools/db2/{table}/csv?build={BUILD}"
        raw = checked(source / (table + ".csv"), review["sources"][url])
        queue_tables[table] = list(csv.DictReader(io.StringIO(raw.decode("utf-8-sig"))))
    active_queues = {row["ID"]: row["Name_lang"] for row in queue_tables["BattlemasterList"]
                     if row["InstanceType"] == "4" and int(row["MaxLevel"]) > 0}
    queue_links = {int(row["ID"]): row for row in queue_tables["BattlemasterListXMap"]
                   if row["BattlemasterListID"] in active_queues}
    if {int(row["MapID"]) for row in queue_links.values()} != {entry["worldId"] for entry in review["venues"]}:
        raise ValueError("Unexpected active arena inventory")
    replay_bounds = source / "WowArenaLogs-zoneMetadata.ts"
    replay_source = checked(replay_bounds, "5570011DAD011AA3AE31861F2E43D54FC39B551882A980C1056C776FD81CC863")
    cage_source = checked(source / "cage-of-carnage-native-placements.zip",
                          "5939881CC157C66B1921AD178CB6DBA96B4241CAC88B9C0063F17E481ECF6445")
    references = [manifest[name + ".csv"] for name in names]
    references.extend({"url": url, "sha256": checksum} for url, checksum in review["sources"].items())
    catalogue, overviews = [], []
    for venue in review["venues"]:
        world_id, area_id, parent_id, parent_assignment, wdt = (
            venue[key] for key in ("worldId", "areaId", "parentUiMap", "parentReferenceAssignment", "wdt"))
        name = venue["venue"]
        world, area, parent, relation = worlds[world_id], areas[area_id], maps[parent_id], assignments[parent_assignment]
        named_queues = {link["ID"] for link in queue_links.values() if int(link["MapID"]) == world_id
                        and active_queues[link["BattlemasterListID"]] == name}
        if (world_id in assigned_worlds or world["InstanceType"] != "4" or world["MapName_lang"] != name
                or int(world["WdtFileDataID"]) != wdt or int(area["ContinentID"]) != world_id or area["ParentAreaID"] != "0"
                or parent["System"] != "0" or parent["Name_lang"] != venue["parentMapName"]
                or int(relation["UiMapID"]) != parent_id or relation["OrderIndex"] != "0"
                or int(relation["MapID"]) != venue["parentPhysicalWorld"] or int(relation["AreaID"]) != venue["parentArea"]
                or named_queues != set(venue["queueLinks"])):
            raise ValueError(f"Unexpected arena or geographic map identity for {name}")
        native = checked(source / f"arena-world-{world_id}-native-source.zip", venue["nativeSourceSha256"])
        with zipfile.ZipFile(io.BytesIO(native)) as archive:
            inventory = json.loads(archive.read("inventory.json"))
            jpeg, tiles = render_arena_overview(archive, inventory, venue)
        bounds_source = ({"kind": "Native arena model placement", "sha256": digest(cage_source)}
                         if world_id == 2759 else {"url": review["playBoundsSource"], "sha256": digest(replay_source)})
        if world_id == 2759:
            with zipfile.ZipFile(io.BytesIO(cage_source)) as archive:
                model = json.loads(archive.read("inventory.json"))
                if (model["sourceBuild"], model["world"], model["wdt"], model["gameBounds"]) != (BUILD, world_id, wdt, venue["playBounds"]):
                    raise ValueError("Mismatched Cage of Carnage venue bounds")
        identity = {"gameMapId": world_id, "terrainAreaId": area_id, "mapId": parent_id, "wdtFileId": wdt,
                    "parentReferenceAssignmentId": parent_assignment, "name": name, "build": BUILD}
        catalogue.append(identity)
        receipt = identity | {"positioned": False, "sha256": digest(jpeg), "nativeSourceSha256": digest(native),
                              "wdtSha256": inventory["wdtSha256"], "playBounds": venue["playBounds"], "padding": venue["pad"],
                              "boundsSource": bounds_source, "geographySource": (review["cageOfCarnageGeographySource"]
                              if world_id == 2759 else review["geographySource"]), "tiles": tiles, "sources": references}
        overviews.append((area_id, receipt, jpeg))
    write_overviews(output, *overviews, catalogue=("arena-catalogue.json", catalogue))
    print(f"Prepared {len(catalogue)} Retail arena artwork previews.")


def render_arena_overview(archive, inventory, venue):
    world_id, wdt, area = (venue[key] for key in ("worldId", "wdt", "areaId"))
    x0, y0, x1, y1 = venue["playBounds"]
    pad = venue["pad"]
    bounds = tuple(32 - value / TILE_YARDS for value in (y1 + pad, x1 + pad, y0 - pad, x0 - pad))
    frame, used = crop_native_overview(archive, inventory, world_id, wdt, bounds, center_area=area)
    if [tile["tileId"] for tile in used] != venue["nativeTiles"]:
        raise ValueError(f"Wrong native arena tiles for {world_id}")
    frame = frame.resize(tuple(v * 3 for v in frame.size), Image.Resampling.LANCZOS)
    buffer = io.BytesIO()
    frame.save(buffer, "JPEG", quality=94, optimize=True)
    if frame.size != tuple(venue["jpgSize"]) or digest(buffer.getbuffer()) != venue["jpgSha256"].upper():
        raise ValueError(f"Unexpected arena preview for {world_id}")
    if max(frame.size) > 1002:
        frame.thumbnail((1002, 1002), Image.Resampling.LANCZOS)
        buffer = io.BytesIO()
        frame.save(buffer, "JPEG", quality=94, optimize=True)
    return buffer.getvalue(), used


def crop_native_overview(archive, inventory, world_id, wdt, bounds, *, center_area=None, tile_limit=16,
                         empty_color=None):
    if (inventory["build"], inventory["gameMapId"], inventory["wdt"]) != (BUILD, world_id, wdt):
        raise ValueError(f"Unexpected native overview source for {world_id}")

    def read(file_id, extension, checksum):
        data = archive.read(f"{file_id}.{extension}")
        if digest(data) != checksum.upper():
            raise ValueError(f"Mismatched overview source {file_id}")
        return data

    grid, = chunks(read(wdt, "wdt", inventory["wdtSha256"]))["MAID"]
    tiles = {(tile["x"], tile["y"]): tile for tile in inventory["terrain"]}
    index = {(i % WDT_GRID, i // WDT_GRID): (values[0], values[7])
             for i, values in enumerate(struct.iter_unpack("<8I", grid)) if values[7]}
    if (len(grid) != WDT_GRID ** 2 * 32 or len(tiles) != len(inventory["terrain"]) or
            index != {cell: (tile["adtId"], tile["tileId"]) for cell, tile in tiles.items()}):
        raise ValueError(f"Incomplete overview tile inventory for {world_id}")
    west, north, east, south = bounds
    left, top, right, bottom = math.floor(west), math.floor(north), math.ceil(east), math.ceil(south)
    if not (0 <= left < right <= WDT_GRID and 0 <= top < bottom <= WDT_GRID and (right - left) * (bottom - top) <= tile_limit):
        raise ValueError(f"Invalid overview crop for {world_id}")
    if center_area is not None:
        center_x, center_y = (west + east) / 2, (north + south) / 2
        center = tiles[math.floor(center_x), math.floor(center_y)]
        center_chunk = int(center_x % 1 * 16), int(center_y % 1 * 16), center_area
        if center_chunk not in terrain_areas(center["adtId"], lambda adt: read(adt, "adt", center["adtSha256"])):
            raise ValueError(f"Unexpected overview center area for {world_id}")
    canvas = Image.new("RGBA" if empty_color else "RGB", ((right - left) * TILE_PIXELS, (bottom - top) * TILE_PIXELS))
    used = []
    for y in range(top, bottom):
        for x in range(left, right):
            tile = tiles[x, y]
            with Image.open(io.BytesIO(read(tile["tileId"], "blp", tile["tileSha256"]))) as picture:
                if picture.format != "BLP" or picture.size not in {(256, 256), (512, 512)}:
                    raise ValueError(f"Unexpected overview minimap tile format for {world_id}")
                picture = picture.convert("RGB")
                if empty_color:
                    empty = Image.new("RGB", picture.size, empty_color)
                    red, green, blue = ImageChops.difference(picture, empty).split()
                    difference = ImageChops.lighter(ImageChops.lighter(red, green), blue)
                    picture.putalpha(difference.point(lambda channel: 255 if channel > 2 else 0))
                canvas.paste(picture.resize((TILE_PIXELS, TILE_PIXELS), Image.Resampling.LANCZOS),
                             ((x - left) * TILE_PIXELS, (y - top) * TILE_PIXELS))
            used.append(tile)
    crop = tuple(round(v * TILE_PIXELS) for v in (west - left, north - top, east - left, south - top))
    return canvas.crop(crop), used


def scenario_overviews(source, output):
    reviewed = {}
    for filename, checksum in (
        ("scenario-native-play-areas.json", "DC3906F7E659297302542467447BA238DF5BD1920F035CDA080994F9BE25EAB1"),
        ("additional-scenario-native-play-areas.json", "E05F0BEB2B6A5B29F3A0030B6EC89FE3BE6B7C40DBBF5DDDD3FE607CD856620A"),
    ):
        reviewed.update({row["worldId"]: row for row in json.loads(checked(source / filename, checksum))})
    tables = ("UiMap", "UiMapAssignment", "Map", "AreaTable")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        maps, assignments, worlds, areas = (
            {int(row["ID"]): row for row in read_table(archive, name, manifest)} for name in tables)
    assigned_worlds = {int(row["MapID"]) for row in assignments.values()}
    queue = checked(source / "LFGDungeons.csv", "34C36B0376F4B638F0AEC37D89966786EB57C9C188B0B534989A4961AB5A70F6")
    scenarios = {int(row["ID"]): row for row in csv.DictReader(io.StringIO(queue.decode("utf-8-sig")))}
    sources = [manifest[name + ".csv"] for name in tables]
    sources.append({"url": f"https://wago.tools/db2/LFGDungeons/csv?build={BUILD}", "sha256": digest(queue)})
    catalogue, overviews = [], []
    for world_id, queue_id, scenario_id, label, parent_assignments, source_url in (
        (2710, 2532, 2392, "Awakening the Machine", (67401,), "https://www.method.gg/guides/awakening-the-machine-world-event-overview"),
        (2713, 2531, 2388, "Escape the Burrows!", (67404,), "https://www.wowhead.com/zone=15134/the-burrows"),
        (3081, 3241, 3399, "Cursed Keepsake", (68214, 68215), "https://www.wowhead.com/npc=262726/cursed-keepsake"),
    ):
        reviewed_art = reviewed[world_id]
        world, area_id, wdt = worlds[world_id], reviewed_art["areaId"], reviewed_art["wdt"]
        area, scenario = areas[area_id], scenarios[queue_id]
        if (reviewed_art["build"] != BUILD or world_id in assigned_worlds or world["InstanceType"] != "5"
                or int(world["WdtFileDataID"]) != wdt or int(area["ContinentID"]) != world_id or area["ParentAreaID"] != "0"
                or int(scenario["MapID"]) != world_id or int(scenario["ScenarioID"]) != scenario_id):
            raise ValueError(f"Unexpected scenario identity for {label}")
        parents = []
        for assignment_id in parent_assignments:
            assignment = assignments[assignment_id]
            parent = maps[int(assignment["UiMapID"])]
            if parent["System"] != "0" or assignment["OrderIndex"] != "0":
                raise ValueError(f"Unexpected geographic map for {label}")
            parents.append({"mapId": int(parent["ID"]), "parentReferenceAssignmentId": assignment_id})
        expected_parents = reviewed_art.get("parentUiMaps", reviewed_art.get("suggestedParentUiMaps"))
        if [parent["mapId"] for parent in parents] != expected_parents:
            raise ValueError(f"Unexpected reviewed geographic maps for {label}")

        native = checked(source / f"scenario-{world_id}-native-source.zip", reviewed_art["sourceSha256"])
        with zipfile.ZipFile(io.BytesIO(native)) as archive:
            inventory = json.loads(archive.read("inventory.json"))
            frame, used = crop_native_overview(archive, inventory, world_id, wdt, reviewed_art["bounds"])
        scale = 1002 / max(frame.size)
        frame = frame.resize(tuple(round(value * scale) for value in frame.size), Image.Resampling.LANCZOS)
        buffer = io.BytesIO()
        frame.save(buffer, "JPEG", quality=94, optimize=True)
        if ([tile["tileId"] for tile in used] != reviewed_art["tiles"] or frame.size != tuple(reviewed_art["pixelSize"])
                or digest(buffer.getbuffer()) != reviewed_art["sha256"].upper()):
            raise ValueError(f"Mismatched scenario illustration for {label}")
        identity = parents[0] | {"gameMapId": world_id, "terrainAreaId": area_id, "wdtFileId": wdt,
                                 "name": world["MapName_lang"], "displayName": label, "build": BUILD}
        if len(parents) > 1:
            identity["additionalParents"] = parents[1:]
        catalogue.append(identity)
        receipt = identity | {"positioned": False, "sha256": digest(buffer.getbuffer()), "nativeSourceSha256": digest(native),
                              "wdtSha256": inventory["wdtSha256"], "scenarioId": scenario_id, "queueId": queue_id,
                              "bounds": reviewed_art["bounds"], "nativeGeometry": reviewed_art["nativeGeometry"],
                              "tiles": used, "sources": sources, "geographySource": source_url}
        overviews.append((area_id, receipt, buffer.getvalue()))
    write_overviews(output, *overviews, catalogue=("scenario-catalogue.json", catalogue))
    print(f"Prepared {len(catalogue)} Retail scenario artwork previews.")



def verify_scenario_placement(archive, inventory, placement):
    expected = tuple(placement)
    matches = set()
    for tile in inventory["terrain"]:
        objects = chunks(archive.read(f"{tile['objectAdtId']}.obj")).get("MODF", [])
        for block in objects:
            for candidate in struct.iter_unpack("<II12f4H", block):
                if candidate[:2] == expected[:2]:
                    matches.add(candidate)
    if matches != {expected} or not expected[14] & 8:
        raise ValueError(f"Unexpected native scenario placement {expected[1]}")


def verify_scenario_reference_placement(folder, reference, assignment, world, model_file):
    placement = tuple(reference["placement"])
    if (int(world["WdtFileDataID"]) != reference["wdt"] or int(assignment["WMODoodadPlacementID"]) != placement[1]
            or model_file != placement[0] or not placement[14] & 8):
        raise ValueError("Unexpected model placement for the reference floor")
    verify_indexed_model_placement(folder, reference["wdt"], reference["wdtSha256"], reference["cell"],
                                   reference["objectAdtId"], reference["objectAdtSha256"], placement)
    return placement


def verify_indexed_model_placement(folder, wdt, wdt_hash, cell, obj, object_hash, placement):
    x, y = cell
    grid, = chunks(checked(folder / f"{wdt}.wdt", wdt_hash))["MAID"]
    if (len(grid) != WDT_GRID ** 2 * 32 or not (0 <= x < WDT_GRID and 0 <= y < WDT_GRID)
            or obj not in struct.unpack_from("<3I", grid, (y * WDT_GRID + x) * 32)[1:]):
        raise ValueError("Missing the indexed model object tile")
    raw = checked(folder / f"{obj}.obj", object_hash)
    found = [row for block in chunks(raw)["MODF"] for row in struct.iter_unpack("<II12f4H", block)
             if row[:2] == placement[:2]]
    if found != [placement]:
        raise ValueError("The indexed model uses a different transform")


def verify_scenario_reference_floor(folder, reference, assignment, world, scenario_placement, groups):
    placement = verify_scenario_reference_placement(folder, reference, assignment, world, scenario_placement[0])
    if (int(assignment["WMOGroupID"]) not in groups or tuple(scenario_placement[2:16]) != placement[2:16]
            or scenario_placement[17] != placement[17]):
        raise ValueError("Unexpected shared model transform for the reference floor")


def scenario_room_overview(folder, room, assignments):
    review = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailModelMinimaps.py")))
    reference = assignments[room["referenceGroupAssignment"]]
    parent = assignments[room["parentAssignment"]]
    placement = room["placement"]
    model, group = room["model"], room["group"]
    if (room["build"] != BUILD or model["modelFileId"] != placement[0]
            or any(reference[field] != parent[field] for field in ("UiMapID", "MapID", "WMODoodadPlacementID"))
            or int(reference["WMOGroupID"]) != group["groupId"]):
        raise ValueError("Unexpected scenario room identity")
    area_table = checked(folder / "WMOAreaTable.csv", review["AREAS"])
    room_key = model["modelId"], placement[16], group["groupId"], room["area"]
    area_keys = ("WMOID", "NameSetID", "WMOGroupID", "AreaTableID")
    if not any(tuple(int(row[key]) for key in area_keys) == room_key
               for row in csv.DictReader(io.StringIO(area_table.decode("utf-8-sig")))):
        raise ValueError("Unexpected named room for the scenario placement")
    texture_table = checked(folder / "WmoMinimapTexture.csv", review["TEXTURES"])
    key = model["modelId"], group["groupNumber"]
    tiles = {row["ID"]: row for row in csv.DictReader(io.StringIO(texture_table.decode("utf-8-sig")))
             if (int(row["WMOID"]), int(row["GroupNum"])) == key}
    root = review["checked_root"](folder, model)
    panel, reason = review["checked_group_panel"](folder, root, model["modelId"], group, {key: tiles})
    if panel is None or round(review["model_tile_overlap"](folder, group, panel), 4) != room["footprintOverlap"]:
        raise ValueError(f"Unverified scenario room artwork: {reason or 'footprint mismatch'}")
    crop = panel.crop(panel.getbbox())
    art = Image.new("RGBA", crop.size, (24, 26, 28, 255))
    art.alpha_composite(crop)
    receipt = {"model": model, "groupId": group["groupId"], "groupFileId": group["fileId"],
               "groupSha256": group["sha256"], "footprintOverlap": room["footprintOverlap"],
               "parentGroupAssignmentId": room["referenceGroupAssignment"],
               "encounterReference": room["encounterReference"]}
    evidence = [{"url": f"https://wago.tools/db2/{table}/csv?build={BUILD}", "sha256": review[checksum]}
                for table, checksum in (("WMOAreaTable", "AREAS"), ("WmoMinimapTexture", "TEXTURES"))]
    return art.convert("RGB"), group["tiles"], receipt, evidence


def verify_scenario_model_anchor(anchor, placement, assignments, parent_assignment):
    assignment = assignments[anchor["parentReferenceAssignmentId"]]
    if (int(assignment["UiMapID"]) != anchor["mapId"] or assignment["OrderIndex"] != "0"
            or assignment["WMODoodadPlacementID"] != "0"
            or any(not math.isclose(float(assignment[f"Region_{index}"]),
                                    float(parent_assignment[f"Region_{index}"]), abs_tol=.01)
                   for index in (0, 1, 3, 4))):
        raise ValueError("Unexpected scenario interior reference frame")
    south, east, north, west = (float(assignment[f"Region_{index}"]) for index in (0, 1, 3, 4))
    origin = WDT_GRID / 2 * TILE_YARDS
    for u, v in anchor["mapPoints"]:
        x = origin - (west - u * (west - east))
        z = origin - (north - v * (north - south))
        if not (placement[8] <= x <= placement[11] and placement[10] <= z <= placement[13]):
            raise ValueError("Published objective falls outside the scenario interior placement")


def scenario_material_panel(folder, root, group, material):
    refs = [(number, side) for portal, number, side, _ in struct.iter_unpack("<HHhH", root["MOPR"][0])
            if portal == material["portal"]]
    side = material.get("portalSide", 1)
    if sorted(refs) != sorted([(group["groupNumber"], side), (material["neighborGroupNumber"], -side)]):
        raise ValueError("Unexpected portal between the scenario room and its painted neighbor")
    raw, = chunks(checked(folder / f"{group['fileId']}.wmo", group["sha256"]))["MOGP"]
    west, south, _, east, north, _ = group["bounds"]
    width, height = math.ceil(2 * (east - west)), math.ceil(2 * (north - south))
    if not (0 < width <= 512 and 0 < height <= 512):
        raise ValueError("Oversized scenario material panel")
    hashes = material["textures"]

    def project(x, y):
        return 2 * (x - west), height - 2 * (y - south)

    def read_texture(file_id):
        return checked(folder / f"{file_id}.blp", hashes[file_id])

    panel, used = render_opaque_model_floor(root, [raw], project, (width, height), read_texture)
    if used != hashes.keys():
        raise ValueError("Unverified scenario material inventory")
    tools = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverNativeModelFloor.py")))
    footprint = tools["silhouette"](raw, panel.size, west, south + height / 2, rendered_faces_only=True)
    opaque = tools["opacity"](panel)
    common = ImageChops.logical_and(footprint, opaque).histogram()[255]
    coverage = common / max(1, footprint.histogram()[255])
    precision = common / max(1, opaque.histogram()[255])
    measured = round(coverage, 4), round(precision, 4)
    if precision < .99 or (measured != (material["footprintCoverage"], material["texturePrecision"])
                           if "footprintCoverage" in material else coverage < .98):
        raise ValueError("Scenario materials do not cover the verified room geometry")
    return panel, {"portal": material["portal"], "neighborGroupId": material["neighborGroupId"],
                   "materialSha256": hashes, "footprintCoverage": measured[0], "texturePrecision": measured[1]}


def scenario_interior_overview(folder, interior, assignments, parent_assignment):
    review = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailModelMinimaps.py")))
    model = interior["model"]
    model_id = model["modelId"]
    if interior["build"] != BUILD or interior["placement"][0] != model["modelFileId"]:
        raise ValueError("Unexpected scenario interior identity")
    root = review["checked_root"](folder, model)
    anchor = interior.get("mapAnchor")
    if anchor:
        verify_scenario_model_anchor(anchor, interior["placement"], assignments, parent_assignment)
    expected_names = {name for room in interior["rooms"] for name in room["areas"]}
    model_area = 0 if anchor else interior["area"]
    area_table = checked(folder / "WMOAreaTable.csv", review["AREAS"])
    room_names = {int(row["WMOGroupID"]): row["AreaName_lang"]
                  for row in csv.DictReader(io.StringIO(area_table.decode("utf-8-sig")))
                  if (int(row["WMOID"]), int(row["NameSetID"]), int(row["AreaTableID"])) ==
                  (model_id, interior["placement"][16], model_area) and int(row["WMOGroupID"]) >= 0
                  and (anchor or row["AreaName_lang"] in expected_names)}
    reviewed = json.loads(checked(folder / interior.get("groupsFile", "sewer-texture-review.json"),
                                  interior["groupsSha256"]))
    expected_groups = {item["group"]["groupId"]: "" if anchor else item["name"] for item in reviewed}
    if room_names != expected_groups:
        raise ValueError("Unexpected scenario interior group inventory")
    texture_table = checked(folder / "WmoMinimapTexture.csv", review["TEXTURES"])
    textures = {}
    for row in csv.DictReader(io.StringIO(texture_table.decode("utf-8-sig"))):
        if int(row["WMOID"]) == model_id:
            textures.setdefault((model_id, int(row["GroupNum"])), {})[row["ID"]] = row

    overview = interior.get("localOverview", False)
    minimum_local_coverage = interior.get("minimumLocalCoverage", .79)
    if not .7 <= minimum_local_coverage <= 1:
        raise ValueError("Invalid reviewed interior coverage threshold")
    panels = {}
    tiles = []
    material_panels = {}
    for item in reviewed:
        group = item["group"]
        panel, reason = review["checked_group_panel"](folder, root, model_id, group, textures)
        overlap = precision = coverage = 0
        if panel is not None:
            if item.get("renderedFacesOnly"):
                art_tools = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverNativeModelFloor.py")))
                group_raw, = chunks(checked(folder / f"{group['fileId']}.wmo", group["sha256"]))["MOGP"]
                x, y = group["bounds"][:2]
                footprint = art_tools["silhouette"](group_raw, panel.size, x, y + panel.height / 2,
                                                     rendered_faces_only=True)
                actual = art_tools["opacity"](panel)
                union = ImageChops.logical_or(footprint, actual).histogram()[255]
                common = ImageChops.logical_and(footprint, actual).histogram()[255]
                overlap = round(common / union, 4) if union else 0
                precision = round(common / max(1, actual.histogram()[255]), 4)
                coverage = round(common / max(1, footprint.histogram()[255]), 4)
            else:
                overlap = round(review["model_tile_overlap"](folder, group, panel), 4)
        if (reason, overlap) != (item["reason"], item["overlap"]):
            raise ValueError(f"Unexpected scenario interior art for group {group['groupId']}")
        if overview and (precision, coverage) != (item["precision"], item["coverage"]):
            raise ValueError(f"Unexpected scenario texture alignment for group {group['groupId']}")
        # A local overview can show a tile which lies inside the room but paints less of its footprint.
        localized_tile = overview and precision >= .98 and coverage >= minimum_local_coverage
        if panel is not None and (overlap >= .9 or localized_tile):
            panels.setdefault(item["name"], []).append((group, panel))
            tiles.extend(group["tiles"])
        elif material := interior.get("materialCutaways", {}).get(group["groupId"]):
            if reason != "Missing tile data" or group["tiles"]:
                raise ValueError("A published scenario tile must take precedence over a material cutaway")
            panel, material_panels[group["groupId"]] = scenario_material_panel(folder, root, group, material)
            panels.setdefault(item["name"], []).append((group, panel))

    for group_id, cutaway in material_panels.items():
        name = room_names[group_id]
        if cutaway["neighborGroupId"] not in {group["groupId"] for group, _ in panels[name]}:
            raise ValueError("The reviewed scenario room does not join the published section")

    sections = [(room["title"], [entry for name in room["areas"] for entry in panels.get(name, [])])
                for room in interior["rooms"]]
    if overview:
        (_, groups), = sections
        canvas = room_canvas(groups)
        art = canvas.crop(canvas.getbbox())
        canvas = ImageOps.contain(art, (930, 618), Image.Resampling.LANCZOS)
        picture = Image.new("RGB", (1002, 668), (24, 26, 28))
        picture.paste(canvas, ((1002 - canvas.width) // 2, (668 - canvas.height) // 2), canvas)
    elif len(sections) == 1 and len(sections[0][1]) == 1:
        _, panel = sections[0][1][0]
        art = panel.crop(panel.getbbox())
        picture = Image.new("RGB", art.size, (24, 26, 28))
        picture.paste(art, (0, 0), art)
    else:
        picture = render_sections(sections)
    if crop := interior.get("crop"):
        left, top, right, bottom = crop
        if not (0 <= left < right <= picture.width and 0 <= top < bottom <= picture.height):
            raise ValueError("Unexpected scenario interior preview crop")
        picture = picture.crop(crop)
    evidence = [{"url": f"https://wago.tools/db2/{table}/csv?build={BUILD}", "sha256": review[key]}
                for table, key in (("WMOAreaTable", "AREAS"), ("WmoMinimapTexture", "TEXTURES"))]
    receipt = {"model": model, "sections": interior["rooms"], "sectionReference": interior["sectionReference"],
               "groups": [{"groupId": item["group"]["groupId"], "sha256": item["group"]["sha256"],
                           "footprintOverlap": item["overlap"],
                           "unavailable": None if item["group"]["groupId"] in material_panels else item["reason"],
                           **({"nativeMaterials": material_panels[item["group"]["groupId"]]}
                              if item["group"]["groupId"] in material_panels else {}),
                           **({"coverageGeometry": "MOPY rendered faces"} if item.get("renderedFacesOnly") else {}),
                           **({"texturePrecision": item["precision"], "footprintCoverage": item["coverage"]}
                              if overview else {})}
                          for item in reviewed]}
    if anchor:
        receipt["mapAnchor"] = anchor
    if existing_map := interior.get("existingMap"):
        binding = assignments[existing_map["parentReferenceAssignmentId"]]
        matching_groups = {int(row["WMOGroupID"]) for row in assignments.values()
                           if row["UiMapID"] == binding["UiMapID"] and row["MapID"] == parent_assignment["MapID"]
                           and int(row["WMODoodadPlacementID"]) == interior["placement"][1]}
        if (int(binding["UiMapID"]) != existing_map["mapId"] or binding["OrderIndex"] != "0"
                or int(binding["WMOGroupID"]) not in matching_groups
                or matching_groups != set(existing_map["groupIds"]) or not matching_groups <= expected_groups.keys()):
            raise ValueError("Unexpected authored reference for the scenario rooms")
        receipt["existingMap"] = existing_map
    return picture, tiles, receipt, evidence


def scenario_terrain_sections(archive, inventory, source, assignment):
    sections = source["sections"]
    picture = Image.new("RGB", (1002, 530), (24, 26, 28))
    draw = ImageDraw.Draw(picture)
    font = ImageFont.load_default(size=17)
    used = []
    for index, section in enumerate(sections):
        west, north, east, south = section["bounds"]
        if anchor := section.get("anchor"):
            u, v = anchor["mapPoint"]
            east_edge, south_edge, west_edge, north_edge = (float(assignment[f"Region_{i}"]) for i in (1, 0, 4, 3))
            grid_x = WDT_GRID / 2 - (west_edge - u * (west_edge - east_edge)) / TILE_YARDS
            grid_y = WDT_GRID / 2 - (north_edge - v * (north_edge - south_edge)) / TILE_YARDS
            tile_x, tile_y = math.floor(grid_x), math.floor(grid_y)
            chunk_x, chunk_y = int(grid_x % 1 * 16), int(grid_y % 1 * 16)
            tile = next(row for row in inventory["terrain"] if (row["x"], row["y"]) == (tile_x, tile_y))
            if (not (west <= grid_x < east and north <= grid_y < south)
                    or [tile_x, tile_y] != anchor["sourceTile"] or [chunk_x, chunk_y] != anchor["chunk"]
                    or tile["adtId"] != anchor["adt"]
                    or (chunk_x, chunk_y, anchor["area"]) not in terrain_areas(
                        anchor["adt"], lambda adt: archive.read(f"{adt}.adt"))):
                raise ValueError(f"Unexpected scenario landmark for {section['title']}")
        if placement := section.get("placement"):
            verify_scenario_placement(archive, inventory, placement)
            if not (west <= placement[8] / TILE_YARDS <= placement[11] / TILE_YARDS <= east
                    and north <= placement[10] / TILE_YARDS <= placement[13] / TILE_YARDS <= south):
                raise ValueError(f"Scenario crop omits part of the model for {section['title']}")
        art, tiles = crop_native_overview(archive, inventory, source["world"], source["wdt"], section["bounds"],
                                          center_area=section.get("centerArea"))
        if [tile["tileId"] for tile in tiles] != section["tiles"]:
            raise ValueError(f"Unexpected scenario tile grid for {section['title']}")
        panel = ImageOps.contain(art, (481, 481), Image.Resampling.LANCZOS)
        start = index * 501
        picture.paste(panel, (start + (501 - panel.width) // 2, 35 + (481 - panel.height) // 2))
        draw.text((10 + start, 7), section["title"], fill=(232, 223, 204), font=font)
        used.extend(tiles)
    return picture, used


def rooks_roost_overview(folder, base_receipt, assignments):
    review = json.loads(checked(folder / "review.json", "3D0D0F79B9570ADD73FDBCD0E7F4E673C9959559DD16CE40931100180462B5EA"))
    model_tools = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailModelMinimaps.py")))
    floor_tools = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverNativeModelFloor.py")))
    area_table = checked(folder / "WMOAreaTable.csv", model_tools["AREAS"])
    name, = (row for row in csv.DictReader(io.StringIO(area_table.decode("utf-8-sig"))) if row["ID"] == "89387")
    group_id, model_id, root_file, group_file = 48368, 10060, 1135232, 1239344
    native_placement = base_receipt["nativePlacement"]
    reference = assignments[44042]
    if (review["build"] != BUILD or native_placement[:2] != (root_file, 16932868) or native_placement[16] != 1 or
            (name["WMOID"], name["WMOGroupID"], name["NameSetID"], name["AreaTableID"], name["AreaName_lang"]) !=
            (str(model_id), str(group_id), "1", "8583", "The Rook's Roost") or
            (reference["UiMapID"], reference["MapID"], reference["WMOGroupID"]) != ("754", "1501", str(group_id))):
        raise ValueError("Unexpected Rook's Roost scenario identity")

    root_hash = "DA148335B13769DDA159B594746821A02CCEED8A8556694EA6863EF576DD6248"
    group_hash = "39F8C956D48183FBB889949E5C01678465C10A1E3AB70AA3EB688D1C23AFD28B"
    root = chunks(checked(folder.parent / f"{root_file}.wmo", root_hash))
    group, = chunks(checked(folder.parent / f"{group_file}.wmo", group_hash))["MOGP"]
    if (struct.unpack_from("<I", root["MOHD"][0], 32) != (model_id,) or
            struct.unpack_from("<I", root["GFID"][0], 14 * 4) != (group_file,) or
            struct.unpack_from("<I", group, 56) != (group_id,)):
        raise ValueError("Unexpected Rook's Roost model group")

    bounds = struct.unpack_from("<6f", group, 12)
    size = tuple(math.ceil(4 * (bounds[axis + 3] - bounds[axis])) + 2 for axis in (0, 1))

    def project(x, y):
        return 1 + 4 * (x - bounds[0]), 1 + 4 * (bounds[4] - y)

    def texture(file_id):
        return checked(folder / f"{file_id}.blp", review["materialFiles"][str(file_id)].upper())

    model = floor_tools["silhouette"](group, size, 0, 0, project=project)
    artwork, materials = render_opaque_model_floor(root, [group], project, size, texture)
    covered = ImageChops.logical_and(model, floor_tools["opacity"](artwork)).histogram()[255]
    if ({str(file_id) for file_id in materials} != review["materialFiles"].keys() or
            (covered, model.histogram()[255]) != (review["coveragePixels"], review["modelPixels"])):
        raise ValueError("Unexpected Rook's Roost model coverage")
    artwork.putalpha(ImageChops.multiply(artwork.getchannel("A"), model.convert("L")))
    rotated = artwork.rotate(native_placement[6] - 90, Image.Resampling.BICUBIC, expand=True)
    jpeg = floor_tools["encode_diagram"](rotated)
    if digest(jpeg) != review["imageSha256"].upper():
        raise ValueError("Unexpected Rook's Roost preview pixels")
    evidence = {"nameRecord": name, "referenceAssignmentId": 44042, "rootFileId": root_file,
                "rootSha256": root_hash, "groupFileId": group_file, "groupSha256": group_hash,
                "areaTableSha256": digest(area_table), "materialReview": review}
    return jpeg, evidence


def phase_overviews(source, output):
    reviewed = {row["world"]: row for row in json.loads(checked(
        source / "priority-scenario-graphic-windows.json", "069F5FBFD0D464356107E01D7345DF6BF5A6E429611D853CC5C69E1D95079491"))}
    lorewalking = {row["worldId"]: row for row in json.loads(checked(
        source / "additional-scenario-native-play-areas.json", "E05F0BEB2B6A5B29F3A0030B6EC89FE3BE6B7C40DBBF5DDDD3FE607CD856620A"))}
    for world, parent, assignment, area, chunk_count in ((2819, 192, 40506, 4896, 4096), (3060, 862, 44626, 16917, 2304)):
        detail = lorewalking[world]
        reviewed[world] = {"wdt": detail["wdt"], "nativeArea": area, "nativeAreaChunks": chunk_count,
                           "parentMapId": parent, "playerMapAssignment": assignment, "bounds": detail["bounds"],
                           "sourceSha256": detail["sourceSha256"], "imageSha256": detail["sha256"],
                           "size": detail["pixelSize"], "tiles": detail["tiles"]}
    # Both original Frozen Throne models anchor this distinct Lorewalking scene.
    reviewed[2819].update(parentWorldArea=True, chunkArea=0,
                          nativePlacements=lorewalking[2819]["nativeGeometry"]["nativeModelPlacements"])
    reviewed[3060]["sourceQueue"] = 3218
    room_folder = source / "god-queen-hall-native-model"
    room = json.loads(checked(room_folder / "room.json", "B2F5476D03D1DC074954292E32E1BBA284D0050480427F012E2D7CBA647B7B76"))
    reviewed[1703] = {"wdt": 1548957, "nativeArea": room["area"], "nativeAreaChunks": 7680,
                      "parentMapId": room["parentUiMap"], "playerMapAssignment": room["parentAssignment"],
                      "nativePlacement": room["placement"], "sourceQueue": room["sourceQueue"],
                      "sourceSha256": "79095A1B026C2F57B32CAAE0D719453DE720697705EE224314137443AFEE8FDB",
                      "imageSha256": room["imageSha256"], "size": room["size"], "room": room}
    trial_folder = source / "additional-verified-room-worlds" / "1744"
    trial = json.loads(checked(trial_folder / "room.json", "0FA78F33C5FBDEE85CEDA7E359A4E3AD4AA77A1029F21C7420E73381C8092503"))
    reviewed[1744] = {"wdt": 1601575, "nativeArea": trial["area"], "nativeAreaChunks": 4085,
                      "parentMapId": trial["parentUiMap"], "playerMapAssignment": trial["parentAssignment"],
                      "nativePlacement": trial["placement"], "sourceQueue": trial["sourceQueue"],
                      "sourceSha256": "4B7870E2757B919026B9D4B58FD0DB68EA4E2EED14E4689EB4A1CFA9EF9BBE7A",
                      "imageSha256": trial["imageSha256"], "size": trial["size"], "room": trial,
                      "roomFolder": trial_folder, "parentWorldArea": True}
    rescue_folder = source / "rescue-koltira-sewer-review"
    rescue = json.loads(checked(rescue_folder / "interiors.json",
                                "07DAB8E8405C094583D70D00EDA99D3A848B472F010752EFE0369AA9F7E8B40E"))
    rescue["materialCutaways"] = {3159: {"portal": 132, "neighborGroupId": 3160, "neighborGroupNumber": 76, "textures": {
        127395: "5F41075D25AE3BB1876D409DC6665899738767EF3D3A04D9FB32DCEF7B289CDA",
        127846: "3B95EA6717879EE60C5ABBBD37BCE774D717796E7DADF7EF8C420A89FB6CC7AC",
        127847: "9589CAD36D38B17B81D6671BEA21BBC481E8174B0BBB24A8E3DB39FB22101C9B",
        128555: "29FA733BCA61819B93DBC048C17859A7114A3A16962B6DC1E8DB514FB61055D3",
        128556: "50B3BA5965D4C1365C3DFDAA13A8D6A24EF77709E4B68C8F5D94A92C757830E0",
    }}}
    reviewed[1617] = {"wdt": rescue["wdt"], "nativeArea": rescue["area"], "nativeAreaChunks": rescue["areaChunks"],
                      "parentMapId": rescue["parentUiMap"], "playerMapAssignment": rescue["parentAssignment"],
                      "nativePlacement": rescue["placement"], "sourceQueue": rescue["sourceQueue"],
                      "sourceSha256": rescue["sourceSha256"],
                      "imageSha256": "55F1425AD2DE4EF17DBB679E2FC4E679C981FC34EF9AD77C31A7D9FB79B5E5A3",
                      "size": rescue["size"], "interior": rescue, "roomFolder": rescue_folder}
    mage_hunter = json.loads(checked(source / "mage-hunter-terrain-review" / "mage-hunter-verified-scenes.json",
                                    "91BA81D30A457883E4F4588B332117F69D4C6C374F3A0C6693E728A5644BFEC5"))
    reviewed[1616] = {"wdt": mage_hunter["wdt"], "nativeArea": mage_hunter["area"],
                      "nativeAreaChunks": mage_hunter["areaChunks"], "parentMapId": mage_hunter["parentUiMap"],
                      "playerMapAssignment": mage_hunter["parentAssignment"], "sourceQueue": mage_hunter["sourceQueue"],
                      "sourceSha256": mage_hunter["sourceSha256"], "imageSha256": mage_hunter["imageSha256"],
                      "size": mage_hunter["size"], "terrainSections": mage_hunter}
    ship_folder = source / "broken-shore-command-ship-review"
    ship = json.loads(checked(ship_folder / "ship-interiors.json",
                              "B1D9615A7452D7119591C4AB62E2A976F59BB4AFB005C17DE95ADD43A445588E"))
    reviewed[1695] = {"wdt": ship["wdt"], "nativeArea": ship["area"], "chunkArea": ship["chunkArea"],
                      "nativeAreaChunks": ship["areaChunks"], "parentMapId": ship["parentUiMap"],
                      "playerMapAssignment": ship["parentAssignment"], "sourceQueue": ship["sourceQueue"],
                      "nativePlacement": ship["placement"], "sourceSha256": ship["sourceSha256"],
                      "imageSha256": ship["imageSha256"], "size": ship["size"], "interior": ship,
                      "roomFolder": ship_folder}
    kruul_folder = source / "additional-verified-room-worlds" / "1698"
    kruul = json.loads(checked(kruul_folder / "kruul-platform-interior.json",
                               "4E76855620445CE7ADD8B5BCFE6A9A7FBC70EC1737C80DF9F02C8D38D32A424C"))
    reviewed[1698] = {"wdt": kruul["wdt"], "nativeArea": kruul["area"], "nativeAreaChunks": kruul["areaChunks"],
                      "parentMapId": kruul["parentUiMap"], "playerMapAssignment": kruul["parentAssignment"],
                      "nativePlacement": kruul["placement"], "sourceQueue": kruul["sourceQueue"],
                      "sourceSha256": kruul["sourceSha256"], "imageSha256": kruul["imageSha256"],
                      "size": kruul["size"], "interior": kruul, "roomFolder": kruul_folder}
    reviewed[1710] = {
        "wdt": 1561681, "nativeArea": 8583, "nativeAreaChunks": 4096,
        "parentMapId": 754, "playerMapAssignment": 44040, "parentWorldArea": True, "sourceQueue": 1471,
        "nativePlacement": (1135232, 16932868, 9426.8359375, -9.352749824523926, 13596.4716796875,
                            0.0, 144.00006103515625, 0.0, 9267.595703125, -160.23526000976562,
                            13477.61328125, 9961.1982421875, 374.7513427734375, 14099.779296875,
                            12, 0, 1, 1024),
        "bounds": (17 + 125 / 192, 24 + 306 / 192, 17 + 383 / 192, 24 + 512 / 192),
        "sourceSha256": "ADB8133AB60C506A6BDCE8D8097415B03537F0D78808C6556022A3FD7B62F8E2",
        "imageSha256": "A5330E01D92762CF4D13D506454A60996D57F18C8814D12166CF7979872C23C3",
        "size": [1002, 800], "tiles": [1561686, 1561687, 1561688, 1561689],
    }
    reviewed[1945] = {"wdt": 1993307, "nativeArea": 9734, "nativeAreaChunks": 2097, "parentMapId": 14,
                      "playerMapAssignment": 39326, "bounds": (34, 32, 40, 37),
                      "sourceSha256": "87CB0610BE33A232ADC636FA45F7CBE42CE68C58990BCD32C164FD7B3B13CA0D"}
    reviewed[2241] = {"wdt": 2982874, "nativeArea": 10833, "nativeAreaChunks": 8261, "parentMapId": 1527,
                      "playerMapAssignment": 47580, "bounds": (28, 47, 38, 55),
                      "sourceSha256": "F3FDA93D2AC9AA5CE5A28A59CDF7F6BA483E903F2C79B7B6E974FE6FE95F5DD5"}
    reviewed[2465] = {
        "wdt": 3995304, "nativeArea": 13650, "nativeAreaChunks": 512,
        "parentMapId": 22, "playerMapAssignment": 39375, "sourceQueue": 2194,
        "accessMap": {"mapId": 1533, "parentReferenceAssignmentId": 47595},
        "bounds": (34, 29, 36, 30),
        "sourceSha256": "85E29267F8905F6EEDBB3C85F5D30EACF98AEDA1142CD9CA2F43A249FAF1C8C4",
        "imageSha256": "F039D67B301D88015B0B63F99A59C8709B16E7AD79E00698EB756AEAD792E661",
        "size": [1002, 501], "tiles": [3995486, 3995484],
    }
    # Crop the dry scenario to the illustrated frame, excluding four empty western pixels.
    reviewed[2767] = {
        "wdt": 5793987, "nativeArea": 15006, "nativeAreaChunks": 2304,
        "parentMapId": 2300, "playerMapAssignment": 67840, "sourceQueue": 2659,
        "bounds": (31, 31.578125, 33.6640625, 33.359375),
        "nativePlacement": (5330318, 49417985, 17242.361328125, 685.3894653320312, 17129.974609375,
                            0.0, 0.0, 0.0, 17014.033203125, -38.7127685546875, 16918.0703125,
                            17743.654296875, 1101.1475830078125, 17719.353515625, 12, 0, 0, 1024),
        "sourceSha256": "70F796A3CCDE02AFEBB9B1652DA40139B127BC12CDE502BDC2599F9057516A2C",
        "imageSha256": "0345F28DB854E3DE9EB712F96C1634202AF89771023997C1AC240D3483FF3BFD",
        "size": [1002, 670], "tiles": [5794040, 5794044, 5794038, 5794042, 5794054, 5794048, 5794046, 5794052, 5794050],
    }
    reviewed[1126] = {
        "wdt": 844121, "nativeArea": 6677, "nativeAreaChunks": 14808,
        "parentMapId": 516, "playerMapAssignment": 42903, "sourceQueue": 602,
        "campaignAssignments": [42903], "campaignQueues": ((603, 205), (607, 208), (608, 209), (615, 211), (621, 208)),
        "accessMap": {"mapId": 504, "parentReferenceAssignmentId": 42828},
        "bounds": (18.7, 16.33, 24.78, 22.47), "brightness": 1.45,
        "coveredAreas": {6692: 9, 6696: 67, 6697: 101, 6698: 38},
        "sourceSha256": "ED7B9F8EEA73CC86FD39C22FA318FD97B6C2CAE25E89184688ED9213EA02117E",
        "imageSha256": "B7FDEE78285DF56F879F8FEBDCF86D72C834195A7805B61C384E41840864A036",
        "size": [992, 1002],
    }
    reviewed[2687] = {
        "wdt": 5363725, "nativeArea": 15175, "nativeAreaChunks": 1536,
        "parentMapId": 2300, "playerMapAssignment": 67840, "sourceQueue": 2510,
        "floorAssignments": [67840, 67841, 67842],
        "bounds": (34.33, 31.65, 35.86, 33.23), "emptyColor": (109, 112, 109), "displayGamma": .78,
        "sourceSha256": "02C74988A8186DE29FE9681A4AE129A9D425A734CCC01FCEF5491B04590E22A9",
        "imageSha256": "3BCF55925365B44D6A3F93DF7A3720FCDA1AB55F6BBBDD99114E85904BEFEB48",
        "size": [970, 1002], "tiles": [5633076, 5633078, 5633084, 5633080, 5633086, 5633088],
    }
    reviewed[2689] = {
        "wdt": 5363899, "nativeArea": 15008, "nativeAreaChunks": 1024,
        "parentMapId": 2259, "playerMapAssignment": 68237, "sourceQueue": 2513,
        "floorAssignments": [68237, 68238, 68239, 69186, 69187, 69188],
        "bounds": (31, 32.4, 32, 34.8), "emptyColor": (109, 112, 109), "displayGamma": .48,
        "sourceSha256": "51286C2FB9B014BA8284B1B8C149CAB9F1ECFED3CD029FD9098A559AD95B70A9",
        "imageSha256": "EDCB17A06DA9ED73D64831ECC5B96D39F7381D098C60833978FA4D0C7A2B2254",
        "size": [417, 1002], "tiles": [5363936, 5363938, 5661121],
    }
    reviewed[2768] = {
        "wdt": 5793988, "nativeArea": 15327, "nativeAreaChunks": 3072,
        "parentMapId": 2259, "playerMapAssignment": 68237, "sourceQueue": 2660,
        "bounds": (33.875, 31.25, 35.125, 33.75), "brightness": 1.6,
        "sourceSha256": "09EFC853DC735F0FCEDF119BE5C0442FD77C0EBC61863897A7EDBDC49C74235B",
        "imageSha256": "E694FA9823975954E1CE4699FED2E93C92852F0B58218AF94CC81EB0B6AEC1E7",
        "size": [501, 1002], "tiles": [5794106, 5794116, 5794108, 5794110, 5794120, 5794112, 5794114, 5794128, 5794118],
    }
    for model_world, checksum in (
        (2471, "333EFBC4924F775FE07064B7E907155E1459E11E45A37622B61622B6C292DAB6"),
        (2836, "E890CB93EBB861474EF4AE24E1369A08FBC37129694AE48241CA8E03659A4B88"),
    ):
        model_folder = source / "shared-reference-model-review" / str(model_world)
        reviewed[model_world] = json.loads(checked(model_folder / "reviewed-source.json", checksum))
        reviewed[model_world]["referenceModelFolder"] = model_folder
    reviewed[2950] = {
        "wdt": 6938579, "nativeArea": 16551, "nativeAreaChunks": 789,
        "parentMapId": 2125, "playerMapAssignment": 66844, "sourceQueue": 3013, "difficulty": 220,
        "bounds": (30, 30, 32, 31.75),
        "nativePlacement": (4282557, 63933221, 16892.470703125, 1372.015380859375, 17059.775390625,
                            0.0, 0.0, 0.0, 16070.1669921875, 262.3009033203125, 16046.1201171875,
                            17809.103515625, 2563.140625, 18730.029296875, 12, 0, 2, 1024),
        "sourceSha256": "0774A7D8D26E0CF62E173636751ED4F788294FADA31DB145F86C4FA29E8CBE3C",
        "imageSha256": "1AF9A44137323A5C4CF6F279133A40A7F43A486ACA1BBB63A63A0A790984804A",
        "size": [1002, 877], "tiles": [6938688, 6938686, 6938692, 6938698],
    }
    for filename, checksum in (
        ("draenor-reviewed-scenarios.json", "41E40E5CD717E055A34846319C07AE57B1D80411FCD114C7D9A634430D774AB4"),
        ("suramar-reviewed-scenarios.json", "FCD07197A50AFDA4D4F281E9BB2634F8F08C246F8E750A6C5BBE9612A00D7EB3"),
        ("eye-and-hall-reviewed-scenarios.json", "6F69D12CEA2CE9BA71A3C860E2E1AB35B5C17AF38E8D07CA67CA1666948E6ACD"),
        ("dreadscar-platform-reviewed-scenarios.json", "4EDEF21A192BF94E9EB8D9687F51E6C0E7CF0E4949BE3C78BE1E42FEB7C841B0"),
        ("legion-outdoor-reviewed-scenarios.json", "C061FCBC1D85141DBEC271CD91D140C23F354CA2FCBCF6EFF7BCBD870B213D55"),
        ("kalimdor-and-thunder-reviewed-phases.json", "F2F7A4F61B0E4973584E48339B3680B318BDDC731A9F8350EB6DE52193390EAF"),
        ("pandaria-reviewed-phases.json", "9AAC38F32F18BBF4E0596B5EB9B15EEC200B1BA18E1EE31556F38E78D9E37985"),
    ):
        reviewed.update({row["world"]: row for row in json.loads(checked(source / filename, checksum))})
    reviewed[2305] = json.loads(checked(
        source / "greater-good-reviewed-scenario.json", "49672E9B89A6C3769AEEE3C4F3CE2CE5A0E52BDEFDE25E85206A6468AAE036EF"))
    catacombs = json.loads(checked(source / "karazhan-catacombs-reviewed-scenario.json",
                                  "339BBA73481F0C1F744D76669C044D7435ECE05B9086EB0DF4D376D2B62DBB64"))
    catacombs["roomFolder"] = source / "karazhan-catacombs-native-model"
    reviewed[1533] = catacombs
    for world_id, checksum in (
        (930, "8CFB69B6170D56BEE35EAFF6ADC5947DA58706E8FCA7BB2AC91157390A1E4032"),
        (1526, "37874E5A89C5B8F64C78DD3987BFB1344F7838A5C8F7EAA82293E1D6B4043D0E"),
        (1764, "B0595D42898D5A815D864C7769B3AE89CC25089446244A59DAC6AE163A344927"),
    ):
        reviewed[world_id] = json.loads(checked(
            source / "nonqueue-phase-review" / str(world_id) / "reviewed-source.json", checksum))
    for world_id, checksum in (
        (1374, "6BFC1EC4CA1502D1863603DD157757931414C76065E1EB9F2038C2B5F7FBFAAD"),
        (1884, "31682257B3084A7F99A2148EF2F9B177C811D34295419A3AE9AF72BFBA3E3060"),
    ):
        folder = source / "nonqueue-phase-review" / str(world_id)
        detail = json.loads(checked(folder / "reviewed-source.json", checksum))
        detail["roomFolder"] = folder
        reviewed[world_id] = detail
    reviewed[1719]["parentWorldArea"] = True
    related_queues = {
        1277: (819, 450, "https://www.wowhead.com/quest=33059/the-fate-of-karabor"),
        1329: (856, 509, "https://www.wowhead.com/quest=35171/and-justice-for-thrall"),
        1662: (1404, 1202, "https://www.wowhead.com/quest=44719/breaching-the-sanctum"),
    }
    names = ("UiMap", "UiMapAssignment", "Map", "AreaTable")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        maps, assignments, worlds, areas = (
            {int(row["ID"]): row for row in read_table(archive, name, manifest)} for name in names)
    queue = checked(source / "LFGDungeons.csv", "34C36B0376F4B638F0AEC37D89966786EB57C9C188B0B534989A4961AB5A70F6")
    by_queue = {int(row["ID"]): row for row in csv.DictReader(io.StringIO(queue.decode("utf-8-sig")))}
    assignments_by_world = {}
    for row in assignments.values():
        assignments_by_world.setdefault(int(row["MapID"]), []).append(row)
    addon_revision = "90a7b2d8c065010dfb866e2b6bd56f5bc930029b"
    addon = checked(source / f"HereBeDragons-{addon_revision}.lua",
                    "285D448A5B6108FE20D13E8FCF4F271F3BA55A56AC1A120639FFA9B5FA0A2DF1")
    if b"[2241] = 1,    -- Uldum N'zoth assault" not in addon:
        raise ValueError("Missing HereBeDragons Uldum assault reference")
    sources = [manifest[name + ".csv"] for name in names]
    catalogue, overviews = [], []
    for world_id, world_type, label, scenario, geography in (
        (1620, 5, "The Unseen Blade · Artifact scenario", 1123, "https://www.wowhead.com/quest=42504/the-unseen-blade"),
        (1611, 5, "Light's Hope Chapel · Class campaign", 1157, "https://www.wowhead.com/quest=43686/the-fourth-horseman"),
        (2534, 0, "Obsidian Citadel · Campaign", 0, "https://warcraft.wiki.gg/wiki/LfgDungeonID"),
        (2819, 5, "The Frozen Throne · Arthas Lorewalking", None,
         "https://warcraft.wiki.gg/wiki/Lorewalking%3A_No_King_Rules_Forever"),
        (3060, 5, "Battle for Dazar'alor · Jaina Lorewalking", 3351, "https://worldofwarcraft.blizzard.com/en-us/news/24317868/midnight-echoes-of-the-worldcore-content-update-notes"),
        (1945, 0, "Battle for Azeroth · Outdoor phase", None, "https://www.wowhead.com/zone=9734/arathi-highlands"),
        (2241, 0, "Visions of N'Zoth · Outdoor phase", None, "https://news.blizzard.com/en-us/article/23236724/visions-of-nzoth-assaults-and-horrific-visions-preview"),
        (1203, 5, "The Battle of Thunder Pass", 324, "https://www.wowhead.com/quest=34124/the-battle-of-thunder-pass"),
        (1277, 5, "Karabor · Defense and vision", 449, "https://www.wowhead.com/quest=33256/the-defense-of-karabor"),
        (1329, 5, "And Justice for Thrall · Grommashar", 508, "https://www.wowhead.com/quest=35169/and-justice-for-thrall"),
        (1402, 5, "The Iron Approach", 723, "https://www.wowhead.com/quest=36576/strike-while-the-iron-is-hot"),
        (1431, 5, "Highmaul Coliseum", 736, "https://www.wowhead.com/quest=37286/the-bloodshed-never-ends"),
        (1455, 5, "Edge of Reality", 776, "https://www.wowhead.com/guide/voidtalon-of-the-dark-star-mount"),
        (1612, 5, "Fangs of Ashamane · Falanaar exterior", 1108, "https://www.wowhead.com/quest=42430/the-fangs-of-ashamane"),
        (1626, 5, "Withered Army Training · Falanaar exterior", 1150, "https://www.wowhead.com/quest=44636/building-an-army"),
        (1662, 5, "Siege of Suramar · City exterior", 1203, "https://www.wowhead.com/guide/suramar"),
        (1812, 5, "Nightborne · Starting area", 1423, "https://warcraft.wiki.gg/wiki/Nightborne_%28playable%29"),
        (1730, 5, "Defense of Aviana · Shrine of Aviana", 1306,
         "https://www.wowhead.com/quest=46318/defense-of-aviana"),
        (1731, 5, "You Can't Take the Sky from Me · Rhut'van Peak", 1312,
         "https://www.wowhead.com/quest=46319/you-cant-take-the-sky-from-me"),
        (1478, 5, "The Fate of Val'sharah · Temple of Elune", 874,
         "https://www.wowhead.com/quest=38743/the-fate-of-valsharah"),
        (1616, 5, "The Mage Hunter · Faronaar and Balaadur's realm", mage_hunter["scenario"], mage_hunter["reference"]),
        (1617, 5, "Rescue Koltira · Interior map", rescue["scenario"], rescue["reference"]),
        (1695, 5, "Legion Command Ship · Interior details", ship["scenario"], ship["reference"]),
        (1698, 5, "The Highlord's Return · Twisting Nether", kruul["scenario"], kruul["reference"]),
        (1710, 5, "End of the Risen Threat · Exterior", 1281,
         "https://www.icy-veins.com/wow/end-of-the-risen-threat-a-legion-timewalking-mage-tower-guide"),
        (1744, 5, "Trial of Style · Assembly Chamber", trial["scenario"], trial["reference"]),
        (2305, 5, "The Greater Good · Citadel of Loyalty and Elysian Hold", 1790,
         "https://www.wowhead.com/quest=58846/the-greater-good"),
        (1684, 5, "Thwarting the Twins · Twisting Nether", 1273,
         "https://warcraft.wiki.gg/wiki/Twisting_Nether_%28Thwarting_the_Twins%29"),
        (1719, 5, "The Wrathsteed of Xoroth · Summoning Platform", 1298,
         "https://warcraft.wiki.gg/wiki/The_Wrathsteed_of_Xoroth"),
        (1703, 5, "The God-Queen's Fury · Hall of Glory", room["scenario"], room["reference"]),
        (1673, 5, "Closing the Eye · Platform", 1204, "https://worldofwarcraft.blizzard.com/en-us/news/23736141/shadowlands-the-mage-tower-returns-permanently"),
        (2223, 5, "Essence of Eternity", 1736, "https://www.wowhead.com/zone=10526/the-eye-of-eternity"),
        (1737, 5, "Akazamzarak's Hat · Pocket dimension", 1310, "https://www.wowhead.com/quest=46723/down-the-rabbit-hole"),
        (1014, 5, "Serenity's End · Peak of Serenity", 943, "https://www.wowhead.com/quest=12103/before-the-storm"),
        (971, 0, "Garrosh'ar Point · Alliance landing", None, "https://www.wowhead.com/quest=31733/touching-ground"),
        (972, 0, "Serpent's Heart · Before the battle", None, "https://www.wowhead.com/quest=29931/the-serpents-heart"),
        (1076, 0, "Honeydew Glade · Horde landing", None, "https://www.wowhead.com/quest=31766/touching-ground"),
        (731, 0, "Thal'darah Grove · After the bombardment", None, "https://www.wowhead.com/quest=26115/to-be-horde"),
        (1074, 0, "Hellscream's Fist · Departure for Pandaria", None, "https://www.wowhead.com/quest=29690/into-the-mists"),
        (1120, 0, "Sunreaver Onslaught · Fleet and landing", None, "https://www.wowhead.com/quest=32212/the-assault-on-zebtula"),
        (1121, 0, "Kirin Tor Offensive · Fleet and landing", None, "https://www.wowhead.com/quest=32644/the-assault-on-shaolmara"),
        (1126, 5, "Isle of Thunder · Campaign terrain", 204,
         "https://warcraft.wiki.gg/wiki/Isle_of_Thunder_storyline"),
        (1533, 5, "Karazhan Catacombs · Artifact halls", 1026, "https://www.wowhead.com/quest=40623/the-dark-riders"),
        (930, 5, "A Dark Place · Uuna", 0, "https://www.wowhead.com/guide/uunas-storyline-a-dark-place-5508"),
        (1526, 5, "The Voice of Thunder · Temple of the White Tiger", 0, "https://www.wowhead.com/quest=39771/the-voice-of-thunder"),
        (1764, 5, "Endless Halls · Room scenery", 0, "https://worldofwarcraft.blizzard.com/en-gb/news/21115833"),
        (1374, 5, "The Trial of Faith · Auchindoun", 0, "https://www.wowhead.com/quest=36168/the-trial-of-faith"),
        (1884, 5, "Echo of Garrosh Hellscream · Inner Sanctum", 0,
         "https://warcraft.wiki.gg/wiki/Echo_of_Garrosh_Hellscream_%28quest%29"),
        (2465, 5, "Andorhal · Uther's memory", 0,
         "https://warcraft.wiki.gg/wiki/I_Intend_to_Live_Forever"),
        (2471, 5, "The Primus Returns · Campaign chamber", 1944,
         "https://www.wowhead.com/quest=63726/untangling-the-sigil"),
        (2687, 5, "The Sinkhole · Flooded cavern", 0,
         "https://warcraft.wiki.gg/wiki/The_Sinkhole"),
        (2767, 5, "The Sinkhole · Dry cavern", 0,
         "https://news.blizzard.com/en-us/article/24226698/ghosts-of-k-aresh-content-update-notes"),
        (2689, 5, "Tak-Rethan Abyss · Flooded cavern", 0,
         "https://warcraft.wiki.gg/wiki/Tak-Rethan_Abyss"),
        (2768, 5, "Tak-Rethan Abyss · Dry cavern", 0,
         "https://news.blizzard.com/en-us/article/24226698/ghosts-of-k-aresh-content-update-notes"),
        (2836, 5, "Earthcrawl Mines · Brann's story", 0,
         "https://warcraft.wiki.gg/wiki/I_Want_My_Hat_Back"),
        (2950, 2, "Story Mode · Raszageth's arena", 0,
         "https://worldofwarcraft.blizzard.com/en-gb/news/24247515"),
    ):
        detail = reviewed[world_id]
        world, wdt, area_id, parent, assignment_id = (
            worlds[world_id], detail["wdt"], detail["nativeArea"], detail["parentMapId"], detail["playerMapAssignment"])
        assignment, area = assignments[assignment_id], areas[area_id]
        root_area = int(area["ParentAreaID"])
        area_world = int(area["ContinentID"])
        cosmetic = int(world["CosmeticParentMapID"])
        geographic_area = int(assignment["AreaID"])
        inherited = (area_world == cosmetic == int(assignment["MapID"]) and geographic_area > 0
                     and geographic_area in (area_id, root_area))
        parent_world_area = detail.get("parentWorldArea", False)
        parent_world_area_matches = root_area == geographic_area >= 0
        geographic_world = int(assignment["MapID"])
        on_parent_world = (parent_world_area and cosmetic == -1 and area_world == geographic_world
                           and parent_world_area_matches and (world_type == 5
                               or world_type == 0 and int(world["ParentMapID"]) == geographic_world))
        model_reference = detail.get("referenceModel")
        model_binding = None
        if model_reference is not None:
            if (world_type != 5 or scenario is None or maps[parent]["Type"] not in ("4", "6")
                    or area["AreaName_lang"] != maps[parent]["Name_lang"]
                    or int(assignment["WMOGroupID"]) != model_reference["groupId"] or model_reference["groupId"] <= 0):
                raise ValueError(f"Unexpected reference floor for {label}")
            placement = verify_scenario_reference_placement(
                detail["referenceModelFolder"], model_reference, assignment, worlds[geographic_world],
                detail["nativePlacement"][0])
            model_binding = {"wdtFileId": model_reference["wdt"], "modelFileId": placement[0],
                             "placementId": placement[1], "groupId": model_reference["groupId"]}
        world_assignments = assignments_by_world.get(world_id, [])
        continent_assignments = detail.get("continentAssignments")
        floor_assignments = detail.get("floorAssignments")
        campaign_assignments = detail.get("campaignAssignments")
        if campaign_assignments is not None:
            campaign_rows = [row for row in world_assignments if row["UiMapID"] == str(parent)]
            if (world_type != 5 or maps[parent]["Type"] != "6" or maps[parent]["Name_lang"] != area["AreaName_lang"]
                    or geographic_world != world_id or geographic_area != area_id
                    or sorted(int(row["ID"]) for row in campaign_rows) != campaign_assignments
                    or floor_assignments is not None or continent_assignments is not None):
                raise ValueError(f"Unexpected campaign map scope for {label}")
        elif floor_assignments is not None:
            floor_rows = [row for row in world_assignments if row["UiMapID"] == str(parent)]
            if (world_type != 5 or maps[parent]["Type"] != "4" or maps[parent]["Name_lang"] != world["MapName_lang"]
                    or geographic_world != world_id or sorted(int(row["ID"]) for row in floor_rows) != floor_assignments
                    or continent_assignments is not None):
                raise ValueError(f"Unexpected bound floor for {label}")
        elif continent_assignments is not None:
            continent = maps[int(maps[parent]["ParentUiMapID"])]
            if (not parent_world_area or world_type != 5 or not 1 <= len(continent_assignments) <= 4
                    or sorted(int(row["ID"]) for row in world_assignments) != continent_assignments
                    or not any(row["UiMapID"] == continent["ID"] for row in world_assignments)
                    or any(int(row["OrderIndex"]) <= 0 or row["AreaID"] != "0"
                           or maps[int(row["UiMapID"])]["Type"] != "2"
                           or maps[int(row["UiMapID"])]["Name_lang"] != continent["Name_lang"]
                           for row in world_assignments)):
                raise ValueError(f"Unexpected continent assignments for {label}")
        elif world_assignments:
            raise ValueError(f"Unexpected UI map assignments for {label}")
        if (int(world["InstanceType"]) != world_type or int(world["WdtFileDataID"]) != wdt
                or maps[parent]["System"] != "0" or assignment["UiMapID"] != str(parent) or assignment["OrderIndex"] != "0"
                or not ((area_world == world_id and root_area == 0) or inherited or on_parent_world or model_binding)):
            raise ValueError(f"Unexpected phase or geographic identity for {label}")
        evidence = list(sources)
        if scenario is not None:
            row = by_queue[detail["sourceQueue"]]
            if (int(row["MapID"]), int(row["ScenarioID"])) != (world_id, scenario):
                raise ValueError(f"Unexpected current scenario record for {label}")
            evidence.append({"url": f"https://wago.tools/db2/LFGDungeons/csv?build={BUILD}", "sha256": digest(queue)})
        variant = {}
        if campaign_queues := detail.get("campaignQueues"):
            for queue_id, scenario_id in campaign_queues:
                row = by_queue[queue_id]
                if (int(row["MapID"]), int(row["ScenarioID"])) != (world_id, scenario_id):
                    raise ValueError(f"Unexpected shared campaign queue for {label}")
            variant["campaignQueues"] = [{"queueId": queue_id, "scenarioId": scenario_id}
                                         for queue_id, scenario_id in campaign_queues]
        if world_type == 2:
            parent_world = worlds[geographic_world]
            if (scenario is None or int(maps[parent]["Type"]) != 4 or int(parent_world["InstanceType"]) != 2 or
                    parent_world["MapName_lang"] != world["MapName_lang"] or
                    int(by_queue[detail["sourceQueue"]]["DifficultyID"]) != detail["difficulty"]):
                raise ValueError(f"Unexpected raid variant identity for {label}")
            variant["difficultyId"] = detail["difficulty"]
        if world_id in related_queues:
            queue_id, scenario_id, reference = related_queues[world_id]
            row = by_queue[queue_id]
            if (int(row["MapID"]), int(row["ScenarioID"])) != (world_id, scenario_id):
                raise ValueError(f"Unexpected alternate scenario record for {label}")
            variant["relatedScenario"] = {"queueId": queue_id, "scenarioId": scenario_id, "geographySource": reference}
        if world_id == 2241:
            evidence.append({"url": f"https://github.com/Nevcairiel/HereBeDragons/blob/{addon_revision}/HereBeDragons-2.0.lua",
                             "sha256": digest(addon)})

        raw = checked(source / f"scenario-{world_id}-native-source.zip", detail["sourceSha256"])
        with zipfile.ZipFile(io.BytesIO(raw)) as archive:
            inventory = json.loads(archive.read("inventory.json"))
            chunk_area = detail.get("chunkArea", area_id)
            if inventory["areaChunks"].get(str(chunk_area), 0) != detail["nativeAreaChunks"]:
                raise ValueError(f"Unexpected native terrain coverage for {label}")
            if placements := detail.get("nativePlacements"):
                for placement in placements:
                    verify_scenario_placement(archive, inventory, placement)
                variant.update(nativePlacements=placements, chunkAreaId=chunk_area)
            elif "nativePlacement" in detail:
                verify_scenario_placement(archive, inventory, detail["nativePlacement"])
                variant["nativePlacement"] = detail["nativePlacement"]
            elif detail["nativeAreaChunks"] <= 0:
                raise ValueError(f"Missing native play area for {label}")
            if native_room := detail.get("room"):
                if native_room["world"] != world_id:
                    raise ValueError("Unexpected scenario room world")
                picture, used, room_receipt, room_evidence = scenario_room_overview(
                    detail.get("roomFolder", room_folder), native_room, assignments)
                variant["modelRoom"] = room_receipt
                evidence.extend(room_evidence)
            elif interior := detail.get("interior"):
                if interior["world"] != world_id:
                    raise ValueError("Unexpected scenario interior world")
                picture, used, interior_receipt, interior_evidence = scenario_interior_overview(
                    detail["roomFolder"], interior, assignments, assignment)
                if reference := detail.get("referenceFloor"):
                    verify_scenario_reference_floor(detail["roomFolder"], reference, assignment,
                                                    worlds[geographic_world], interior["placement"],
                                                    {group["groupId"] for group in interior_receipt["groups"]})
                    interior_receipt["referenceFloor"] = reference
                    variant["chunkAreaId"] = chunk_area
                variant["modelInterior"] = interior_receipt
                evidence.extend(interior_evidence)
            elif terrain_sections := detail.get("terrainSections"):
                if terrain_sections["build"] != BUILD or terrain_sections["world"] != world_id:
                    raise ValueError("Unexpected scenario terrain section identity")
                picture, used = scenario_terrain_sections(archive, inventory, terrain_sections, assignment)
                variant["terrainSections"] = terrain_sections["sections"]
            else:
                check_center = world_type == 2 or parent_world_area and chunk_area == area_id
                picture, used = crop_native_overview(archive, inventory, world_id, wdt, detail["bounds"], tile_limit=80,
                                                     center_area=area_id if check_center or floor_assignments else None,
                                                     empty_color=detail.get("emptyColor"))
                if chunk_area != area_id:
                    variant["chunkAreaId"] = chunk_area
        if (gamma := detail.get("displayGamma")) is not None:
            curve = [round(255 * (value / 255) ** gamma) for value in range(256)]
            toned = picture.convert("RGB").point(curve * 3)
            picture = Image.composite(toned, Image.new("RGB", picture.size, (24, 26, 28)), picture.getchannel("A"))
            variant.update(displayGamma=gamma, nativeEmptyColor=detail["emptyColor"])
        if (brightness := detail.get("brightness")) is not None:
            picture = ImageEnhance.Brightness(picture).enhance(brightness)
            variant["displayBrightness"] = brightness
        if covered_areas := detail.get("coveredAreas"):
            for area_key, count in covered_areas.items():
                region = areas[area_key]
                if (region["ContinentID"] != str(world_id) or region["ParentAreaID"] != str(area_id)
                        or sum(tile["areaChunks"].get(str(area_key), 0) for tile in used) != count):
                    raise ValueError(f"Unexpected campaign terrain footprint for {region['AreaName_lang']}")
            variant["coveredAreas"] = covered_areas
        scale = 1002 / max(picture.size)
        picture = picture.resize(tuple(round(value * scale) for value in picture.size), Image.Resampling.LANCZOS)
        buffer = io.BytesIO()
        picture.save(buffer, "JPEG", quality=94, optimize=True)
        checksum = digest(buffer.getbuffer())
        wrong_tile_grid = False
        if "tiles" in detail:
            tile_ids = [int(tile["row"]["FileDataID"]) if "row" in tile else tile["tileId"] for tile in used]
            wrong_tile_grid = tile_ids != detail["tiles"]
        if "imageSha256" in detail and (checksum != detail["imageSha256"].upper() or
                list(picture.size) != detail["size"] or wrong_tile_grid):
            raise ValueError(f"Mismatched reviewed phase illustration for {label}")

        identity = {"gameMapId": world_id, "terrainAreaId": area_id, "mapId": parent, "wdtFileId": wdt,
                    "parentReferenceAssignmentId": assignment_id, "name": world["MapName_lang"],
                    "displayName": label, "worldType": world_type, "build": BUILD}
        if parent_world_area:
            identity["parentWorldArea"] = True
        if model_binding:
            identity["referenceModel"] = model_binding
            variant["referenceModelEvidence"] = model_reference
        if continent_assignments is not None:
            identity["continentAssignments"] = continent_assignments
        if floor_assignments is not None:
            identity["floorAssignments"] = floor_assignments
        if campaign_assignments is not None:
            identity["campaignAssignments"] = campaign_assignments
        interior_sources = variant.get("modelInterior", {})
        if related := interior_sources.get("mapAnchor") or interior_sources.get("existingMap"):
            identity["additionalParents"] = [{key: related[key] for key in ("mapId", "parentReferenceAssignmentId")}]
        if access := detail.get("accessMap"):
            entrance = assignments[access["parentReferenceAssignmentId"]]
            if (int(entrance["UiMapID"]) != access["mapId"] or entrance["OrderIndex"] != "0"
                    or maps[access["mapId"]]["System"] != "0" or maps[access["mapId"]]["Type"] != "3"):
                raise ValueError(f"Unexpected quest access map for {label}")
            if campaign_assignments is not None:
                entry_map, campaign_map = maps[access["mapId"]], maps[parent]
                if (entry_map["Name_lang"] != campaign_map["Name_lang"]
                        or entry_map["ParentUiMapID"] != campaign_map["ParentUiMapID"]
                        or any(abs(float(entrance[f"Region_{i}"]) - float(assignment[f"Region_{i}"])) > .005
                               for i in (0, 1, 3, 4))):
                    raise ValueError(f"Unexpected campaign access map viewport for {label}")
            identity.setdefault("additionalParents", []).append(access)
        if world_id == 2241:
            identity["additionalParents"] = [{"mapId": 249, "parentReferenceAssignmentId": 40951}]
        catalogue.append(identity)
        receipt = identity | {"positioned": False, "sha256": checksum, "nativeSourceSha256": digest(raw),
                              "wdtSha256": inventory["wdtSha256"]}
        if "bounds" in detail:
            receipt["bounds"] = detail["bounds"]
        receipt |= {"nativeAreaChunks": detail["nativeAreaChunks"], "sourceQueue": detail.get("sourceQueue"),
                              "scenarioId": scenario, "tiles": used, "sources": evidence, "geographySource": geography} | variant
        overviews.append((area_id, receipt, buffer.getvalue()))
        if world_id == 1710:
            roost_folder = source / "risen-threat-nameset-review" / "rooks-roost-material-review"
            jpeg, model_evidence = rooks_roost_overview(roost_folder, receipt, assignments)
            room = identity | {"modelGroupId": 48368, "modelPlacementId": 16932868,
                               "displayName": "End of the Risen Threat · The Rook's Roost (model detail)"}
            catalogue.append(room)
            room_receipt = {key: value for key, value in receipt.items() if key not in ("bounds", "tiles")}
            room_receipt |= room | {"sha256": digest(jpeg), "modelMaterials": model_evidence,
                "roomReference": "https://warcraft.wiki.gg/wiki/Corrupted_Risen_Arbalest"}
            overviews.append((area_id, room_receipt, jpeg))
    write_overviews(output, *overviews, catalogue=("phase-catalogue.json", catalogue))
    print(f"Prepared {len(catalogue)} Retail outdoor phase and campaign artwork previews.")



def forgotten_crypt_overview(source, output):
    review = json.loads(checked(source / "forgotten-crypt-native-review.json",
                                "EB9B1A3C7E754008C4A7F3926767AED5A49E18477DF6F5D60ECEAB5244BA236C"))
    model = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailModelMinimaps.py")))
    floor = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverNativeModelFloor.py")))
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        refs = {item["file"]: item for item in json.loads(archive.read("manifest.json"))}
        world, = (row for row in read_table(archive, "Map", refs) if row["ID"] == "0")
        parent, = (row for row in read_table(archive, "UiMapAssignment", refs) if row["ID"] == "39586")
        area, = (row for row in read_table(archive, "AreaTable", refs) if row["ID"] == "8420")

    world_id, wdt_id, ui_map_id, area_id = 0, 775971, 42, 8420
    if (review["build"], review["world"], review["area"], review["wmoFileId"], review["wmoId"], review["nameSet"]) != (
            BUILD, world_id, area_id, 110630, 3833, 1) or (
            world["WdtFileDataID"], parent["UiMapID"], parent["MapID"], parent["AreaID"],
            area["ContinentID"], area["ParentAreaID"], area["AreaName_lang"]) != (
            str(wdt_id), str(ui_map_id), "0", "41", "0", "41", "Forgotten Crypt"):
        raise ValueError("Unexpected Forgotten Crypt map identity")

    wdt = checked(source / "775971.wdt", "D1359F0E83CF7130332422085B693AB2B8E11948A60F143A8F482D30202A842C")
    objects = checked(source / "778448.obj", "9E976E93111DFBC0846BAC43B1B9B2DE40720DBB4061140CEEE76BF9CE2C3A43")
    grid, = chunks(wdt)["MAID"]
    object_id, = struct.unpack_from("<I", grid, (52 * WDT_GRID + 34) * 32 + 4)
    if object_id != 778448:
        raise ValueError("Forgotten Crypt is absent from the indexed object tile")
    placement, = (record for block in chunks(objects)["MODF"] for record in struct.iter_unpack("<II12f4H", block)
                  if record[:2] == (110630, 571057) and record[14] & 8 and record[16:] == (1, 1024))
    x, y = (32 * TILE_YARDS - placement[index] for index in (2, 4))
    if not (float(parent["Region_0"]) < y < float(parent["Region_3"])
            and float(parent["Region_1"]) < x < float(parent["Region_4"])):
        raise ValueError("Forgotten Crypt lies outside its geographic map")

    root = chunks(checked(source / "110630.wmo", "A4A44F42D7A729F2F959B91E5DFDBA509764341888B99015901E3245D4C090F7"))
    area_table = checked(source / "WMOAreaTable.csv", model["AREAS"])
    rooms = [row for row in csv.DictReader(io.StringIO(area_table.decode("utf-8-sig")))
             if (row["WMOID"], row["NameSetID"], row["AreaTableID"]) == ("3833", "1", "8420")]
    expected = {group["groupId"] for group in review["groups"]}
    if ({int(row["WMOGroupID"]) for row in rooms} != expected | {-1, 18571}
            or struct.unpack_from("<I", root["MOHD"][0], 32)[0] != review["wmoId"]):
        raise ValueError("Unexpected Forgotten Crypt room inventory")
    texture_table = checked(source / "WmoMinimapTexture.csv", model["TEXTURES"])
    textures = {}
    for row in csv.DictReader(io.StringIO(texture_table.decode("utf-8-sig"))):
        if row["WMOID"] == "3833":
            textures.setdefault(int(row["GroupNum"]), []).append(row)
    groups, used_tiles = [], set()
    for number, (file_id,) in enumerate(struct.iter_unpack("<I", root["GFID"][0])):
        if number not in textures:
            continue
        data = checked(source / f"{file_id}.bin", review["files"][str(file_id)])
        raw, = chunks(data)["MOGP"]
        group, = struct.unpack_from("<I", raw, 56)
        if group not in expected:
            continue
        if not struct.unpack_from("<I", raw, 8)[0] & 0x2000:
            raise ValueError("An exterior group cannot be drawn as a crypt room")
        pieces = []
        for tile in textures[number]:
            file = int(tile["FileDataID"])
            data = checked(source / f"{file}.bin", review["files"][str(file)])
            with Image.open(io.BytesIO(data)) as decoded:
                if decoded.format != "BLP" or not all(0 < edge <= 256 for edge in decoded.size):
                    raise ValueError("Invalid Forgotten Crypt texture")
                pieces.append((256 * int(tile["BlockX"]), 256 * int(tile["BlockY"]), decoded.convert("RGBA")))
            used_tiles.add(file)
        width = max(x + tile.width for x, _, tile in pieces)
        height = max(y + tile.height for _, y, tile in pieces)
        panel = Image.new("RGBA", (width, height))
        for x, y, tile in pieces:
            panel.alpha_composite(tile, (x, height - y - tile.height))
        groups.append((group, struct.unpack_from("<6f", raw, 12), raw, panel))

    if {group[0] for group in groups} != expected or sorted(used_tiles) != review["textureIds"]:
        raise ValueError("Missing or unrelated Forgotten Crypt textures")
    jpeg, observations, coverage = floor["render"](groups, placement[6], omit_misaligned=True, minimum_coverage=.98)
    if observations != review["groups"] or coverage != review["groupCoverage"] or digest(jpeg).lower() != review["sha256"]:
        raise ValueError("Forgotten Crypt artwork does not match the reviewed placement")
    receipt = review | {"build": BUILD, "mapId": ui_map_id, "terrainAreaId": area_id, "gameMapId": world_id,
                        "wdtFileId": wdt_id, "wdtSha256": digest(wdt), "assignmentId": 39586, "objectAdtId": object_id,
                        "objectAdtSha256": digest(objects),
                        "placement": placement, "positioned": False, "sha256": digest(jpeg),
                        "geographySource": "https://warcraft.wiki.gg/wiki/Guest_Relations",
                        "sources": [refs[f"{table}.csv"] for table in ("Map", "AreaTable", "UiMapAssignment")] + [
                            {"url": f"https://wago.tools/db2/{table}/csv?build={BUILD}", "sha256": model[key]}
                            for table, key in (("WMOAreaTable", "AREAS"), ("WmoMinimapTexture", "TEXTURES"))]}
    write_overview(output, area_id, receipt, jpeg)


def write_overview(output, area_id, receipt, jpeg):
    write_overviews(output, (area_id, receipt, jpeg))


def tomb_of_secrets_overview(folder, output):
    review = json.loads(checked(folder / "tomb-reviewed-source.json",
                                "EAA580BCF3A07DC0508D086A507B1DB93322FA105C6318FBD1143F5CB58ADA6A"))
    map_id, area_id, world_id, wdt_id, placement_id = 379, 6200, 870, 805681, 6731242
    names = ("UiMap", "UiMapAssignment", "AreaTable", "Map")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        ui, assignments, areas, worlds = ({int(row["ID"]): row for row in read_table(archive, name, manifest)}
                                          for name in names)
    geographic = assignments[42228]
    area = areas[area_id]
    placement = tuple(review["placement"])
    if (ui[map_id]["Type"] != "3" or ui[map_id]["Name_lang"] != "Kun-Lai Summit" or
            (geographic["UiMapID"], geographic["MapID"], geographic["AreaID"], geographic["OrderIndex"]) !=
            ("379", "870", "5841", "0") or (area["AreaName_lang"], area["ContinentID"], area["ParentAreaID"]) !=
            ("Tomb of Secrets", "870", "5841") or worlds[world_id]["WdtFileDataID"] != str(wdt_id) or
            review["area"] != area_id or review["wdt"] != wdt_id or placement[1] != placement_id or
            not placement[14] & 8):
        raise ValueError("Unexpected Tomb of Secrets geographic identity")
    for tile in review["objectFiles"]:
        verify_indexed_model_placement(folder, wdt_id, review["wdtSha256"], tile["cell"],
                                       tile["fileId"], tile["sha256"], placement)

    picture, tiles, evidence, sources = scenario_interior_overview(folder, review, assignments, geographic)
    interiors = {group["groupId"] for group in evidence["groups"] if group["unavailable"] is None}
    if interiors != {32947, 33969} or {int(tile["row"]["FileDataID"]) for tile in tiles} != {592114, 592116, 614597}:
        raise ValueError("Unexpected Tomb of Secrets room imagery")
    buffer = io.BytesIO()
    picture.save(buffer, "JPEG", quality=94, optimize=True)
    sha256 = digest(buffer.getbuffer())
    if sha256 != review["imageSha256"]:
        raise ValueError("Unexpected Tomb of Secrets preview")
    receipt = evidence | {"build": BUILD, "mapId": map_id, "terrainAreaId": area_id, "gameMapId": world_id,
                          "wdtFileId": wdt_id, "wdtSha256": review["wdtSha256"], "positioned": False,
                          "assignmentId": 42228, "modelPlacementId": placement_id, "nativePlacement": placement,
                          "objectFiles": review["objectFiles"], "tiles": tiles, "sha256": sha256,
                          "sources": [manifest[name + ".csv"] for name in names] + sources}
    write_overview(output, area_id, receipt, buffer.getvalue())


def lightning_vein_overview(folder, output):
    review = json.loads(checked(folder / "native-mine-review.json",
                                "E143BC59DF120A026EB4F819380DE4EC72AD04FE8A44FBD6D190C0C3A87ECB76"))
    review["materialCutaways"] = {
        int(group_id): material | {"textures": {int(file_id): sha for file_id, sha in material["textures"].items()}}
        for group_id, material in review["materialCutaways"].items()
    }
    map_id, area_id, world_id, wdt_id, placement_id = 517, 6681, 1126, 844121, 8513458
    names = ("UiMap", "UiMapAssignment", "AreaTable", "Map")
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        ui, assignments, areas, worlds = ({int(row["ID"]): row for row in read_table(archive, name, manifest)}
                                          for name in names)
    expected_groups = (35330, 35338, 35339, 35354, 35458, 35459, 35515, 35516)
    geographic = assignments[42904]
    if (ui[map_id]["ParentUiMapID"] != "516" or ui[map_id]["Type"] != "5" or
            ui[map_id]["Name_lang"] != areas[area_id]["AreaName_lang"] or
            (areas[area_id]["ContinentID"], areas[area_id]["ParentAreaID"]) != ("1126", "6677") or
            (geographic["UiMapID"], geographic["MapID"], geographic["OrderIndex"], geographic["AreaID"]) !=
            ("517", "1126", "0", "6589") or int(worlds[world_id]["WdtFileDataID"]) != wdt_id or
            [(int(row["ID"]), int(row["WMOGroupID"])) for row in assignments.values()
             if row["UiMapID"] == "517" and row["MapID"] == "1126" and int(row["WMODoodadPlacementID"]) == placement_id]
            != list(zip(range(42905, 42913), expected_groups)) or
            review["area"] != area_id or review["placement"][1] != placement_id):
        raise ValueError("Unexpected Lightning Vein Mine reference map")
    source = checked(folder.parent / "scenario-1126-native-source.zip",
                     "ED7B9F8EEA73CC86FD39C22FA318FD97B6C2CAE25E89184688ED9213EA02117E")
    with zipfile.ZipFile(io.BytesIO(source)) as archive:
        inventory = json.loads(archive.read("inventory.json"))
        if inventory["wdt"] != wdt_id or digest(archive.read(f"{wdt_id}.wdt")) != inventory["wdtSha256"].upper():
            raise ValueError("Unexpected Lightning Vein Mine world file")
        verify_scenario_placement(archive, inventory, review["placement"])
    picture, tiles, evidence, sources = scenario_interior_overview(folder, review, assignments, geographic)
    if (tuple(item["groupId"] for item in evidence["groups"]) != expected_groups or
            any(item["unavailable"] for item in evidence["groups"]) or len(tiles) != 7):
        raise ValueError("Incomplete Lightning Vein Mine terrain overview")
    buffer = io.BytesIO()
    picture.save(buffer, "JPEG", quality=94, optimize=True)
    sha256 = digest(buffer.getbuffer())
    if sha256 != "1AC56BA3D53EAE31D48E526B7B2F679E1F394DAD400E4CF301F8A0CBAC7DA009":
        raise ValueError("Unexpected Lightning Vein Mine terrain artwork")
    receipt = evidence | {"build": BUILD, "mapId": map_id, "terrainAreaId": area_id, "gameMapId": world_id,
                          "wdtFileId": wdt_id, "wdtSha256": inventory["wdtSha256"], "positioned": False,
                          "modelPlacementId": placement_id, "nativePlacement": review["placement"],
                          "nativeSourceSha256": digest(source), "tiles": tiles, "sha256": sha256,
                          "sources": [manifest[name + ".csv"] for name in names] + sources}
    write_overview(output, area_id, receipt, buffer.getvalue())


def write_overviews(output, *overviews, catalogue=None):
    stems = {}
    for area_id, receipt, jpeg in overviews:
        stem = f"terrain-{area_id}"
        if group := receipt.get("modelGroupId"):
            stem += f"-group-{group}"
        if stem in stems:
            raise ValueError(f"Repeated terrain preview {stem}")
        stems[stem] = (receipt, jpeg)
    replacements = {f"{stem}.{ext}" for stem in stems for ext in ("json", "jpg")}
    if catalogue:
        replacements.add(catalogue[0])
    bundle = io.BytesIO()
    with zipfile.ZipFile(VENDOR / "minimap-frames.zip") as previous, zipfile.ZipFile(bundle, "w") as archive:
        for item in previous.infolist():
            if item.filename not in replacements:
                archive.writestr(item, previous.read(item))
        if catalogue:
            entry, records = catalogue
            archive.writestr(zipfile.ZipInfo(entry), json.dumps(records, separators=(",", ":")), zipfile.ZIP_DEFLATED)
        for stem, (receipt, jpeg) in stems.items():
            archive.writestr(zipfile.ZipInfo(f"{stem}.json"), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
            archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), jpeg)
    output.write_bytes(bundle.getbuffer())


def render_unassigned_terrain(archive, inventory, area_id, *, expected_tiles, expected_area_chunks, tile_bounds=None,
                              pixel_crop=None):
    def read(entry, expected):
        data = archive.read(entry)
        if digest(data).lower() != expected.lower():
            raise ValueError(f"Mismatched native terrain source {entry}")
        return data

    wdt = chunks(read(f"{inventory['wdt']}.wdt", inventory["wdtSha256"]))
    grid, = wdt["MAID"]
    if len(grid) != WDT_GRID ** 2 * 32:
        raise ValueError("Unexpected native terrain grid")
    world_overview = area_id is None
    main = wdt["MAIN"][0] if world_overview else None
    if main is not None and len(main) != WDT_GRID ** 2 * 8:
        raise ValueError("Unexpected native terrain flags")
    index = {}
    for y in range(WDT_GRID):
        for x in range(WDT_GRID):
            cell = y * WDT_GRID + x
            adt, *_, tile = struct.unpack_from("<8I", grid, cell * 32)
            if main is not None and not (bool(tile) == bool(adt) == bool(struct.unpack_from("<I", main, cell * 8)[0] & 1)):
                raise ValueError("Missing original artwork for an indexed terrain cell")
            if tile:
                index[x, y] = (adt, tile)
    keys = {(tile["x"], tile["y"]): (tile["adtId"], tile["tileId"]) for tile in inventory["terrain"]}
    if index != keys or len(keys) != len(inventory["terrain"]) or len(index) != expected_tiles:
        raise ValueError("Incomplete native terrain inventory")
    if tile_bounds is not None:
        x0, y0, x1, y1 = tile_bounds
        selected = {(x, y) for x in range(x0, x1) for y in range(y0, y1)}
        if not selected or not selected <= index.keys():
            raise ValueError("Incomplete native terrain selection")
        index = {position: index[position] for position in selected}
    left, top = min(x for x, _ in index), min(y for _, y in index)
    width, height = max(x for x, _ in index) - left + 1, max(y for _, y in index) - top + 1
    if width * height > (1024 if world_overview else 256):
        raise ValueError("Oversized native terrain overview")
    pixels = TILE_PIXELS if len(index) == 1 or pixel_crop is not None else 192
    if world_overview:
        pixels = 64
    background = (14, 18, 24) if world_overview else (12, 21, 30)
    native = Image.new("RGB", (width * pixels, height * pixels), background)
    area_chunks = 0
    for tile in inventory["terrain"]:
        if (tile["x"], tile["y"]) not in index:
            continue
        if not world_overview:
            adt = read(f"{tile['adtId']}.adt", tile["adtSha256"])
            parts = chunks(adt)["MCNK"]
            if len(parts) != 256:
                raise ValueError(f"Unexpected terrain chunk grid for {tile['adtId']}")
            area_chunks += sum(struct.unpack_from("<I", part, 52)[0] == area_id for part in parts)
        with Image.open(io.BytesIO(read(f"{tile['tileId']}.blp", tile["tileSha256"]))) as image:
            if image.format != "BLP" or image.size != (TILE_PIXELS, TILE_PIXELS):
                raise ValueError(f"Invalid native terrain tile {tile['tileId']}")
            native.paste(image.convert("RGB").resize((pixels, pixels), Image.Resampling.LANCZOS),
                         ((tile["x"] - left) * pixels, (tile["y"] - top) * pixels))
    if area_chunks != expected_area_chunks:
        raise ValueError(f"Unexpected native footprint for area {area_id}: {area_chunks}")

    # Fit the world at its original aspect ratio. The overview establishes no UI map transform.
    if pixel_crop is not None:
        x0, y0, x1, y1 = pixel_crop
        if not (0 <= x0 < x1 <= native.width and 0 <= y0 < y1 <= native.height):
            raise ValueError("Native terrain crop falls outside the indexed map")
        native = native.crop(pixel_crop)
    native.thumbnail((1002, 1002), Image.Resampling.LANCZOS)
    encoded = io.BytesIO()
    native.save(encoded, "JPEG", quality=94, optimize=True)
    return encoded.getvalue()


def verify_terrain_version_model(source, frame, assignments, world, expected):
    placement, model_file, groups = expected
    assignment = assignments[0]
    reference = frame["modelReference"]
    frame_fields = ("MapID", "WMODoodadPlacementID", "UiMin_0", "UiMin_1", "UiMax_0", "UiMax_1",
                    "Region_0", "Region_1", "Region_2", "Region_3", "Region_4", "Region_5")
    if (tuple((int(row["ID"]), int(row["WMOGroupID"])) for row in assignments) != groups
            or int(assignment["WMODoodadPlacementID"]) != placement
            or any(row[field] != assignment[field] for row in assignments for field in frame_fields)):
        raise ValueError(f"Unexpected terrain artwork model assignment {assignment['ID']}")
    model_placement = verify_scenario_reference_placement(source, reference, assignment, world, model_file)
    root = chunks(checked(source / f"{model_file}.wmo", reference["rootSha256"]))
    if (model_placement[1] != placement or reference["wdt"] != frame["wdtFileId"]
            or tuple(group["id"] for group in reference["groups"]) != tuple(group for _, group in groups)):
        raise ValueError(f"Unexpected terrain artwork model groups for {assignment['ID']}")
    for spec in reference["groups"]:
        group_file = spec["fileId"]
        group, = chunks(checked(source / f"{group_file}.wmo", spec["sha256"]))["MOGP"]
        if (struct.unpack_from("<I", root["GFID"][0], spec["index"] * 4) != (group_file,)
                or struct.unpack_from("<I", group, 56) != (spec["id"],)):
            raise ValueError(f"Unexpected terrain artwork model group {spec['id']}")


def verify_maw_introduction_terrain(folder, frame, assignment, assignments, worlds, area_table):
    geographic, = (row for row in assignments if row["ID"] == "47665" and row["UiMapID"] == "1543")
    expected_areas = {"13597": 601, "13607": 116}
    regions = {area["ID"]: area["ParentAreaID"] for area in area_table if area["ContinentID"] == "2456"}
    if ((assignment["ID"], assignment["MapID"], assignment["AreaID"]) != ("64460", "2456", "13587") or
            worlds["2456"]["WdtFileDataID"] != "3889778" or geographic["MapID"] != "2222" or
            any(abs(float(geographic[f"Region_{i}"]) - float(assignment[f"Region_{i}"])) > .005 for i in (0, 1, 3, 4)) or
            any(regions.get(area) != "13587" for area in expected_areas)):
        raise ValueError("Unexpected Shadowlands introduction frame")
    grid, = chunks(checked(folder / "3889778.wdt", frame["wdtHash"]))["MAID"]
    tiles = {(x, y) for x, y, _, _ in frame["tiles"]}
    terrain = frame["terrainAdt"]
    if len(terrain) != 54 or {(x, y) for x, y, _, _ in terrain} != tiles or len(tiles) != len(terrain):
        raise ValueError("Incomplete Shadowlands introduction terrain inventory")
    observed = {}
    for x, y, file_id, checksum in terrain:
        if not (0 <= x < WDT_GRID and 0 <= y < WDT_GRID) or (
                struct.unpack_from("<I", grid, (y * WDT_GRID + x) * 32) != (file_id,)):
            raise ValueError("Unexpected Shadowlands introduction tile")
        for _, _, area_id in terrain_areas(file_id, lambda id: checked(folder / f"{id}.adt", checksum)):
            key = str(area_id)
            observed[key] = observed.get(key, 0) + 1
    if observed != frame["areaChunks"] or any(observed.get(area) != count for area, count in expected_areas.items()):
        raise ValueError("Unexpected native Shadowlands introduction areas")
    frame["geographySource"] = "https://www.wowhead.com/guide/introduction-story-shadowlands-lore"


def prepare(source, output, terrain_versions=None):
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        names = ("UiMap", "UiMapAssignment", "Map", "UiMapXMapArt")
        tables = {name: read_table(archive, name, manifest) for name in (*names, "AreaTable")}
        maps, assignments, worlds, art_links = (tables[name] for name in names)
    references = [manifest[name + ".csv"] for name in names]
    maps = {int(row["ID"]): row for row in maps}
    worlds = {row["ID"]: row for row in worlds}
    linked = {int(row["UiMapID"]) for row in art_links}
    inputs = MAP_INPUTS | TERRAIN_VERSIONS
    if terrain_versions is not None:
        inputs = {map_id: inputs[map_id] for map_id in terrain_versions}
    bundle = io.BytesIO()
    with zipfile.ZipFile(bundle, "w") as archive:
        if terrain_versions is not None:
            replacements = {f"{map_id}.{ext}" for map_id in inputs for ext in ("json", "jpg")}
            with zipfile.ZipFile(VENDOR / "minimap-frames.zip") as previous:
                for entry in previous.infolist():
                    if entry.filename not in replacements:
                        archive.writestr(entry, previous.read(entry))
        for map_id, folder in inputs.items():
            rows = sorted((item for item in assignments if int(item["UiMapID"]) == map_id),
                          key=lambda item: int(item["OrderIndex"]))
            expected_model = TERRAIN_VERSION_MODEL_ANCHORS.get(map_id)
            shared_assignments = TERRAIN_VERSION_SHARED_ASSIGNMENTS.get(map_id)
            if expected_model is not None or shared_assignments is not None:
                row = rows[0]
            else:
                row, = rows
            frame_source = source / folder
            receipt = frame_source / f"{map_id}.json"
            expected_receipt = TERRAIN_VERSION_RECEIPTS.get(map_id)
            frame = json.loads(checked(receipt, expected_receipt) if expected_receipt else receipt.read_bytes())
            expected_bounds = ("0", "0", "1", "1", "-1000000", "1000000")
            bounds_columns = ("UiMin_0", "UiMin_1", "UiMax_0", "UiMax_1", "Region_2", "Region_5")
            if (frame["mapId"] != map_id or frame["build"] != BUILD or frame["assignment"] != row
                    or (map_id in linked) != (map_id in TERRAIN_VERSIONS)
                    or tuple(row[k] for k in bounds_columns) != expected_bounds
                    or frame["wdtFileId"] != int(worlds[row["MapID"]]["WdtFileDataID"])):
                raise ValueError(f"Unverified Retail minimap assignment for {map_id}")
            if shared_assignments is not None:
                frame_columns = (*bounds_columns, "MapID", "Region_0", "Region_1", "Region_3", "Region_4",
                                 "WMODoodadPlacementID", "WMOGroupID")
                if (tuple(int(candidate["ID"]) for candidate in rows) != shared_assignments
                        or any(candidate[key] != row[key] for candidate in rows for key in frame_columns)):
                    raise ValueError(f"Unverified shared terrain assignment for {map_id}")
                frame["sharedAssignmentIds"] = shared_assignments
            if expected_model is not None:
                verify_terrain_version_model(frame_source, frame, rows, worlds[row["MapID"]], expected_model)
            elif row["WMODoodadPlacementID"] != "0" or row["WMOGroupID"] != "0":
                raise ValueError(f"Unverified Retail minimap model for {map_id}")
            if map_id in TERRAIN_VERSIONS and (
                    frame["outsideGrid"] or frame["noIndex"] and map_id not in TERRAIN_VERSIONS_WITH_NATIVE_VOID):
                raise ValueError(f"Incomplete terrain artwork for {map_id}")
            if map_id == 1960:
                verify_maw_introduction_terrain(frame_source, frame, row, assignments, worlds, tables["AreaTable"])
            jpeg = render(frame_source, frame, row, fit_native_footprint=map_id in TERRAIN_VERSIONS_FIT_TO_FOOTPRINT,
                          frame_size=LARGE_MINIMAP_FRAMES.get(map_id, FRAME_SIZE))
            frame.update(sha256=digest(jpeg), assignmentId=int(row["ID"]), gameMapId=int(row["MapID"]),
                         mapName=maps[map_id]["Name_lang"], sources=references)
            archive.writestr(zipfile.ZipInfo(f"{map_id}.json"), json.dumps(frame, separators=(",", ":")),
                             zipfile.ZIP_DEFLATED)
            archive.writestr(zipfile.ZipInfo(f"{map_id}.jpg"), jpeg)
            print(f"Prepared {map_id} {frame['mapName']} from {len(frame['tiles'])} Mainline tiles.")
        if terrain_versions is None:
            details = [etheric_vault_overview(source, tables, manifest)]
            for folder, checksum, targets in (
                ("nazjatar-terrain-details", TERRAIN_DETAIL_FILES, TERRAIN_DETAILS),
                ("maldraxxus-terrain-details", MALDRAXXUS_TERRAIN_DETAIL_FILES, MALDRAXXUS_TERRAIN_DETAILS),
            ):
                details.extend(terrain_details(source / folder, checksum, targets, tables, manifest, maps, linked))
            for area_id, receipt, jpeg in details:
                stem = f"terrain-{area_id}" + (f"-group-{receipt['modelGroupId']}" if receipt.get("modelGroupId") else "")
                archive.writestr(zipfile.ZipInfo(f"{stem}.json"), json.dumps(receipt, separators=(",", ":")),
                                 zipfile.ZIP_DEFLATED)
                archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), jpeg)
    output.write_bytes(bundle.getbuffer())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--output", type=Path, default=VENDOR / "minimap-frames.zip")
    overview = parser.add_mutually_exclusive_group()
    overview.add_argument("--terrain-versions", "--minimap-overviews", dest="selected_maps", nargs="+", type=int,
                          choices=sorted(MAP_INPUTS.keys() | TERRAIN_VERSIONS.keys()), metavar="UI_MAP_ID",
                          help="Update selected assigned minimap frames in the existing archive")
    overview.add_argument("--darkshore-overview", dest="overview", action="store_const", const=DARKSHORE_OVERVIEW,
                          help="Update the Darkshore phase overview in the existing archive")
    overview.add_argument("--solesa-overview", dest="overview", action="store_const", const=SOLESA_OVERVIEW,
                          help="Update the Solesa Naksu terrain overview in the existing archive")
    overview.add_argument("--dracthyr-overview", action="store_true",
                          help="Update the Dracthyr starting area overview in the existing archive")
    overview.add_argument("--headless-horseman-overview", action="store_true",
                          help="Update the Headless Horseman terrain overview in the existing archive")
    overview.add_argument("--scarlet-halls-story-overview", action="store_true",
                          help="Update the Scarlet Halls story terrain in the existing archive")
    overview.add_argument("--underground-quest-overviews", action="store_true",
                          help="Update Khaz Algar underground terrain and Pillar-nest Vosh artwork")
    overview.add_argument("--pillar-nest-xesh-overview", action="store_true",
                          help="Update the original Pillar-nest Xesh cave and lower chamber")
    overview.add_argument("--assigned-variant-overviews", "--assigned-scenario-overviews", dest="assigned_variants", nargs="+", type=int,
                          choices=ASSIGNED_VARIANT_TERRAIN, metavar="UI_MAP_ID",
                          help="Update the selected Retail map variant terrain previews")
    overview.add_argument("--maldraxxus-finale-overview", dest="assigned_variants", action="store_const", const=[1689],
                          help="Update the Maldraxxus covenant finale overview in the existing archive")
    overview.add_argument("--legacy-exploration-terrain-details", action="store_true",
                          help="Update the reviewed Azshara, Terokkar and Kezan terrain previews")
    overview.add_argument("--coiled-isle-terrain-details", action="store_true",
                          help="Update the reviewed Coiled Isle terrain previews")
    overview.add_argument("--maldraxxus-terrain-details", action="store_true",
                          help="Update the Nurakkir, Ossein Foundry and Etheric Vault previews")
    overview.add_argument("--tirisfal-artifact-overviews", action="store_true",
                          help="Update the Tirisfal artifact scenario previews in the existing archive")
    overview.add_argument("--arena-overviews", action="store_true",
                          help="Update Retail PvP arena previews in the existing archive")
    overview.add_argument("--scenario-overviews", action="store_true",
                          help="Update Retail scenario previews in the existing archive")
    overview.add_argument("--phase-overviews", action="store_true",
                          help="Update Retail outdoor phase and campaign previews in the existing archive")
    overview.add_argument("--forgotten-crypt-overview", action="store_true",
                          help="Update the Forgotten Crypt interior preview in the existing archive")
    overview.add_argument("--lightning-vein-overview", action="store_true",
                          help="Update the Lightning Vein Mine interior preview in the existing archive")
    overview.add_argument("--tomb-of-secrets-overview", action="store_true",
                          help="Update the Tomb of Secrets interior preview in the existing archive")
    args = parser.parse_args()
    if args.maldraxxus_terrain_details:
        maldraxxus_terrain_details(args.source, args.output)
    elif args.legacy_exploration_terrain_details:
        legacy_exploration_terrain_details(args.source, args.output)
    elif args.coiled_isle_terrain_details:
        coiled_isle_terrain_details(args.source, args.output)
    elif args.tomb_of_secrets_overview:
        tomb_of_secrets_overview(args.source, args.output)
    elif args.lightning_vein_overview:
        lightning_vein_overview(args.source, args.output)
    elif args.forgotten_crypt_overview:
        forgotten_crypt_overview(args.source, args.output)
    elif args.phase_overviews:
        phase_overviews(args.source, args.output)
    elif args.scenario_overviews:
        scenario_overviews(args.source, args.output)
    elif args.arena_overviews:
        arena_overviews(args.source, args.output)
    elif args.tirisfal_artifact_overviews:
        tirisfal_artifact_overviews(args.source, args.output)
    elif args.pillar_nest_xesh_overview:
        pillar_nest_xesh_overview(args.source, args.output)
    elif args.underground_quest_overviews:
        underground_quest_overviews(args.source, args.output)
    elif args.scarlet_halls_story_overview:
        scarlet_halls_story_overview(args.source, args.output)
    elif args.headless_horseman_overview:
        headless_horseman_overview(args.source, args.output)
    elif args.dracthyr_overview:
        dracthyr_overview(args.source, args.output)
    elif args.assigned_variants:
        assigned_variant_overviews(args.source, args.output, args.assigned_variants)
    elif args.overview is not None:
        unassigned_overview(args.source, args.output, args.overview)
    else:
        prepare(args.source, args.output, args.selected_maps)
