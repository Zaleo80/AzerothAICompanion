"""Prepare character-independent Retail artwork from the pinned local game archives."""

import argparse
from collections import Counter, defaultdict
from contextlib import ExitStack
import csv
import io
import json
import os
from pathlib import Path
import runpy
import subprocess
import zipfile

from PIL import Image, ImageChops

from MapArtworkOverlay import TILE_SIZE, coordinates, render_patch
from RetailTerrainSource import BUILD, Mainline


base_pipeline = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailMapArt.py")))
TABLES, VENDOR, digest = (base_pipeline[name] for name in ("TABLES", "VENDOR", "digest"))
OVERLAY_TILE_HASH = "63B48BB99B11D7F44F88323694AF08015195FCE2ECF59A7B84ECC22F87984B14"
BUCKETS = 4
REVEAL_REVIEW = {
    "url": "https://www.curseforge.com/wow/addons/leatrix-maps/files/10395847",
    "sha256": "7F0DDC2486D9D18935C45A2C332362BCC73E3AEB9837914B0BEAA9CB41A37337",
}
REVEAL_LISTFILE_HASH = "CF5B051B4787A124884CFEA91D20B6C430E0D67483F6068E82B1A7E51EB5DF98"
REACH_REVIEW = {
    **REVEAL_REVIEW,
    "entry": "Leatrix_Maps/Leatrix_Maps_Reveal.lua",
    "listfileUrl": "https://github.com/wowdev/wow-listfile",
    "listfileSha256": REVEAL_LISTFILE_HASH,
}
# Art 1781 alone has zero tile IDs in these cells. The addon's reveal entry
# confirms the tile IDs, and the numbered native filenames confirm the grid order.
REACH_MISSING_TILES = {
    "4811": ((1377, 1521, 128, 1011), 20, range(5047286, 5047302),
             "F99E3F8D2845409C2DE6905B5DF9CC1C14931A79279AE926972C054AA3270F22"),
    "4814": ((1811, 1399, 243, 91), 42, range(5047279, 5047285),
             "AAD3AF37C2A3B8D871648F1B11CDB0610B41A3678AA1BB01BBAD994777D0818C"),
}
KARESH_REVIEW = {
    "listfileUrl": "https://github.com/wowdev/wow-listfile/releases/tag/202612280032",
    "listfileSha256": REVEAL_LISTFILE_HASH,
}
# Numbered native K'aresh texture filenames complete the three layer-zero grids.
# Some recovered cells are transparent; their original positions still belong to the grids.
KARESH_MISSING_TILES = {
    "4930": ((1052, 786, 2435, 410), 16, range(7002084, 7002088),
             "C1B50B8D750BD6A680F4F7505C0A1C00D46505ED04B83BD568855493EAEF497E"),
    "4935": ((1333, 973, 1909, 1587), 20, range(7002094, 7002098),
             "3DB8E5FDF0A1BB014B13528930CCE35CB5487DFE5CE6D24654E425ED943F616F"),
    "4937": ((1026, 610, 1251, 702), 12, (7002121, 7002126, 7002133),
             "5220067229407990EBE757105E2FC0964E85A5654C1AD9EE1FD865D11AB70A0B"),
}
OVERLAY_TILE_RECOVERIES = {
    (2151, 1781): (REACH_REVIEW, REACH_MISSING_TILES),
    (2371, 1923): (KARESH_REVIEW, KARESH_MISSING_TILES),
}
# The listed layers match the addon's Retail 12.1.7 reveal rectangles and tile IDs
# against the pinned client tables. Overlay 4342 matches 4728 in this build.
# Art 1649 uses the legacy Beastwarrens grid corroborated by the addon.
# The client tables and local CASC supply all pixels.
REVIEWED_OVERLAYS = {
    "674": {3851},
    "1329": {4341, 4342, 4346, 4348, 4349, 4351},
    "1649": set(range(4607, 4619)),
    "1693": {4728, 4730, 4731, 4732, 4733, 4734, 4735, 4736, 4737, 4738, 4739, 4740},
}

# These legacy Maw layers have the same native texture and frame as reviewed
# discovery layers on art 1649. The AreaTable IDs remain specific to each map.
MATCHED_MAW_OVERLAYS = {
    "4343": "4609", "4344": "4610", "4345": "4611",
    "4347": "4612", "4350": "4615", "4352": "4617",
}

# These authored camp layers add distinct artwork outside the base map's labels.
# The other conditional layers restore stage-specific fog and stay out of the revealed view.
FACTION_CAMP_OVERLAYS = {
    "521": {3564: "Violet Rise", 3565: "Dawnseeker Promontory"},
    "533": {3580: "Violet Rise", 3574: "Dawnseeker Promontory"},
}

STROMGARDE_FOOTHOLDS = (
    (3881, 54427, "Circle of Elements · Horde"),
    (3884, 54429, "Circle of Elements · Alliance"),
    (3882, 54432, "Newstead · Horde"),
    (3886, 54433, "Newstead · Alliance"),
    (3883, 54425, "High Perch · Horde"),
    (3885, 54426, "High Perch · Alliance"),
)

# A conditional layer can replace artwork as the instance changes. Render it
# independently against its own base map and show it as a preview only.
CONDITIONAL_PREVIEWS = (
    *((map_id, 968, overlay, condition, label, "https://warcraft.wiki.gg/wiki/Battle_for_Stromgarde")
      for map_id in ("943", "1044") for overlay, condition, label in STROMGARDE_FOOTHOLDS),
    ("423", 435, 3511, 17467, "North to West Track", "https://warcraft.wiki.gg/wiki/Mine_Cart_Courier"),
    ("423", 435, 3512, 17468, "North Track", "https://warcraft.wiki.gg/wiki/Mine_Cart_Courier"),
    ("423", 435, 3513, 17469, "East Track", "https://warcraft.wiki.gg/wiki/Mine_Cart_Courier"),
    ("423", 435, 3514, 17470, "East to North Track", "https://warcraft.wiki.gg/wiki/Mine_Cart_Courier"),
    ("1527", 1343, 4103, 77147, "Aqir assault",
     "https://www.wowhead.com/guide/visions-of-nzoth-assaults"),
    ("1527", 1343, 4104, 77146, "Black Empire assault",
     "https://www.wowhead.com/guide/visions-of-nzoth-assaults"),
    ("1527", 1343, 4105, 77148, "Amathet assault",
     "https://www.wowhead.com/guide/visions-of-nzoth-assaults"),
    ("1530", 1342, 4100, 77151, "Mantid assault",
     "https://www.wowhead.com/guide/visions-of-nzoth-assaults"),
    ("1530", 1342, 4101, 77150, "Black Empire assault",
     "https://www.wowhead.com/guide/visions-of-nzoth-assaults"),
    ("1530", 1342, 4102, 77149, "Mogu assault",
     "https://www.wowhead.com/guide/visions-of-nzoth-assaults"),
    ("2431", 1957, 4898, 136072, "Lower Coreway",
     "https://warcraft.wiki.gg/wiki/Coreway"),
    ("62", 1176, 4073, 66907, "Darkshore platform (phase 12608)",
     "https://warcraft.wiki.gg/wiki/Darkshore"),
    ("62", 67, 4070, 62813, "Teldrassil shown",
     "https://warcraft.wiki.gg/wiki/Darkshore"),
    ("1309", 67, 4070, 62813, "Teldrassil shown",
     "https://warcraft.wiki.gg/wiki/Darkshore"),
    ("1364", 1184, 4072, 65660, "Frozen Seas",
     "https://warcraft.wiki.gg/wiki/Lady_Jaina_Proudmoore_(tactics)"),
    ("1525", 1306, 4301, 84602, "After The Master of Lies",
     "https://warcraft.wiki.gg/wiki/Revendreth"),
    ("1688", 1306, 4301, 84602, "After The Master of Lies",
     "https://warcraft.wiki.gg/wiki/Revendreth"),
    ("1735", 1453, 4353, 84952, "Passage open",
     "https://warcraft.wiki.gg/wiki/Castle_Nathria"),
    ("1960", 1649, 4729, 89867, "Altar of Domination",
     "https://www.wowhead.com/guide/introduction-story-shadowlands-lore"),
    ("2248", 1833, 4887, 131687, "Siren Isle inset",
     "https://www.wowhead.com/guide/the-war-within/siren-isle-guide"),
    ("2271", 1833, 4887, 131687, "Siren Isle inset",
     "https://www.wowhead.com/guide/the-war-within/siren-isle-guide"),
    ("2292", 1867, 4882, 127592, "After the platform falls",
     "https://warcraft.wiki.gg/wiki/Nerub-ar_Palace"),
    ("2647", 2123, 5552, 162891, "Jan'alai's Refuge",
     "https://www.wowhead.com/guide/midnight/delves/labyrinth-of-kindojan-megadelve-rewards"),
    ("525", 542, 3598, 28705, "Frostwall garrison",
     "https://warcraft.wiki.gg/wiki/Frostwall"),
    ("525", 542, 3769, 34199, "Frostwall with shipyard",
     "https://www.wowhead.com/building=207/lunarfall-shipyard"),
    ("539", 556, 3643, 28714, "Lunarfall garrison",
     "https://warcraft.wiki.gg/wiki/Lunarfall"),
    ("539", 556, 3768, 34198, "Lunarfall with shipyard",
     "https://www.wowhead.com/building=207/lunarfall-shipyard"),
    ("577", 594, 3607, 27723, "Iron Worldbreaker",
     "https://warcraft.wiki.gg/wiki/Tanaan_Invasion"),
    ("714", 738, 3771, 39292, "Marksmanship Hunter scenario",
     "https://www.wowhead.com/guide/legion/artifacts/thasdorah-marksmanship-hunter"),
    ("714", 738, 3772, 39293, "Death Knight scenario",
     "https://warcraft.wiki.gg/wiki/Niskara"),
)

CONDITIONAL_PHASES = {("62", 1176): 12608}

# Standard browse views show unbuilt garrison terrain or a reviewed terrain grid.
# Conditional previews retain their own published textures.
BASE_TERRAIN_OVERLAYS = {
    "542": (3753, 924), "556": (3752, 923), "1306": (4301, 84602), "1708": (4808, 101044),
}

MAPSTER_REVEAL_REVIEW = {
    "url": "https://github.com/Nevcairiel/Mapster/blob/6e0410ca82e208d24a0e3cd097a8a06dade3c711/FogClearData.lua",
    "sha256": "01488C4D785E3A737AE1FF486C2339C4F3C7A74799978C85A11E141DD51A2F24",
    "listfile": "https://github.com/wowdev/wow-listfile/releases/tag/202612280032",
}
# Revendreth's intact terrain and Thaldraszus's Temporal Conflux share
# rectangles with the conditional textures linked by the current client tables.
# Mapster identifies the terrain filenames. The pinned Retail archive supplies the tiles.
BASE_TERRAIN_GRIDS = {
    "4301": ((685, 688, 1527, 300), tuple(range(3730768, 3730777)),
             "8563C4674965D6037C0C8DAB43EFE9B6DD93AB8C220D3EE2DAA247A91480F1AA"),
    "4808": ((1433, 919, 1611, 1641),
             (4696563, 4696574, *range(4696580, 4696587), *range(4696564, 4696574), *range(4696575, 4696580)),
             "70667DAC0C86FA47F1360D41D2A1810DEAB90607A46017953766487F60353D81"),
}


def base_terrain_grid(overlay, tiles, read_tile):
    rectangle, file_ids, grid_hash = BASE_TERRAIN_GRIDS[overlay["ID"]]
    keys = ("TextureWidth", "TextureHeight", "OffsetX", "OffsetY")
    width, height, _, _ = rectangle
    cells = [(x, y) for y in range((height + TILE_SIZE - 1) // TILE_SIZE)
             for x in range((width + TILE_SIZE - 1) // TILE_SIZE)]
    if (tuple(int(overlay[key]) for key in keys) != rectangle or len(file_ids) != len(cells)
            or len(tiles) != len(cells) or {coordinates(tile) for tile in tiles} != set(cells)):
        raise ValueError(f"Unexpected terrain grid for overlay {overlay['ID']}")
    actual_hash = digest(b"".join(bytes.fromhex(read_tile(file_id)[1][0]) for file_id in file_ids))
    if actual_hash != grid_hash:
        raise ValueError(f"Unexpected terrain textures for overlay {overlay['ID']}")
    return [{"ColIndex": str(x), "RowIndex": str(y), "FileDataID": str(file_id)}
            for (x, y), file_id in zip(cells, file_ids)], grid_hash

NORTHGATE_FILES = {
    438552: "38DBA7770B441778AAD872B930B581CA50C1C29935AA7BE8D23B3BD40B1C2BAF",
    438553: "D32F91AC96D0CC5BEFD5C1FCC622420FC9696D9F4C7058F9E57921AC240D7760",
    438554: "0CDCF822D41051CEA6BD4A0B62021717A159860769B04105C777394EC0CFAC22",
    438555: "84A62767ED3DF03A5240554A872C40827D4AB885076A40DEC32320A1893D56B7",
}


def northgate_grid(overlay, tiles, overlay_rows, read_tile):
    # The client links the right edge as row 1 and omits the native bottom row.
    expected = {(0, 0): 438552, (0, 1): 438553}
    frame_keys = ("TextureWidth", "TextureHeight", "OffsetX", "OffsetY", "AreaID_0")
    declared = ("250", "298", "482", "14", "4729")
    reviewed = ("282", *declared[1:])
    siblings = [row for row in overlay_rows if row["ID"] in {"2785", "2813"}]
    if (overlay["UiMapArtID"] != "216" or tuple(overlay[key] for key in frame_keys) != declared
            or len(tiles) != len(expected) or {coordinates(tile): int(tile["FileDataID"]) for tile in tiles} != expected
            or len(siblings) != 2 or any(tuple(row[key] for key in frame_keys) != reviewed for row in siblings)):
        raise ValueError("Unexpected Northgate Woods tile grid")
    for file_id, sha256 in NORTHGATE_FILES.items():
        if read_tile(file_id)[1][0] != sha256:
            raise ValueError(f"Unexpected Northgate Woods texture {file_id}")
    layout = [{"ColIndex": str(index % 2), "RowIndex": str(index // 2), "FileDataID": str(file_id)}
              for index, file_id in enumerate(NORTHGATE_FILES)]
    return {**overlay, "TextureWidth": reviewed[0]}, layout


def recover_missing_tiles(overlay, tiles, review, read_tile):
    rectangle, first, file_ids, expected_hash = review
    width, height, _, _ = rectangle
    columns = (width + TILE_SIZE - 1) // TILE_SIZE
    rows = (height + TILE_SIZE - 1) // TILE_SIZE
    cells = {(x, y) for y in range(rows) for x in range(columns)}
    replacement = {(index % columns, index // columns): file_id
                   for index, file_id in enumerate(file_ids, first)}
    frame_keys = ("TextureWidth", "TextureHeight", "OffsetX", "OffsetY")
    missing = {coordinates(tile) for tile in tiles if tile["FileDataID"] == "0"}
    if (overlay["PlayerConditionID"] != "0"
            or tuple(int(overlay[key]) for key in frame_keys) != rectangle
            or len(tiles) != len(cells) or {coordinates(tile) for tile in tiles} != cells
            or missing != replacement.keys()):
        raise ValueError(f"Unexpected recovery grid for overlay {overlay['ID']}")
    actual_hash = digest(b"".join(bytes.fromhex(read_tile(file_id)[1][0]) for file_id in file_ids))
    if actual_hash != expected_hash:
        raise ValueError(f"Unexpected recovered textures for overlay {overlay['ID']}")
    grid = [tile | {"FileDataID": str(replacement[coordinates(tile)])}
            if tile["FileDataID"] == "0" else tile for tile in tiles]
    return grid, {"overlayId": int(overlay["ID"]), "tileGridSha256": actual_hash,
                  "tiles": [{"fileId": file_id, "column": x, "row": y} for (x, y), file_id in replacement.items()]}


def table(data):
    return list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))


def source_file(source, name, expected):
    path = source / f"{name}.csv"
    data = path.read_bytes()
    if digest(data) != expected:
        raise ValueError(f"Unexpected {name} for {BUILD}")
    return table(data), {
        "url": f"https://wago.tools/db2/{name}/csv?build={BUILD}",
        "sha256": expected,
        "retrievedAt": int(path.stat().st_mtime),
    }


def altar_condition_evidence(source):
    conditions, condition_source = source_file(
        source, "PlayerCondition", "9AC7AEFA6F09124CEB66DF7E8A06CAD3031F9D56E95E389ED105F40C53E604C4")
    modifiers, modifier_source = source_file(
        source, "ModifierTree", "98131DD9496C6C7099AA5F62FEDDBB25859BF01F078F61DA292205812ED0D226")
    condition, = (row for row in conditions if row["ID"] == "89867")
    tree = condition["ModifierTreeID"]
    areas = sorted(int(row["Asset"]) for row in modifiers
                   if row["Parent"] == tree and row["Type"] == "113")
    if tree != "162690" or areas != [13223, 13607]:
        raise ValueError("Unexpected Altar of Domination area condition")
    return {"playerConditionTable": condition_source, "modifierTreeTable": modifier_source,
            "modifierTreeId": int(tree), "areaIds": areas}


def grouped(rows, key):
    groups = defaultdict(list)
    for row in rows:
        groups[row[key]].append(row)
    return groups


def base_image(map_id, source, packs):
    archive = packs[int(map_id) % 16]
    name = f"{map_id}.jpg"
    if name in archive.namelist():
        return archive.read(name), json.loads(archive.read(f"{map_id}.json"))
    for folder in (VENDOR / "flight-maps", source / "rendered"):
        candidate = folder / name
        if candidate.exists():
            receipt = json.loads(candidate.with_suffix(".json").read_bytes())
            if all(item["url"].startswith(("casc://", "https://wago.tools/api/casc/"))
                   for item in receipt["sources"]):
                return candidate.read_bytes(), receipt
    return None


def matched_maw_layers(overlay_rows, tiles_by_overlay):
    by_id = {row["ID"]: row for row in overlay_rows}
    frame_keys = ("TextureWidth", "TextureHeight", "OffsetX", "OffsetY", "HitRectTop", "HitRectBottom",
                  "HitRectLeft", "HitRectRight", "PlayerConditionID", "Flags")

    def grid(overlay_id):
        return sorted((coordinates(tile), int(tile["FileDataID"])) for tile in tiles_by_overlay[overlay_id])

    for target, verified in MATCHED_MAW_OVERLAYS.items():
        layers = [by_id[target], by_id[verified]]
        if (layers[0]["UiMapArtID"] != "1329" or layers[1]["UiMapArtID"] != "1649"
                or int(verified) not in REVIEWED_OVERLAYS["1649"]
                or any(layers[0][key] != layers[1][key] for key in frame_keys)
                or not grid(target) or grid(target) != grid(verified)):
            raise ValueError(f"Unverified discovery layer match {target}/{verified}")


def prepare(library, game, source, selected_maps=None, stage_only=False, alternate=False, conditional=False):
    metadata = {}
    for name in ("UiMapArt", "UiMapArtStyleLayer", "UiMapArtTile"):
        metadata[name], _ = source_file(source, name, TABLES[name])
    overlay_tiles, tile_source = source_file(source, "WorldMapOverlayTile", OVERLAY_TILE_HASH)
    with zipfile.ZipFile(VENDOR / "references.zip") as reference:
        receipts = {entry["file"]: entry for entry in json.loads(reference.read("manifest.json"))}
        overlay_data = reference.read("WorldMapOverlay.csv")
        overlay_source = receipts["WorldMapOverlay.csv"]
        if digest(overlay_data) != overlay_source["sha256"] or not overlay_source["url"].endswith(f"build={BUILD}"):
            raise ValueError("Mismatched Retail overlay table")
        maps = table(reference.read("UiMap.csv"))
        art_rows = table(reference.read("UiMapXMapArt.csv"))
        art_links = grouped((row for row in art_rows if row["PhaseID"] == "0"), "UiMapID")
        phased_art = {(row["UiMapID"], int(row["UiMapArtID"]), int(row["PhaseID"]))
                      for row in art_rows if row["PhaseID"] != "0"}

    # Midnight uses flag 4 for its authored exploration artwork. Conditions and
    # other flags need separate evidence that the layer belongs to the reveal.
    overlay_rows = table(overlay_data)
    for art_id, (overlay_id, condition) in BASE_TERRAIN_OVERLAYS.items():
        layer, = (row for row in overlay_rows if row["ID"] == str(overlay_id))
        if layer["UiMapArtID"] != art_id or layer["PlayerConditionID"] != str(condition):
            raise ValueError(f"Unexpected base terrain overlay for {art_id}")
    tiles_by_overlay = grouped((row for row in overlay_tiles if row["LayerIndex"] == "0"), "WorldMapOverlayID")
    matched_maw_layers(overlay_rows, tiles_by_overlay)
    overlays_by_art = grouped((row for row in overlay_rows
                               if (row["Flags"] in {"0", "4"} and row["PlayerConditionID"] == "0"
                                   or int(row["ID"]) in REVIEWED_OVERLAYS.get(row["UiMapArtID"], ())
                                   or row["ID"] in MATCHED_MAW_OVERLAYS
                                   or int(row["ID"]) in FACTION_CAMP_OVERLAYS.get(row["UiMapArtID"], {})
                                   or (int(row["ID"]), int(row["PlayerConditionID"]))
                                      == BASE_TERRAIN_OVERLAYS.get(row["UiMapArtID"]))
                               and int(row["TextureWidth"]) > 0 and int(row["TextureHeight"]) > 0), "UiMapArtID")
    styles = {row["UiMapArtStyleID"]: row for row in metadata["UiMapArtStyleLayer"] if row["LayerIndex"] == "0"}
    art = {row["ID"]: row["UiMapArtStyleID"] for row in metadata["UiMapArt"]}
    output = source / "revealed"
    output.mkdir(exist_ok=True)
    target = VENDOR / "revealed-maps"
    reader = Mainline(library, game)
    receipts_by_tile = {}
    tile_cache = source / "mainline"
    tile_cache.mkdir(exist_ok=True)

    def read_tile(file_id):
        if file_id <= 0:
            raise ValueError("Invalid tile file ID")
        path = tile_cache / f"{file_id}.blp"
        if not path.exists():
            path.write_bytes(reader.read(file_id))
        data = path.read_bytes()
        if file_id not in receipts_by_tile:
            receipts_by_tile[file_id] = [digest(data), int(path.stat().st_mtime)]
        return data, receipts_by_tile[file_id]

    def composite(map_id, art_id, base, layers, *, conditional_overlay=None):
        base_bytes, base_receipt = base
        if (base_receipt["build"] != BUILD or base_receipt["mapId"] != int(map_id)
                or base_receipt["artId"] != int(art_id) or digest(base_bytes) != base_receipt["sha256"]):
            raise ValueError(f"Invalid base frame {map_id}/{art_id}")
        style = styles[art[str(art_id)]]
        frame_size = int(style["LayerWidth"]), int(style["LayerHeight"])
        layer = Image.new("RGBA", frame_size)
        used, used_files = [], set()
        trimmed, corrected = {}, []
        recovered = []
        recovery_source, recovery_grids = OVERLAY_TILE_RECOVERIES.get((int(map_id), int(art_id)), ({}, {}))
        incomplete = 0
        terrain_review = None
        camps = FACTION_CAMP_OVERLAYS.get(str(art_id), {})
        camp_mask = Image.new("L", frame_size) if camps else None
        camp_review = []
        for overlay in layers:
            overlay_id = overlay["ID"]
            tiles = tiles_by_overlay[overlay_id]
            if overlay_id == "2799":
                overlay, tiles = northgate_grid(overlay, tiles, overlay_rows, read_tile)
                corrected.append({
                    "overlayId": 2799, "declaredSize": [250, 298], "paintedSize": [282, 298],
                    "frameEvidence": [2785, 2813],
                    "tiles": [{"fileId": int(tile["FileDataID"]), "column": coordinates(tile)[0],
                               "row": coordinates(tile)[1]} for tile in tiles],
                })
            if recovery_grid := recovery_grids.get(overlay_id):
                tiles, recovery = recover_missing_tiles(overlay, tiles, recovery_grid, read_tile)
                recovered.append(recovery)
            reviewed_terrain = overlay_id in BASE_TERRAIN_GRIDS and overlay_id != conditional_overlay
            if reviewed_terrain:
                tiles, grid_hash = base_terrain_grid(overlay, tiles, read_tile)
                terrain_review = {**MAPSTER_REVEAL_REVIEW, "tileGridSha256": grid_hash}
            try:
                patch = render_patch(overlay, tiles, read_tile, frame_size)
            except OSError:
                patch = None
            if patch is None:
                if reviewed_terrain or recovery_grid or overlay_id in MATCHED_MAW_OVERLAYS:
                    raise ValueError(f"Incomplete reviewed artwork for overlay {overlay_id}")
                incomplete += 1
                continue
            offset = int(overlay["OffsetX"]), int(overlay["OffsetY"])
            if camp := camps.get(int(overlay_id)):
                alpha = patch.getchannel("A").point(lambda value: 255 if value else 0)
                bounds = (*offset, offset[0] + patch.width, offset[1] + patch.height)
                if ImageChops.multiply(camp_mask.crop(bounds), alpha).getbbox():
                    raise ValueError(f"Overlapping faction camp artwork for map {map_id}")
                camp_mask.paste(255, bounds, alpha)
                camp_review.append({"overlayId": int(overlay_id), "name": camp,
                                    "playerConditionId": int(overlay["PlayerConditionID"])})
            layer.alpha_composite(patch, offset)
            used.append(int(overlay_id))
            if patch.size != (int(overlay["TextureWidth"]), int(overlay["TextureHeight"])):
                trimmed[overlay_id] = patch.size
            used_files.update(int(tile["FileDataID"]) for tile in tiles if int(tile["FileDataID"]) > 0)
        if len(camp_review) != len(camps):
            raise ValueError(f"Incomplete faction camp artwork for map {map_id}")
        if len(recovered) != len(recovery_grids):
            raise ValueError(f"Incomplete tile recovery for map {map_id}/{art_id}")
        if not used or not layer.getbbox():
            return None, None, incomplete
        with Image.open(io.BytesIO(base_bytes)) as base_image_data:
            if base_image_data.size != frame_size:
                if frame_size != (3840, 2560) or base_image_data.size != (1920, 1280):
                    raise ValueError(f"Base and overlay frames differ for {map_id}/{art_id}")
                layer = layer.resize(base_image_data.size, Image.Resampling.LANCZOS)
            image = Image.alpha_composite(base_image_data.convert("RGBA"), layer).convert("RGB")
            if all(low == high for low, high in image.getextrema()):
                return None, None, incomplete
            encoded = io.BytesIO()
            image.save(encoded, format="JPEG", quality=86, optimize=True)
        payload = encoded.getvalue()
        receipt = {
            "mapId": int(map_id), "artId": int(art_id), "build": BUILD, "sha256": digest(payload),
            "base": base_receipt, "overlayTable": overlay_source, "overlayTileTable": tile_source,
            "overlayIds": used, "tileSources": [[key, *receipts_by_tile[key]] for key in sorted(used_files)],
        }
        if corrected:
            receipt["overlayGridCorrections"] = corrected
        if recovered:
            receipt["recoveredOverlayTiles"] = {**recovery_source, "overlays": recovered}
        if trimmed:
            receipt["paintedOverlaySizes"] = trimmed
        if camp_review:
            receipt["factionCampOverlays"] = camp_review
        if reviewed := sorted(set(used).intersection(REVIEWED_OVERLAYS.get(str(art_id), ()))):
            receipt["revealReview"] = {**REVEAL_REVIEW, "overlayIds": reviewed}
        matched = {key: int(value) for key, value in MATCHED_MAW_OVERLAYS.items() if int(key) in used}
        if matched:
            receipt["matchingDiscoveryLayers"] = {"referenceArtId": 1649, "overlayIds": matched}
        terrain_id, terrain_condition = BASE_TERRAIN_OVERLAYS.get(str(art_id), (None, None))
        if terrain_id in used and str(terrain_id) != conditional_overlay:
            receipt["baseTerrainOverlay"] = {"overlayId": terrain_id, "playerConditionId": terrain_condition}
            if terrain_review is not None:
                receipt["baseTerrainOverlay"]["revealReview"] = terrain_review
        return receipt, payload, incomplete

    def write_frame(archive, stem, receipt, payload):
        archive.writestr(zipfile.ZipInfo(f"{stem}.json"), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
        archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), payload)

    try:
        if alternate or conditional:
            path = VENDOR / "phase-art.zip"
            staged = source / "phase-revealed.zip"
            written = incomplete = 0
            with zipfile.ZipFile(path) as previous, zipfile.ZipFile(staged, "w") as archive:
                extension = ".conditional." if conditional else ".revealed."
                for item in previous.infolist():
                    if extension not in item.filename:
                        archive.writestr(item, previous.read(item))
                if conditional:
                    preview_counts = Counter(preview[:2] for preview in CONDITIONAL_PREVIEWS)
                    with ExitStack() as stack:
                        packs = [stack.enter_context(zipfile.ZipFile(VENDOR / "map-art" / f"{i}.zip")) for i in range(16)]
                        for map_id, art_id, overlay_id, condition, label, reference in CONDITIONAL_PREVIEWS:
                            links = art_links[map_id]
                            layer, = (row for row in overlay_rows if row["ID"] == str(overlay_id))
                            phase_id = CONDITIONAL_PHASES.get((map_id, art_id))
                            matches_art = ((map_id, art_id, phase_id) in phased_art if phase_id is not None
                                           else len(links) == 1 and links[0]["UiMapArtID"] == str(art_id))
                            if (not matches_art or layer["UiMapArtID"] != str(art_id)
                                    or layer["PlayerConditionID"] != str(condition)):
                                raise ValueError(f"Unexpected conditional artwork for {map_id}/{art_id}")
                            if phase_id is not None:
                                variant = f"{map_id}-{art_id}"
                                base = previous.read(f"{variant}.jpg"), json.loads(previous.read(f"{variant}.json"))
                            else:
                                base = base_image(map_id, source, packs)
                            if base is None:
                                raise ValueError(f"Missing conditional base frame for {map_id}")
                            base_terrain_id, _ = BASE_TERRAIN_OVERLAYS.get(str(art_id), (None, None))
                            layers = [row for row in overlays_by_art[str(art_id)] if int(row["ID"]) != base_terrain_id]
                            layers.append(layer)
                            receipt, payload, missing = composite(map_id, art_id, base, layers,
                                                                  conditional_overlay=layer["ID"])
                            if receipt is None or missing:
                                raise ValueError(f"Incomplete conditional artwork for {map_id}")
                            receipt.update(label=label, playerConditionId=condition, reference=reference)
                            if overlay_id == 4729:
                                receipt["conditionEvidence"] = altar_condition_evidence(source)
                            if phase_id is not None:
                                receipt["phaseId"] = phase_id
                            stem = f"{map_id}-{art_id}.conditional"
                            if preview_counts[map_id, art_id] > 1:
                                stem = f"{stem}.{condition}"
                            write_frame(archive, stem, receipt, payload)
                            written += 1
                else:
                    for map_id, art_id in sorted(base_pipeline["inventory"](alternate=True)):
                        if str(art_id) not in overlays_by_art:
                            continue
                        stem = f"{map_id}-{art_id}"
                        if f"{stem}.jpg" not in previous.NameToInfo:
                            continue
                        base = previous.read(f"{stem}.jpg"), json.loads(previous.read(f"{stem}.json"))
                        receipt, payload, missing = composite(map_id, art_id, base, overlays_by_art[str(art_id)])
                        incomplete += missing
                        if receipt is not None:
                            write_frame(archive, f"{stem}.revealed", receipt, payload)
                            written += 1
            with zipfile.ZipFile(staged) as artwork:
                if len(artwork.infolist()) > 160:
                    raise ValueError("Too many phased artwork archive entries")
            if staged.stat().st_size > 16 * 1024 * 1024:
                raise ValueError("Oversized phased artwork archive")
            if not stage_only:
                path.write_bytes(staged.read_bytes())
            kind = "conditional previews" if conditional else "revealed phase frames"
            print(f"Prepared {written} {kind}. Incomplete overlay records: {incomplete}.")
            return

        with ExitStack() as stack:
            packs = [stack.enter_context(zipfile.ZipFile(VENDOR / "map-art" / f"{i}.zip")) for i in range(16)]
            candidates = {}
            for row in maps:
                map_id = row["ID"]
                links = art_links[map_id]
                if len(links) != 1 or links[0]["UiMapArtID"] not in overlays_by_art:
                    continue
                art_id = links[0]["UiMapArtID"]
                world_frame = row["System"] == "0" and row["Type"] in {"2", "3", "6"}
                adventure_frame = row["System"] == "2" and row["Type"] == "3"
                minimap_frame = row["System"] == "3" and row["Type"] == "6"
                # The base pack preserves receipts without JPEGs for filler grids.
                names = packs[int(map_id) % 16].NameToInfo
                filler_grid = f"{map_id}.json" in names and f"{map_id}.jpg" not in names
                if world_frame or adventure_frame or minimap_frame or filler_grid:
                    candidates[map_id] = art_id
            if selected_maps is not None:
                if not selected_maps <= candidates.keys():
                    raise ValueError(f"No matching overlay artwork for {sorted(selected_maps - candidates.keys())}")
                candidates = {map_id: art_id for map_id, art_id in candidates.items() if map_id in selected_maps}
            missing = {map_id: art_id for map_id, art_id in candidates.items() if not base_image(map_id, source, packs)}
            if missing:
                for row in metadata["UiMapArtTile"]:
                    if row["LayerIndex"] == "0" and row["UiMapArtID"] in missing.values():
                        read_tile(int(row["FileDataID"]))
                command = "& ./scripts/Prepare-RetailFlightMaps.ps1 -Native -Source $env:RETAIL_SOURCE -MapId "
                subprocess.run(["pwsh", "-NoProfile", "-Command", command + ",".join(missing)],
                               cwd=VENDOR.parent.parent, check=True, env={**os.environ, "RETAIL_SOURCE": str(source)})
            written = 0
            incomplete = 0
            archives = [stack.enter_context(zipfile.ZipFile(output / f"{i}.zip", "w", zipfile.ZIP_DEFLATED))
                        for i in range(BUCKETS)]
            if selected_maps is not None:
                for index, archive in enumerate(archives):
                    with zipfile.ZipFile(target / f"{index}.zip") as previous:
                        for item in previous.infolist():
                            if Path(item.filename).stem not in selected_maps:
                                archive.writestr(item, previous.read(item))
            for map_id, art_id in candidates.items():
                receipt, payload, missing = composite(map_id, art_id, base_image(map_id, source, packs),
                                                      overlays_by_art[art_id])
                incomplete += missing
                if receipt is not None:
                    write_frame(archives[int(map_id) % BUCKETS], map_id, receipt, payload)
                    written += 1
            print(f"Prepared {written} revealed Retail frames. Overlay records without complete source tiles: {incomplete}.")
    finally:
        reader.close()
    if not stage_only:
        target.mkdir(exist_ok=True)
    for index in range(BUCKETS):
        packed = output / f"{index}.zip"
        if packed.stat().st_size > 48 * 1024 * 1024:
            raise ValueError(f"Oversized revealed map archive {index}")
        if not stage_only:
            (target / packed.name).write_bytes(packed.read_bytes())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("library")
    parser.add_argument("game")
    parser.add_argument("source", type=Path)
    selection = parser.add_mutually_exclusive_group()
    selection.add_argument("--map-id", nargs="+", help="Replace selected maps in an existing set of archives")
    selection.add_argument("--alternate", action="store_true", help="Reveal the artwork in phase-art.zip")
    selection.add_argument("--conditional", action="store_true", help="Prepare conditional artwork previews")
    parser.add_argument("--stage-only", action="store_true", help="Keep the generated archives in the source directory")
    args = parser.parse_args()
    prepare(args.library, args.game, args.source.resolve(), set(args.map_id) if args.map_id else None,
            args.stage_only, args.alternate, args.conditional)
