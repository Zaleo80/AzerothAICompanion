"""Extend the Retail minimap archive with checked, display-only WMO imagery."""

import argparse
import csv
import hashlib
import io
import json
import math
from pathlib import Path
import runpy
import struct
import zipfile

from PIL import Image, ImageChops, ImageDraw

from ModelArtworkRaster import rasterize
from RetailTerrainChunks import chunks
from RetailTerrainSource import BUILD


base = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailMinimapFrames.py")))
VENDOR, FRAME_SIZE = base["VENDOR"], base["FRAME_SIZE"]
checked, digest, read_table = base["checked"], base["digest"], base["read_table"]
TEXTURES = "15807A771AAD984A8D37D3E692A866D33BDADAEF04373003DBB0E62F95E2E1DB"
AREAS = "0701A426F4A17BD755761B30D3616C533A35268B02DECCB64D2BD596D98E8E93"
RECEIPTS = {
    1009: "6B37BBEBC961EF8BBAC08C4954F3792104ACF43F2E6E9E117CD5D96EBDB893EA",
    1614: "19CAACBC1E583B261361B5BB60EE08C93A835983369DACF2F6DF392A729D05AF",
    1656: "B537E8B97A0AEC88FA53527FDAAD9D602C9C5C846F2B04E604BD711F6483C022",
    1659: "9555C67A9FDAFFF6A3759798E81F927DD52C6D38267F05CF9F883C606DB33502",
    1661: "F6BD84F9BDCC3D8EAFC2CD6A7F59BB9C2140035FA7A1C4B791CFE5D22A311C6A",
    1705: "5241E98DA8446D9FC96134BC8BE5E67F80DDB58FC81D59047D469C2A4AC7FAEF",
    1720: "6B4DFE8978B016011C3DB701EB1350C3DD34637324DFF4814C840B1553B67B09",
}
AUTHORED_PREVIEWS = {
    1371: (237, [46495, 46498, 46502, 46509, *range(46513, 46522)],
           "470AACDEF2CCDE9D3984E9F41F584ABE3F74A0A68B505631DD3210EF98DFE423"),
    1372: (238, list(range(46522, 46547)), "FAF70FED481AABF5D239A39322DE587E1F9DBEC2226000FF84FE970A645DA25B"),
    1374: (240, list(range(46570, 46588)), "6EE881781F6C9A1F827F122E5495D30BBCDCF41EFFE0978B3A320FFD8329DC69"),
    1380: (239, [*range(46591, 46613), 46614], "7EB0D9179C3B919274982CFE779139E2383E46660BF410E7B9D1C3437FBDE1DD"),
    2259: (1856, [69186, 69187, 69188], "6330861AF7B17CA68245DCDFBBB5F33466CCCCDD50F4B619FC2D06EBFC1C60E3"),
}
# The remaining tiles in this grid extend far beyond the entrance group's native mesh.
REVIEWED_GROUP_TILES = {69186: (71655, 5635883, .9806)}
DETAIL_RECEIPTS = {
    1611: "C19726D56622258A842B065EBFF4B07BE33042FFF3BD1688D280BA6A45C71580",
    1615: "E285D3EC655E2590C731783B145C427E73E9F3A8CF0C3CA68CBE743634F13DEB",
}
ROOT_DETAIL_RECEIPTS = {
    1724: "43F6F13A478066B5D2CAA80DA3E07A592CFA442A6952F898DE99842D39082EEA",
    1728: "10C4931DC3640955CCAAB424497231F878DAD4B0D6E94325EEDD625F5338F20D",
}
EXORAMAS_TERRAIN = {
    2852007: "71988D6406CBFE80DF431CD776B7F997A476ADCAA66F86BEDBF210AD3813499C",
    2863652: "FD2601E659EE203A10313F87041F5BD3AFC618CD1D57CD2A837284FDF263DA14",
    2853794: "DCC43B38C58D4ABD457C88618FF2FDD2D2B81620D20497DF8DBD3AFC0250AF55",
    2853795: "D1111C517F65E1204A8D674C9508815F209240BB726F69C1C4517E27634A57A8",
}

# The listfile numbers these legacy microdungeon tiles from 1 to 12 in row-major order.
ATUL_AMAN_ILLUSTRATION = {
    2006485: "773C97B7B2CE7C8B5CCCC11C607ECDB1FE5826DBEDC11305AA055F06BA38D5CF",
    2006497: "188D6D96E8E4CEE55E52E1CFFAD3A3C6315F79412A04D92A450F062DC4A1D1EB",
    2006500: "79DCDA3F1DE210EE2576155369EB152B78ED2F22EB941695BB78FDBB625099A7",
    2006503: "0CECE26F15FB6B41EB02429E6EFC2315E882BE5526679A87420CA89724422B96",
    2006504: "2827836153D61F18ECC6FFCB7A82D7524DC10BB40195FF4C82153631120638B2",
    2006508: "85B2398849090779C5D0C133500B01C6E2E6D827521DC7639F61AD788324CF73",
    2006511: "EA2A9D4F227DAA1F177AD286881E2F7EEBDECBAD4FB1A80F21538F350198AA79",
    2006514: "88E04AE8DDFF03FDE524BB2A54F299C277FDE848CF610C0A02625521B4256E77",
    2006517: "67FAF9E3BDC8F408676920FA3B286C33B05E362B0A8A98A0DE083D6E0B9F432C",
    2006486: "BC1B996F842912AAE76AA2F7429C4DC4D0EEEDB217BEBD906396F6814CA63C13",
    2006491: "E6A157909C432096E8ACE582024DB9208609F7BEAE781A3EBD5F2A3ED402859B",
    2006494: "23538771E2E3953FC9A02F4C3972B0231DA0D338B087FCA51E368FF51EAD8E0B",
}
ARDENWEALD_SCENARIO_ILLUSTRATION = {
    3724036: "4306C3EFCA46749B3FBC895DB3959F1DB6CB58695E35C1F1BFE39C267F2F645B",
    3724040: "39824CC383E7B041062FC2E12CF176CD5465121A9B1A3BCA5EF8F2C6CAC8984A",
    3724041: "B4451E456EC5EC74C0E4FE3DBFD300FB36B7F2DFF244704D41DDA6AB8EF3EACF",
    3724042: "BE27B30AA896FB8E832CEF8335F09D4CAF56884CC47F2AD6D530E08D1FEE734E",
    3724043: "BD3A0DB3F3C7F123D2B3DCD03FDD6C56268E9C54840986C3708216097EFB6FE5",
    3724044: "7866D089FBE4689982FA7084DD7E55C4210837BA282136F85EFBC7823BB7D92D",
    3724045: "067E2564B2F189952694719A34145C01FB7796278B8EB74E6835AAE11B7C590F",
    3724046: "34056AD43239AD1B77EA012B601CB0D36E6E52AEDEB9CD06F042F29D22FEA69D",
    3724047: "67FAF9E3BDC8F408676920FA3B286C33B05E362B0A8A98A0DE083D6E0B9F432C",
    3724037: "83AFE6EA28FA9501EB014DCD6D14179496F49E9EC111452F8C6A4A16D3EFAEC9",
    3724038: "D05DB6B4507CAB02D22CD67DE9F03F8B0282592FB05C768E047CBE3036D7CC8C",
    3724039: "A052B35333732171C1016ADD29C9C39894AB8F461F400A027216FA7B0487FEE7",
}
DARK_CITADEL_ILLUSTRATION = {
    3286933: "C5215787BFCA003C60D7D17F6080BC621DA9CD78ED7D8F335AA1D97FFAA95636",
    3286937: "EC5950393AEE628BC47D27A23EF39FAD5C166741B8310245E9644C51F4BBEBAD",
    3286938: "2113DB50B0E3DCB2FBD7F0DFFE042CE1F2D67147AD2301578CC2BEA180F0DA3B",
    3286939: "F5F449C45EB86AF74DCF215D9A656C503EAF8999851023DE792E9CC30CB680BD",
    3286940: "02E9F27F0E05A8B0FFD82092A640A54BA5616CF2F06905DAD339454064AF9CE3",
    3286941: "CA82917AB2C5C96FB54AB27C97D0009A76F5813302BDBCF3980EE827309C9F91",
    3286942: "74EEADFA8AAEE3FCFC04B9473479DF89F20F9564326BF9EEB7A1922845F86EA6",
    3286943: "AC9305B7917079998E58FF517F483755249A6EA361CC05E4FEB5149AB094B7E9",
    3286944: "67FAF9E3BDC8F408676920FA3B286C33B05E362B0A8A98A0DE083D6E0B9F432C",
    3286934: "1DD31C4F0540A47A4F85FC1BDD75FC2701CF1D1C9F0089AA2BEB6B027159E92A",
    3286935: "A3A384A0FEB961213DE6A0BAD6F6C2A59DAC8C232F4F0FFFBF7C5CC40997BD76",
    3286936: "23538771E2E3953FC9A02F4C3972B0231DA0D338B087FCA51E368FF51EAD8E0B",
}
UNLINKED_ILLUSTRATIONS = {
    1009: ("interface/worldmap/microdungeon/voldun/atul_aman_micro1", ATUL_AMAN_ILLUSTRATION),
    1611: ("interface/worldmap/npe_dungeon_c/npe_dungeon_c", DARK_CITADEL_ILLUSTRATION),
    1720: ("interface/worldmap/expansion08/covenant_ard_torghast/covenant_ard_torghast",
           ARDENWEALD_SCENARIO_ILLUSTRATION),
}
LEGACY_TORGHAST_ART = {
    1616: (1372, 26718599, "D3EE5AC07709BB9B11D7749A01ADB88FABAA4B2A7222D80ABB543E68639CADED"),
    1617: (1373, 26777921, "1DA21AD2A6306CEBF9CA328DA4FD54F9AE8C1A2575CB3772D73D30C273154A22"),
}
LEGACY_TORGHAST_GRID = "A9E71D698088284C29C72326214F8C40DAB55B8E0B86F1B8B277C50AD47049E3"
LEGACY_TORGHAST_WDT = "0E261260A17D517A8EB4E238B8901C4CC46854539491965B5A707C173EBD3351"
LEGACY_TORGHAST_ADT = "EEF3709D64BAA424A1D797DB40B2BF81B215B311BEB889539DA7B228CB0B6976"
TORGHAST_OBJECT_GRID = "0711374F82D05A14123DD89511344DC62471CFE25D1877F87C895394C66662C2"
TORGHAST_R02_RECEIPT = "7FA71F8171F5C4E1C99FE3E95EB56C619DDEAAF2A1ABE110D83B740F716FA401"
TORGHAST_R02_TILES = (
    (38, 16, 3321036, "B8329903E40D1FE82E066DEAF8784D9A33EE53819599484B2F4E3D2B2B0428CA"),
    (39, 16, 3321038, "FE8CE9A319C3855D5A1DCF9EB9FB85DF44F49813102DF19890426BE3A0339497"),
    (38, 17, 3320522, "04BEFBA8BE15617E67FF578A83CF14684DC53CC8C3312CABD3BA01BA01EA9EA6"),
    (39, 17, 3320524, "84BACA2A9EC7BA99FA5D0013946D20065EFC61C7A619288CB17CBFCFBEA1D388"),
)
ALPHA_TORGHAST_MAP = 1656
ALPHA_TORGHAST_PREFIX = "interface/worldmap/torghast/alpha_tg_r01/alpha_tg_r01"
ALPHA_TORGHAST_NAMES = "A991B80FC1B2975D5740C21FFB75768AD21A8A7DE55E4CE8BBD86E1CB83D978E"
ALPHA_TORGHAST_TILES = "CF6D5DD6C7E37DBF6DF291B0D425489BFD3768F6ABF954641FC55A90D05FC2CE"

ALPHA_WORLD_MINIMAPS = {
    1659: (
        (37, 11, 3523604, "CA58C10F18ECC2A2889891D2DB7F634A35B9BDFC64501722453142F4FD74BD58"),
        (38, 11, 3523670, "04BEFBA8BE15617E67FF578A83CF14684DC53CC8C3312CABD3BA01BA01EA9EA6"),
    ),
    1661: (
        (35, 13, 3524004, "98C70671B7AE48153FD9009F0FC47911765330D8D9B042DA3A67DDD35EDBB4F7"),
        (36, 13, 3524012, "47943394AFD44A5DC52E92960C35E93244C1011A7FEC8AB437C136CC51CDFA35"),
        (35, 14, 3524014, "0C687E8BA3967BFF86D3AD2561289A601C6A4614DC8903613CC9ED0EB749D140"),
        (36, 14, 3524016, "60EAE9CEEB93F7ADCE9477F3DC81112E6A8FA9597F7A25A68CBE6CED404A9724"),
    ),
}

TORGHAST_JT_WORLD_MINIMAP = (
    (26, 23, 2486794, "8760C8518A4C25CCA1BD7170F75F44CD4DCB18B4E5D4A114C8FEA7584D61D6C8"),
    (27, 23, 2751215, "391517A34834544ABE91BB8D83596240795CCA2C3D2C71030B07EFF9108B3C20"),
    (28, 23, 3153439, "6E92CA2A5D6DEA5D31B8DFEDDE6AD90AF8F513D4A0764CE4B0389DD2F5C695B5"),
    (26, 24, 2486779, "F9FC8B1DC81C4AAD2C3F842DAE4D32F8E20BA69C7435342C24A57638759F495A"),
    (27, 24, 2751216, "9FE35EAB973DC46BEA021D4C8319819E565407ED72B6B8F442933DC0EF61DB55"),
    (28, 24, 3153441, "DD03538B83D4014D60730E5D720D4A880837524ABB2127EAB18A2ADF116C9407"),
)
DEPRECATED_FLOOR_WORLD_MINIMAPS = {
    48177: ((27, 23, 2751215, "391517A34834544ABE91BB8D83596240795CCA2C3D2C71030B07EFF9108B3C20"),),
    48184: ((27, 23, 2751215, "391517A34834544ABE91BB8D83596240795CCA2C3D2C71030B07EFF9108B3C20"),),
    48188: (
        (20, 10, 3529663, "04BEFBA8BE15617E67FF578A83CF14684DC53CC8C3312CABD3BA01BA01EA9EA6"),
        (21, 10, 3529667, "04BEFBA8BE15617E67FF578A83CF14684DC53CC8C3312CABD3BA01BA01EA9EA6"),
        (20, 11, 3529673, "A2139DDBB452520C82F11808593D41942BF81616016C9680AE293F7BE958B143"),
        (21, 11, 3529671, "587F3855AABC16AE2E785C8020D94A63B55D87E6EB1EC83874F6798851B4732E"),
    ),
}


TERRACE_ART_HASH = "7BE1B0B1921748D8BC181BC563A96ED85BE1DCAD13CE82FB0346998BF0F8BB6B"
TERRACE_OVERLAPS = {
    61799: (2, 2964680, "EE2D0E926C7AEFA786089D70390D8A22A6D12794D1941640853081258DE1CB9C"),
    61800: (3, 2964683, "ADD70C262099E3B82EEED76C9CCE36C1782E4D01543BC8B3CA5C39D857B5C93E"),
    61803: (6, 2964690, "64907A57C9E33A4EA7D6F29125C915F747A4C9466D9F08F50B6FDCC48599E063"),
}


def model_group_mesh(folder, group):
    raw, = chunks(checked(folder / f"{group['fileId']}.wmo", group["sha256"]))["MOGP"]
    if struct.unpack_from("<I", raw, 56)[0] != group["groupId"]:
        raise ValueError("Unexpected WMO group mesh")
    return chunks(raw[68:])


def positioned_frame(row):
    half = 32 * base["TILE_YARDS"]
    west, north, east, south = (half - float(row[f"Region_{i}"]) for i in (4, 3, 1, 0))
    dx, dy = (east-west)/FRAME_SIZE[0], (south-north)/FRAME_SIZE[1]
    if min(dx, dy) <= 0 or not math.isclose(dx, dy, rel_tol=.001):
        raise ValueError("Invalid positioned map extent")
    return west, north, dx, dy


def projected_group_mask(folder, group, transform, target):
    west, north, dx, dy = target
    _, _, tx, _, ty, _, yaw, *_ = transform
    c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
    mesh = model_group_mesh(folder, group)
    vertices = [((tx+s*x+c*y-west)/dx, (ty+c*x-s*y-north)/dy)
                for x,y,_ in struct.iter_unpack("<3f", mesh["MOVT"][0])]
    footprint = Image.new("1", FRAME_SIZE)
    painter = ImageDraw.Draw(footprint)
    for indices in struct.iter_unpack("<3H", mesh["MOVI"][0]):
        painter.polygon([vertices[index] for index in indices], fill=255)
    return footprint


def shared_terrace_artwork(folder, groups, assignments, links):
    # The south platform is the only illustrated area reviewed for reuse.
    row, model, platform, _, _ = next(entry for entry in groups if entry[2]["groupId"] == 61797)
    donor_rows = [entry for entry in assignments if entry["UiMapID"] == "1610"
                  and entry["WMODoodadPlacementID"] == row["WMODoodadPlacementID"]]
    donor, = (entry for entry in donor_rows if entry["WMOGroupID"] == row["WMOGroupID"])
    link, = [entry for entry in links if entry["UiMapID"] == "1610"]
    other_groups = {61798, *TERRACE_OVERLAPS}
    if (link["UiMapArtID"] != "1367" or link["PhaseID"] != "0"
            or {int(entry["WMOGroupID"]) for entry in donor_rows} != {61797, *other_groups}
            or any(entry["MapID"] != row["MapID"] or positioned_frame(entry) != positioned_frame(donor)
                   for entry in donor_rows)):
        raise ValueError("Unverified shared terrace placement")

    target = positioned_frame(row)
    footprint = projected_group_mask(folder, platform, model["transform"], target)
    # Omit the adjoining illustrated rooms and the other shared tower.
    _, _, shared_tower, _, _ = next(entry for entry in groups if entry[2]["groupId"] == 61798)
    overlaps = [shared_tower]
    root = checked_root(folder, model)
    for group_id, (index, file_id, checksum) in TERRACE_OVERLAPS.items():
        if struct.unpack_from("<I", root["GFID"][0], index * 4)[0] != file_id:
            raise ValueError("Unverified terrace overlap model")
        overlaps.append({"groupId": group_id, "fileId": file_id, "sha256": checksum})
    for group in overlaps:
        excluded = projected_group_mask(folder, group, model["transform"], target)
        footprint = ImageChops.logical_and(footprint, ImageChops.invert(excluded))

    with zipfile.ZipFile(VENDOR / "map-art" / "10.zip") as archive:
        artwork = archive.read("1610.jpg")
        receipt = json.loads(archive.read("1610.json"))
    if (receipt["mapId"] != 1610 or receipt["artId"] != 1367 or receipt["build"] != BUILD
            or receipt["sha256"] != TERRACE_ART_HASH or digest(artwork) != TERRACE_ART_HASH):
        raise ValueError("Unverified terrace base artwork")
    west, north, dx, dy = target
    donor_west, donor_north, donor_dx, donor_dy = positioned_frame(donor)
    sx, sy = dx/donor_dx, dy/donor_dy
    ox, oy = (west-donor_west)/donor_dx, (north-donor_north)/donor_dy
    bounds = footprint.getbbox()
    if not bounds or not (0 <= sx*bounds[0]+ox <= sx*bounds[2]+ox <= FRAME_SIZE[0]
                          and 0 <= sy*bounds[1]+oy <= sy*bounds[3]+oy <= FRAME_SIZE[1]):
        raise ValueError("Shared platform lies outside the terrace artwork")
    affine = (sx, 0, ox, 0, sy, oy)
    with Image.open(io.BytesIO(artwork)) as image:
        if image.size != FRAME_SIZE:
            raise ValueError("Unexpected terrace artwork frame")
        layer = image.convert("RGBA").transform(FRAME_SIZE, Image.Transform.AFFINE, affine, Image.Resampling.BICUBIC)
    layer.putalpha(footprint.convert("L"))
    record = {"sourceMapId": 1610, "sourceArtId": 1367, "sourceArtworkSha256": TERRACE_ART_HASH,
              "sourceAssignmentId": int(donor["ID"]), "targetAssignmentId": int(row["ID"]),
              "modelGroupId": 61797, "modelPlacementId": model["placementId"],
              "excludedGroups": overlaps, "coveredPixels": footprint.histogram()[255]}
    return layer, record



TORGHAST_ILLUSTRATIONS = {
    # Map ID, art ID, object archive ID and grid cell, object and artwork hashes.
    1705: (1911, 1371, 3777376, 27, 28,
           "C790BBE095B42A35BE805468EA6D01FC6BF3BEE9AFF6F96ED9E6257FD0804A75",
           "3737F2265B3AFA2CD5D8B239D507923D8CEAB3B13155952A705B8CB3670DB836"),
    1728: (1912, 1444, 3777336, 27, 26,
           "2809235112DC58DA2E4CBB41E1C4C73112EAE5C5E2BA28B449CB937434635AB9",
           "BA54DBB46753B21C5278167E66D8D09479C43458F2CECD94BB4B5AD6C678843F"),
}


def torghast_illustration(folder, frame, assignments, links, worlds):
    map_id, art_id, adt_id, cell_x, cell_y, adt_hash, artwork_hash = TORGHAST_ILLUSTRATIONS[frame["mapId"]]
    physical_id, wdt_id = 2453, 3777022
    wdt_hash = "5C8793D772951E0BCF6853107DB66A820EC66B6556E04448C3E8A1AA5DEFF886"
    world, = (row for row in worlds if row["ID"] == str(physical_id))
    link, = [row for row in links if row["UiMapID"] == str(map_id)]
    if (world["WdtFileDataID"] != str(wdt_id) or link["UiMapArtID"] != str(art_id)
            or link["PhaseID"] != "0"):
        raise ValueError("Unexpected illustrated Torghast map identity")

    donor_rows = [row for row in assignments if row["UiMapID"] == str(map_id)]
    donors = {row["WMOGroupID"]: row for row in donor_rows}
    targets = {row["WMOGroupID"]: row for row in frame["assignment"]}
    columns = ("UiMin_0", "UiMin_1", "UiMax_0", "UiMax_1", *(f"Region_{i}" for i in range(6)))
    if (len(donor_rows) != len(donors) or len(targets) != len(frame["assignment"]) or donors.keys() != targets.keys()
            or any(donors[group]["MapID"] != str(physical_id)
                   or any(abs(float(donors[group][column]) - float(row[column])) > .005 for column in columns)
                   for group, row in targets.items())):
        raise ValueError("The Torghast illustrations do not share the reviewed frame")

    wdt = chunks(checked(folder.parent / "wmo-1705" / f"{wdt_id}.wdt", wdt_hash))
    if struct.unpack_from("<I", wdt["MAID"][0], (cell_y*64+cell_x)*32 + 4)[0] != adt_id:
        raise ValueError("Unverified Torghast illustration object archive")
    adt = chunks(checked(folder / f"{adt_id}.adt", adt_hash))
    placements = {row[1]: row for block in adt["MODF"] for row in struct.iter_unpack("<II12f4H", block)}
    correspondence = []
    if "placements" in frame:
        for model in frame["placements"]:
            peer, = {int(donors[str(group["groupId"])]["WMODoodadPlacementID"]) for group in model["groups"]}
            placed = placements[peer]
            original = model["transform"]
            # Placement IDs and doodad sets belong to each separate physical map.
            if placed[0] != original[0] or placed[2:15] != tuple(original[2:15]) or placed[16:] != tuple(original[16:]):
                raise ValueError("The Torghast model placement differs from the illustration")
            correspondence.append({"targetPlacementId": model["placementId"], "sourcePlacementId": peer,
                                   "modelFileId": model["modelFileId"], "doodadSets": [original[15], placed[15]]})
    else:
        # The Runecarver source verifies the common model. Only the illustration
        # has a readable placement, so neither map borrows the other's position.
        donor_placement, = {int(row["WMODoodadPlacementID"]) for row in donor_rows}
        if placements[donor_placement][0] != frame["modelFileId"]:
            raise ValueError("The Runecarver illustration uses a different model")
        correspondence.append({"sourcePlacementId": donor_placement, "modelFileId": frame["modelFileId"]})

    with zipfile.ZipFile(VENDOR / "map-art" / f"{map_id % 16}.zip") as archive:
        receipt = json.loads(archive.read(f"{map_id}.json"))
        if (receipt["mapId"] != map_id or receipt["artId"] != art_id or receipt["build"] != BUILD
                or receipt["sha256"] != artwork_hash or digest(archive.read(f"{map_id}.jpg")) != artwork_hash):
            raise ValueError("Unverified illustrated Torghast artwork")
    return {"mapId": map_id, "artId": art_id, "gameMapId": physical_id, "artSha256": artwork_hash,
            "wdtFileId": wdt_id, "wdtSha256": wdt_hash, "adtFileId": adt_id, "adtSha256": adt_hash,
            "modelGroups": sorted(int(group) for group in donors),
            "placements": correspondence}


def model_tile_overlap(folder, group, panel):
    mesh = model_group_mesh(folder, group)
    x0, y0, *_ = group["bounds"]
    points = [(2*(x-x0), panel.height-2*(y-y0)) for x,y,_ in struct.iter_unpack("<3f", mesh["MOVT"][0])]
    footprint = Image.new("1", panel.size)
    painter = ImageDraw.Draw(footprint)
    for indices in struct.iter_unpack("<3H", mesh["MOVI"][0]):
        painter.polygon([points[index] for index in indices], fill=255)
    actual = panel.getchannel("A").point(lambda value: 255 if value > 64 else 0).convert("1")
    union = ImageChops.logical_or(actual, footprint).histogram()[255]
    return ImageChops.logical_and(actual, footprint).histogram()[255] / union if union else 0


def model_tile_panel(folder, group, expected):
    tiles = group["tiles"]
    if sorted([tile["row"]["ID"] for tile in tiles] + [tile["ID"] for tile in group["missing"]]) != sorted(expected):
        raise ValueError(f"Incomplete WMO tile inventory for {group['groupId']}")
    if not tiles:
        return None, "Missing tile data"
    missing = group["missing"]
    if missing:
        if any(expected[tile["ID"]] != tile for tile in missing):
            raise ValueError("Mismatched missing WMO tile record")
        min_x, min_y, _, max_x, max_y, _ = group["bounds"]
        # The tile grid can extend beyond the model. A missing tile inside
        # the footprint still prevents use of the group.
        if any(256*int(tile["BlockX"]) < 2*(max_x-min_x) and
               256*int(tile["BlockY"]) < 2*(max_y-min_y) for tile in missing):
            return None, "Missing tile data"
    parts = []
    for tile in tiles:
        row = tile["row"]
        if expected[row["ID"]] != row:
            raise ValueError("Mismatched WMO tile record")
        x, y = (int(row[key]) * 256 for key in ("BlockX", "BlockY"))
        raw = checked(folder / f"{row['FileDataID']}.blp", tile["sha256"])
        with Image.open(io.BytesIO(raw)) as im:
            if im.format != "BLP" or list(im.size) != tile["size"] or not all(0 < n <= 256 for n in im.size):
                raise ValueError("Unexpected WMO texture")
            parts.append((x, y, im.convert("RGBA")))
    if len({(x,y) for x,y,_ in parts}) != len(parts):
        raise ValueError("Duplicate WMO texture placement")
    width = max(x + im.width for x,_,im in parts)
    height = max(y + im.height for _,y,im in parts)
    if width > 4096 or height > 4096:
        raise ValueError("Oversized WMO group")
    panel = Image.new("RGBA", (width, height))
    for x, y, image in parts:
        panel.alpha_composite(image, (x, height - y - image.height))
    if missing and (width < math.ceil(2*(max_x-min_x)) or height < math.ceil(2*(max_y-min_y))
                    or model_tile_overlap(folder, group, panel) < .93):
        return None, "Available tiles do not cover the model footprint"
    return panel, None


def checked_root(folder, model):
    root = chunks(checked(folder / f"{model['modelFileId']}.wmo", model["modelHash"]))
    if struct.unpack_from("<I", root["MOHD"][0], 32)[0] != model["modelId"]:
        raise ValueError("WMO model identity mismatch")
    return root


def checked_group_header(folder, root, group):
    number = group["groupNumber"]
    if struct.unpack_from("<I", root["GFID"][0], number * 4)[0] != group["fileId"]:
        raise ValueError("WMO group FileDataID mismatch")
    header = chunks(checked(folder / f"{group['fileId']}.wmo", group["sha256"]))["MOGP"][0]
    if (struct.unpack_from("<I", header, 56)[0] != group["groupId"]
            or list(struct.unpack_from("<6f", header, 12)) != group["bounds"]):
        raise ValueError("WMO group metadata mismatch")


def checked_group_panel(folder, root, model_id, group, texture_rows):
    checked_group_header(folder, root, group)
    return model_tile_panel(folder, group, texture_rows.get((model_id, group["groupNumber"]), {}))


def checked_groups(folder, frame, rows, texture_rows):
    assignments = {(int(row["WMODoodadPlacementID"]), int(row["WMOGroupID"])): row for row in rows}
    actual_groups = [(model["placementId"], group["groupId"]) for model in frame["placements"] for group in model["groups"]]
    missing_groups = [(model["placementId"], group_id) for model in frame["placements"]
                      for group_id in model.get("missingGroupIds", [])]
    covered_groups = actual_groups + missing_groups
    if len(assignments) != len(rows) or len(covered_groups) != len(rows) or set(covered_groups) != assignments.keys():
        raise ValueError("WMO group identities disagree with map assignments")
    wdt = checked(folder / f"{frame['wdtFileId']}.wdt", frame["wdtHash"])
    maid, = chunks(wdt)["MAID"]
    for model in frame["placements"]:
        key, placement, *_ = model["transform"]
        if key != model["modelFileId"] or placement != model["placementId"] or not model["adtSources"]:
            raise ValueError("Unverified WMO placement")
        for x,y,file_id,sha256 in model["adtSources"]:
            if not (0 <= x < 64 and 0 <= y < 64) or file_id not in struct.unpack_from("<3I", maid, (y*64+x)*32)[1:]:
                raise ValueError("WMO placement does not match the WDT")
            adt = chunks(checked(folder / f"{file_id}.adt", sha256))
            if not any(tuple(model["transform"]) == rec for block in adt["MODF"]
                       for rec in struct.iter_unpack("<II12f4H", block)):
                raise ValueError("WMO placement does not match the ADT")
        root = checked_root(folder, model)
        missing_groups = model.get("missingGroupIds", [])
        group_count = struct.unpack_from("<I", root["MOHD"][0], 4)[0]
        unassigned = model.get("unassignedGroups", [])
        if missing_groups:
            native_groups = model["groups"] + unassigned
            if (len(native_groups) != group_count
                    or {group["groupNumber"] for group in native_groups} != set(range(group_count))
                    or {group["groupId"] for group in native_groups}.intersection(missing_groups)):
                raise ValueError("Missing groups require inspection of the complete placed model")
            for group in unassigned:
                checked_group_header(folder, root, group)
        elif unassigned:
            raise ValueError("Unassigned groups require a missing assignment")
        for group in model["groups"]:
            panel, reason = checked_group_panel(folder, root, model["modelId"], group, texture_rows)
            yield assignments[(placement, group["groupId"])], model, group, panel, reason
        for group_id in missing_groups:
            yield assignments[(placement, group_id)], model, {"groupId": group_id}, None, "Group absent from the placed model"


def checked_root_groups(folder, model, rows, texture_rows, area_rows):
    assignments = {int(row["WMOGroupID"]): row for row in rows}
    groups = model["groups"]
    if len(assignments) != len(rows) or len(groups) != len(rows) or {g["groupId"] for g in groups} != assignments.keys():
        raise ValueError("WMO root details disagree with map assignments")
    root = checked_root(folder, model)
    for group in groups:
        group_id = group["groupId"]
        identities = [row for row in area_rows if int(row["WMOGroupID"]) == group_id]
        if {int(row["WMOID"]) for row in identities} != {model["modelId"]}:
            raise ValueError("WMO group does not identify a unique source model")
        panel, reason = checked_group_panel(folder, root, model["modelId"], group, texture_rows)
        yield assignments[group_id], model, group, panel, reason


def project_panel(panel, bounds, transform, frame, rotation, size=FRAME_SIZE):
    min_x, min_y, *_ = bounds
    tx, ty = transform[2], transform[4]
    west, north, step_x, step_y = frame
    c, s = rotation
    x, y = west-tx, north-ty
    # Model textures are authored bottom-up at two pixels per local yard.
    affine = (2*s*step_x, 2*c*step_y, 2*(s*x+c*y-min_x),
              -2*c*step_x, 2*s*step_y, panel.height-2*(c*x-s*y-min_y))
    return panel.transform(size, Image.Transform.AFFINE, affine, Image.Resampling.BICUBIC)


def reviewed_group_panel(folder, assignment_id, group):
    group_id, file_id, expected_overlap = REVIEWED_GROUP_TILES[assignment_id]
    tile, = (item for item in group["tiles"] if int(item["row"]["FileDataID"]) == file_id)
    row = tile["row"]
    if group["groupId"] != group_id or (row["BlockX"], row["BlockY"]) != ("0", "0"):
        raise ValueError(f"Unexpected reviewed minimap tile {file_id}")
    panel, _ = model_tile_panel(folder, group | {"tiles": [tile], "missing": []}, {row["ID"]: row})
    overlap = round(model_tile_overlap(folder, group, panel), 4)
    if overlap != expected_overlap:
        raise ValueError(f"Reviewed minimap tile {file_id} no longer matches its model footprint")
    return panel, {"assignmentId": assignment_id, "modelGroupId": group_id, "fileDataId": file_id,
                   "silhouetteOverlap": overlap}



def render(folder, frame, rows, texture_rows, *, capture_models=False, quality=92, padding=0):
    positions = [tuple(float(row[f"Region_{i}"]) for i in (4,3,1,0)) for row in rows]
    reference = positions[0]
    if any(any(abs(a-b) > .005 for a,b in zip(reference, other)) for other in positions):
        raise ValueError("WMO assignments do not share a display frame")
    half = 32 * base["TILE_YARDS"]
    west, north, east, south = (half - edge for edge in reference)
    step_x, step_y = (east-west)/FRAME_SIZE[0], (south-north)/FRAME_SIZE[1]
    if not (step_x > 0 and step_y > 0 and math.isclose(step_x, step_y, rel_tol=.001)):
        raise ValueError("Invalid WMO map extent")
    size = tuple(edge + 2 * padding for edge in FRAME_SIZE)
    west, north = west - step_x * padding, north - step_y * padding
    canvas = Image.new("RGBA", size, (19,23,23,255))
    model_layer = Image.new("RGBA", size) if capture_models else None
    drawn, omitted, outside_tiles, reviewed_tiles = [], [], [], []
    for row, model, group, panel, reason in checked_groups(folder, frame, rows, texture_rows):
        _, placement, tx, _, ty, pitch, yaw, roll, *tail = model["transform"]
        if pitch != 0 or roll != 0 or not math.isfinite(yaw) or tail[-1] != 1024:
            raise ValueError("Unsupported WMO transform")
        cardinal = round(yaw / 90) * 90
        group_id = group["groupId"]
        assignment_id = int(row["ID"])
        if panel is not None and assignment_id in REVIEWED_GROUP_TILES:
            panel, evidence = reviewed_group_panel(folder, assignment_id, group)
            reviewed_tiles.append(evidence)
        if panel is None:
            omitted.append([placement, group_id, reason])
            continue
        min_x, min_y, _, max_x, max_y, _ = group["bounds"]
        alpha = panel.getchannel("A").point(lambda value: 255 if value > 64 else 0).getbbox()
        if not alpha or alpha[2] > 2*(max_x-min_x)+4 or panel.height-alpha[1] > 2*(max_y-min_y)+4:
            omitted.append([placement, group_id, "Texture footprint exceeds the reviewed scale"])
            continue
        if abs(yaw - cardinal) <= .001:
            c, s = (round(fn(math.radians(cardinal))) for fn in (math.cos, math.sin))
        else:
            c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
        image = project_panel(panel, group["bounds"], model["transform"], (west, north, step_x, step_y), (c, s), size)
        if image.getchannel("A").getbbox():
            canvas.alpha_composite(image)
            if model_layer is not None:
                model_layer.alpha_composite(image)
            drawn.append([placement, group_id])
            if group["missing"]:
                outside_tiles.append({"modelPlacementId": placement, "modelGroupId": group_id,
                                      "fileDataIds": [int(tile["FileDataID"]) for tile in group["missing"]]})
        else:
            omitted.append([placement, group_id, "Outside the assigned frame"])
    if not drawn:
        raise ValueError("No visible model artwork")
    buffer = io.BytesIO()
    canvas.convert("RGB").save(buffer, "JPEG", quality=quality, optimize=True)
    return buffer.getvalue(), drawn, omitted, outside_tiles, model_layer, reviewed_tiles


def torghast_entrance_overview(folder, frame, rows, texture_rows):
    padding = 200
    _, drawn, omitted, _, layer, _ = render(folder, frame, rows, texture_rows,
                                           capture_models=True, padding=padding)
    width, height = FRAME_SIZE
    bounds = layer.getchannel("A").getbbox()
    if (drawn != frame["drawnGroups"] or omitted != frame["omittedGroups"]
            or not bounds or not (0 < bounds[0] < bounds[2] < layer.width
                                  and 0 < bounds[1] < bounds[3] < layer.height)):
        raise ValueError("Unexpected Torghast Entrance artwork bounds")
    viewport = (padding, padding, padding + width, padding + height)
    opacity = layer.getchannel("A").point(lambda value: 255 if value > 64 else 0)
    outside = opacity.histogram()[255] - opacity.crop(viewport).histogram()[255]
    if outside < 4000:
        raise ValueError("Torghast Entrance artwork outside the client frame is incomplete")

    image = layer.crop(bounds)
    image.thumbnail((width - 36, height - 36), Image.Resampling.LANCZOS)
    picture = Image.new("RGBA", FRAME_SIZE, (19, 23, 23, 255))
    picture.alpha_composite(image, ((width - image.width) // 2, (height - image.height) // 2))
    encoded = io.BytesIO()
    picture.convert("RGB").save(encoded, "JPEG", quality=94, optimize=True)
    payload = encoded.getvalue()
    receipt = frame | {"terrainAreaId": 10472, "positioned": False, "sha256": digest(payload),
                       "clientViewport": viewport, "artworkBounds": bounds, "pixelsOutsideViewport": outside}
    return receipt, payload


def torghast_test_floor_fragment(source, assignments, worlds, links, texture_rows, sources):
    folder = source / "wmo-1658"
    frame = json.loads(checked(folder / "partial-placement-review.json", TORGHAST_R02_RECEIPT))
    rows = [row for row in assignments if row["UiMapID"] == "1658"]
    placed = [row for row in rows if row["WMODoodadPlacementID"] == "29171388"]
    world, = (row for row in worlds if row["ID"] == "2162")
    if (frame["mapId"] != 1658 or frame["build"] != BUILD or frame["assignment"] != rows or len(rows) != 148
            or [(row["ID"], row["WMOGroupID"]) for row in placed] != [("50137", "61885"), ("50163", "62977")]
            or any(row["MapID"] != "2162" for row in rows) or any(row["UiMapID"] == "1658" for row in links)
            or world["WdtFileDataID"] != "2461919" or frame["wdtFileId"] != 2461919):
        raise ValueError("Unexpected identity for the legacy Torghast floor fragment")

    wdt = checked(folder / "2461919.wdt", frame["wdtHash"])
    grid, = chunks(wdt)["MAID"]
    tiles = folder / "verified-floor-fragment"
    terrain = Image.new("RGBA", (1024, 1024))
    for x, y, file_id, checksum in TORGHAST_R02_TILES:
        if struct.unpack_from("<I", grid, (y * 64 + x) * 32 + 28) != (file_id,):
            raise ValueError("Unexpected legacy Torghast terrain tile")
        with Image.open(io.BytesIO(checked(tiles / f"{file_id}.blp", checksum))) as image:
            if image.format != "BLP" or image.size != (512, 512):
                raise ValueError("Unexpected legacy Torghast terrain tile dimensions")
            terrain.alpha_composite(base["painted_minimap_layer"](image.convert("RGBA")),
                                    ((x - 38) * 512, (y - 16) * 512))

    anchor, = [entry for entry in checked_groups(folder, frame, placed, texture_rows) if entry[0]["ID"] == "50137"]
    assignment, model, group, panel, _ = anchor
    if panel is None or model_tile_overlap(folder, group, panel) < .9:
        raise ValueError("Unverified legacy Torghast model tile")
    yards = base["TILE_YARDS"]
    yaw = math.radians(model["transform"][6])
    model_layer = project_panel(panel, group["bounds"], model["transform"],
                                (38 * yards, 16 * yards, yards / 512, yards / 512),
                                (math.cos(yaw), math.sin(yaw)), terrain.size)
    paint = terrain.convert("L").point(lambda value: 255 if value > 24 else 0, "1")
    solid = model_layer.getchannel("A").point(lambda value: 255 if value > 192 else 0, "1")
    shared = ImageChops.logical_and(paint, solid)
    count = shared.histogram()[255]
    errors = ImageChops.difference(terrain.convert("RGB"), model_layer.convert("RGB")).split()
    histogram = ImageChops.lighter(ImageChops.lighter(errors[0], errors[1]), errors[2]).histogram(mask=shared.convert("L"))
    if count < 300 or count < .95 * solid.histogram()[255] or sum(histogram[:17]) < count / 2:
        raise ValueError("Legacy Torghast tiles do not align with the verified model")

    image = terrain.crop(paint.getbbox())
    image.thumbnail((FRAME_SIZE[0] - 36, FRAME_SIZE[1] - 36), Image.Resampling.LANCZOS)
    canvas = Image.new("RGBA", FRAME_SIZE, (19, 23, 23, 255))
    canvas.alpha_composite(image, ((canvas.width - image.width) // 2, (canvas.height - image.height) // 2))
    encoded = io.BytesIO()
    canvas.convert("RGB").save(encoded, "JPEG", quality=94, optimize=True)
    payload = encoded.getvalue()
    receipt = {"mapId": 1658, "terrainAreaId": 10472, "build": BUILD, "gameMapId": 2162,
               "wdtFileId": 2461919, "wdtSha256": frame["wdtHash"], "positioned": False, "sha256": digest(payload),
               "assignmentId": int(assignment["ID"]), "modelGroupId": group["groupId"],
               "modelPlacementId": model["placementId"], "placement": model,
               "assignment": assignment, "sourceReviewSha256": TORGHAST_R02_RECEIPT,
               "worldMinimapTiles": TORGHAST_R02_TILES, "matchedModelPixels": count, "sources": sources}
    return receipt, payload


def review_positioned_detail(folder, entry, included_file_id=None):
    row, model, group, panel, _ = entry
    if panel is None:
        raise ValueError("Missing positioned minimap texture")
    if included_file_id is not None:
        tile, = [item["row"] for item in group["tiles"] if item["row"]["FileDataID"] == str(included_file_id)]
        if (tile["BlockX"], tile["BlockY"]) != ("0", "0") or panel.size != (512, 512):
            raise ValueError("Unexpected positioned minimap tile grid")
        # Other tiles in this group do not match the physical room footprint.
        room = Image.new("RGBA", panel.size)
        room.paste(panel.crop((0, 256, 256, 512)), (0, 256))
        panel = room
    _, _, tx, _, ty, pitch, yaw, roll, x1, _, y1, x2, _, y2, *tail = model["transform"]
    if pitch != 0 or roll != 0 or not math.isfinite(yaw) or tail[-1] != 1024:
        raise ValueError("Unsupported positioned minimap transform")
    c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
    root = checked_root(folder, model)
    left, bottom, _, right, top, _ = struct.unpack_from("<6f", root["MOHD"][0], 36)
    corners = [(tx + s*x + c*y, ty + c*x - s*y) for x in (left, right) for y in (bottom, top)]
    bound = tuple(fn(point[axis] for point in corners) for fn in (min, max) for axis in (0, 1))
    if any(abs(actual - published) > .01 for actual, published in zip(bound, (x1, y1, x2, y2))):
        raise ValueError("Minimap transform disagrees with the placed model bounds")

    overlap = model_tile_overlap(folder, group, panel)
    if overlap < .95:
        raise ValueError("Minimap texture disagrees with the reviewed native scale")

    layer = project_panel(panel, group["bounds"], model["transform"], positioned_frame(row), (c, s))
    if not layer.getbbox():
        raise ValueError("Positioned minimap is outside the assigned frame")
    return layer, round(overlap, 3)




def render_runecarver_model(folder, frame, groups):
    root = checked_root(folder, frame)
    left, bottom, _, right, top, _ = struct.unpack_from("<6f", root["MOHD"][0], 36)
    x0, y0 = math.floor(2*left), math.ceil(2*top)
    size = (math.ceil(2*right)-x0, y0-math.floor(2*bottom))
    if not all(0 < edge <= 4096 for edge in size):
        raise ValueError("Invalid Runecarver model envelope")
    canvas = Image.new("RGBA", size)
    masks = []
    for _, model, group, panel, _ in groups:
        if model is not frame or panel is None:
            raise ValueError("The Runecarver groups must share a single source model")
        min_x, min_y, *_ = group["bounds"]
        placement = (1, 0, x0-2*min_x, 0, 1, 2*min_y+panel.height-y0)
        layer = panel.transform(size, Image.Transform.AFFINE, placement, Image.Resampling.BICUBIC)
        mask = layer.getchannel("A").point(lambda value: 255 if value > 64 else 0)
        if not mask.getbbox():
            raise ValueError("Runecarver texture has no model-local artwork")
        masks.append(mask)
        canvas.alpha_composite(layer)
    center, ring = masks
    overlap = ImageChops.darker(center, ring).histogram()[255]
    if overlap > .03 * center.histogram()[255]:
        raise ValueError("Runecarver artwork no longer matches the reviewed model layout")
    image = canvas.crop(canvas.getchannel("A").getbbox())
    image.thumbnail((FRAME_SIZE[0]-16, FRAME_SIZE[1]-16), Image.Resampling.LANCZOS)
    output = Image.new("RGBA", FRAME_SIZE, (19, 23, 23, 255))
    output.alpha_composite(image, ((output.width-image.width)//2, (output.height-image.height)//2))
    encoded = io.BytesIO()
    output.convert("RGB").save(encoded, "JPEG", quality=94, optimize=True)
    return encoded.getvalue(), overlap


def render_details(groups):
    for row, _, group, panel, _ in groups:
        if panel is None or not (bounds := panel.getchannel("A").getbbox()):
            continue
        image = panel.crop(bounds)
        image.thumbnail((512, 512), Image.Resampling.LANCZOS)
        canvas = Image.new("RGBA", (512, 512), (19, 23, 23, 255))
        canvas.alpha_composite(image, ((512-image.width)//2, (512-image.height)//2))
        buffer = io.BytesIO()
        canvas.convert("RGB").save(buffer, "JPEG", quality=95)
        yield {
            "assignmentId": int(row["ID"]), "gameMapId": int(row["MapID"]),
            "modelGroupId": group["groupId"], "modelPlacementId": int(row["WMODoodadPlacementID"]),
            "assignment": row, "crop": bounds, "group": group,
        }, buffer.getvalue()


def unlinked_illustration(folder, frame, sources):
    prefix, textures = UNLINKED_ILLUSTRATIONS[frame["mapId"]]
    canvas = Image.new("RGB", (1024, 768))
    tiles = []
    for index, (file_id, checksum) in enumerate(textures.items()):
        column, row = index % 4, index // 4
        path = folder / f"{file_id}.blp"
        with Image.open(io.BytesIO(checked(path, checksum))) as image:
            if image.size != (256, 256):
                raise ValueError(f"Unexpected illustration tile dimensions for {file_id}")
            canvas.paste(image.convert("RGB"), (column * 256, row * 256))
        tiles.append({
            "fileDataId": file_id, "sha256": checksum, "column": column, "row": row,
            "path": f"{prefix}{index + 1}.blp",
        })
    encoded = io.BytesIO()
    canvas.crop((0, 0, *FRAME_SIZE)).save(encoded, "JPEG", quality=94, optimize=True)
    jpeg = encoded.getvalue()
    receipt = {key: frame[key] for key in ("mapId", "build", "wdtFileId", "gameMapId", "modelAssignmentIds")}
    receipt.update(sha256=digest(jpeg), assignment=frame["assignment"], sources=sources,
                   tiles=tiles, sourceProduct="wow", namesSource="https://github.com/wowdev/wow-listfile")
    if frame["mapId"] == 1611:
        receipt["unlinkedArtId"] = 1368
    return receipt, jpeg


def write_illustration(archive, illustration, image):
    map_id = illustration["mapId"]
    archive.writestr(zipfile.ZipInfo(f"{map_id}-illustration.json"),
                     json.dumps(illustration, separators=(",", ":")), zipfile.ZIP_DEFLATED)
    archive.writestr(zipfile.ZipInfo(f"{map_id}-illustration.jpg"), image)


def archived_torghast_tiles(folder, grid, grid_hash):
    if [(row, column) for row, column, _ in grid] != [(row, column) for row in range(10) for column in range(15)]:
        raise ValueError("Incomplete archived Torghast illustration")
    canvas = Image.new("RGB", (3840, 2560))
    combined = hashlib.sha256()
    evidence = []
    for row, column, file_id in grid:
        raw = (folder / f"{file_id}.blp").read_bytes()
        checksum = hashlib.sha256(raw).digest()
        combined.update(checksum)
        with Image.open(io.BytesIO(raw)) as image:
            if image.format != "BLP" or image.size != (256, 256):
                raise ValueError(f"Unexpected legacy Torghast tile {file_id}")
            canvas.paste(image.convert("RGB"), (column * 256, row * 256))
        evidence.append([row, column, file_id, checksum.hex().upper()])
    if combined.hexdigest().upper() != grid_hash:
        raise ValueError("Unexpected archived Torghast tile hashes")
    return canvas, evidence


def encode_torghast_illustration(canvas):
    encoded = io.BytesIO()
    canvas.resize((1920, 1280), Image.Resampling.LANCZOS).save(encoded, "JPEG", quality=94, optimize=True)
    return encoded.getvalue()


def floor_artwork_mask(image, includes_floor):
    # Exclude the painted border and classify only pixels inside the map field.
    field = image.convert("RGB").crop((90, 37, 912, 631))
    mask = Image.new("L", field.size)
    mask.putdata(bytes(255 if includes_floor(r, g, b) else 0 for r, g, b in field.getdata()))
    return mask.convert("1")


def alpha_torghast_illustration(source, frame, minimap):
    folder = source / "legacy-torghast" / "alpha-tg-r01"
    filenames = checked(folder / "listfile.csv", ALPHA_TORGHAST_NAMES).decode("ascii").splitlines()
    grid = []
    for index, line in enumerate(filenames):
        file_id, name = line.split(";")
        if name != f"{ALPHA_TORGHAST_PREFIX}{index + 1}.blp":
            raise ValueError("Unexpected Alpha_TG_R01 tile name")
        row, column = divmod(index, 15)
        grid.append((row, column, int(file_id)))
    canvas, tiles = archived_torghast_tiles(folder, grid, ALPHA_TORGHAST_TILES)
    if frame["gameMapId"] != 2162 or frame["wdtFileId"] != 2461919:
        raise ValueError("Unexpected Alpha_TG_R01 world identity")
    # The art has no remaining UiMapArt link. Check it in the exact assigned map
    # frame against the independently positioned native minimap, without fitting it.
    painted = floor_artwork_mask(canvas.resize(FRAME_SIZE, Image.Resampling.LANCZOS),
                                 lambda r, g, b: g > 34 and r - g < 12 and b > r - 12)
    with Image.open(io.BytesIO(minimap)) as image:
        native = floor_artwork_mask(image, lambda r, g, b: max(abs(r - 19), abs(g - 23), abs(b - 23)) > 18)
    union = ImageChops.logical_or(painted, native).histogram()[255]
    overlap = ImageChops.logical_and(painted, native).histogram()[255] / union if union else 0
    if overlap < .88:
        raise ValueError("Alpha_TG_R01 artwork disagrees with the verified map frame")
    jpeg = encode_torghast_illustration(canvas)
    receipt = {key: frame[key] for key in ("mapId", "build", "wdtFileId", "wdtHash", "gameMapId",
                                          "modelAssignmentIds", "sources")}
    receipt.update(sha256=digest(jpeg), tiles=tiles, sourceProduct="wow",
                   namesSource="https://github.com/wowdev/wow-listfile/releases/tag/202612280032",
                   namesSelectionSha256=ALPHA_TORGHAST_NAMES, minimapSha256=frame["sha256"],
                   footprintOverlap=round(overlap, 4))
    return receipt, jpeg


def deprecated_floor_world_minimaps(source, rows, sources):
    selected = {int(row["ID"]): row for row in rows if int(row["ID"]) in DEPRECATED_FLOOR_WORLD_MINIMAPS}
    keys = ("Region_0", "Region_1", "Region_3", "Region_4")
    distinct_frames = {tuple(row[key] for key in keys) for row in rows}
    if (selected.keys() != DEPRECATED_FLOOR_WORLD_MINIMAPS.keys() or len(distinct_frames) != len(selected)
            or {tuple(row[key] for key in keys) for row in selected.values()} != distinct_frames):
        raise ValueError("Unverified set of deprecated floor minimap frames")
    for assignment_id, row in selected.items():
        if (row["UiMapID"] != "1615" or row["MapID"] != "2162"
                or tuple(row[k] for k in ("UiMin_0", "UiMin_1", "UiMax_0", "UiMax_1")) != ("0", "0", "1", "1")):
            raise ValueError("Unexpected assignment for the deprecated Torghast floor")
        terrain = {"wdtFileId": 2461919, "wdtHash": LEGACY_TORGHAST_WDT,
                   "tiles": DEPRECATED_FLOOR_WORLD_MINIMAPS[assignment_id]}
        picture = base["render"](source / "legacy-wdt-art-review", terrain, row)
        group_id = int(row["WMOGroupID"])
        model_id = int(row["WMODoodadPlacementID"])
        receipt = {"mapId": 1615, "gameMapId": 2162, "build": BUILD, "sha256": digest(picture),
                   "modelGroupId": group_id or None, "modelPlacementId": model_id if group_id else None,
                   "assignmentId": assignment_id, "assignment": row, "positioned": True,
                   "sourceProduct": "wow", "sources": sources, **terrain}
        yield f"1615-positioned-{assignment_id}", receipt, picture


def combine_torghast_minimaps(folder, frame, row, model_layer, tiles):
    map_id = frame["mapId"]
    if frame["gameMapId"] != 2162 or frame["wdtFileId"] != 2461919:
        raise ValueError("Unexpected Torghast minimap source world")
    wdt_source = {"wdtFileId": 2461919, "wdtHash": LEGACY_TORGHAST_WDT, "tiles": tiles}
    terrain = base["render"](folder, wdt_source, row, artwork_layer=True)
    terrain_silhouette = terrain.convert("L").point(lambda value: 255 if value > 24 else 0, "1")
    model_silhouette = model_layer.getchannel("A").point(lambda value: 255 if value > 192 else 0, "1")
    shared = ImageChops.logical_and(terrain_silhouette, model_silhouette)
    count = shared.histogram()[255]
    opaque = model_silhouette.histogram()[255]
    coverage = count / opaque if opaque else 0
    differences = ImageChops.difference(terrain.convert("RGB"), model_layer.convert("RGB"))
    red, green, blue = differences.split()
    error = ImageChops.lighter(ImageChops.lighter(red, green), blue).histogram(mask=shared.convert("L"))
    middle = next((value for value in range(25) if sum(error[:value + 1]) >= count / 2), None)
    if count < 6000 or coverage < .60 or middle is None:
        raise ValueError(f"World minimap does not align with the verified model textures on {map_id}")

    canvas = Image.new("RGBA", FRAME_SIZE, (19, 23, 23, 255))
    canvas.alpha_composite(model_layer)
    canvas.alpha_composite(terrain)
    encoded = io.BytesIO()
    canvas.convert("RGB").save(encoded, "JPEG", quality=94, optimize=True)
    picture = encoded.getvalue()
    receipt = {key: frame[key] for key in ("mapId", "build", "wdtFileId", "wdtHash", "gameMapId",
                                          "modelAssignmentIds", "sources")}
    receipt.update(sha256=digest(picture), sourceProduct="wow", worldMinimapTiles=wdt_source["tiles"],
                   modelMinimapSha256=frame["sha256"], matchedModelPixels=count,
                   overlapOfOpaqueModelPixels=round(coverage, 4), medianSharedPixelError=middle)
    return receipt, picture


def legacy_torghast_illustrations(source, assignments, worlds, links, sources):
    folder = source / "legacy-torghast"
    world, = (row for row in worlds if row["ID"] == "2162")
    wdt = chunks(checked(source / "wmo-1705" / "2461919.wdt", LEGACY_TORGHAST_WDT))
    maid, = wdt["MAID"]
    _, adt_file = struct.unpack_from("<2I", maid, (24 * 64 + 23) * 32)
    if world["WdtFileDataID"] != "2461919" or adt_file != 2461799:
        raise ValueError("Unexpected legacy Torghast terrain grid")
    adt = chunks(checked(folder / f"{adt_file}.adt", LEGACY_TORGHAST_ADT))
    placements = {row[1]: row for block in adt["MODF"] for row in struct.iter_unpack("<II12f4H", block)}
    data = checked(folder / "UiMapArtTile.csv", LEGACY_TORGHAST_GRID)
    tiles = list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))
    tile_source = {"url": f"https://wago.tools/db2/UiMapArtTile/csv?build={BUILD}", "sha256": LEGACY_TORGHAST_GRID}
    for map_id, (art_id, placement_id, grid_hash) in LEGACY_TORGHAST_ART.items():
        rows = [row for row in assignments if row["UiMapID"] == str(map_id)]
        if (len(rows) != 9 or {int(row["WMOGroupID"]) for row in rows} != set(range(62732, 62741))
                or any(row["MapID"] != "2162" or row["WMODoodadPlacementID"] != str(placement_id)
                       or positioned_frame(row) != positioned_frame(rows[0]) for row in rows)
                or any(row["UiMapID"] == str(map_id) or row["UiMapArtID"] == str(art_id) for row in links)):
            raise ValueError(f"Unverified legacy Torghast floor {map_id}")
        placement = placements[placement_id]
        if placement[0] != 3078572 or placement[5:8] != (0, 0, 0) or placement[-1] != 1024:
            raise ValueError(f"Unexpected legacy Torghast placement {placement_id}")
        grid = sorted((int(row["RowIndex"]), int(row["ColIndex"]), int(row["FileDataID"]))
                      for row in tiles if row["UiMapArtID"] == str(art_id) and row["LayerIndex"] == "0")
        canvas, evidence = archived_torghast_tiles(folder, grid, grid_hash)
        jpeg = encode_torghast_illustration(canvas)
        # The archived drawings match the placed rooms and corridors within each
        # viewport. Some geometry beyond the illustrated east end changed later.
        yield {
            "mapId": map_id, "build": BUILD, "wdtFileId": 2461919, "gameMapId": 2162,
            "modelAssignmentIds": sorted(int(row["ID"]) for row in rows), "assignment": rows,
            "sha256": digest(jpeg), "unlinkedArtId": art_id, "tiles": evidence, "sources": [*sources, tile_source],
            "wdtSha256": LEGACY_TORGHAST_WDT, "adtFileId": adt_file, "adtSha256": LEGACY_TORGHAST_ADT,
            "placement": placement,
        }, jpeg


def torghast_object_placements(source):
    wdt = chunks(checked(source / "wmo-1705" / "2461919.wdt", LEGACY_TORGHAST_WDT))
    maid, = wdt["MAID"]
    files = sorted({file_id for cell in struct.iter_unpack("<8I", maid) for file_id in cell[1:3] if file_id})
    folder = source / "torghast-remaining-placement-review"
    combined = hashlib.sha256()
    placements = set()
    for file_id in files:
        raw = (folder / f"{file_id}.adt").read_bytes()
        combined.update(struct.pack("<I", file_id))
        combined.update(hashlib.sha256(raw).digest())
        if raw:
            for block in chunks(raw)["MODF"]:
                placements.update(row[1] for row in struct.iter_unpack("<II12f4H", block))
    if combined.hexdigest().upper() != TORGHAST_OBJECT_GRID:
        raise ValueError("Unverified Torghast object grid")
    return placements, len(files)


def exoramas_exterior(folder, frame, assignments, worlds, area_rows):
    folder /= "maldraxxus-placed-art"
    parent, = (row for row in assignments if row["UiMapID"] == "1536")
    world, = (row for row in worlds if row["ID"] == parent["MapID"])
    if parent["ID"] != "47601" or world["ID"] != "2222" or world["WdtFileDataID"] != "2852007":
        raise ValueError("Unverified Maldraxxus terrain assignment")
    wdt = checked(folder / "2852007.wdt", EXORAMAS_TERRAIN[2852007])
    maid, = chunks(wdt)["MAID"]
    adt_id, = struct.unpack_from("<I", maid, (25 * 64 + 39) * 32 + 4)
    if adt_id != 2863652:
        raise ValueError("Missing the Exoramas object tile in Maldraxxus")
    adt = checked(folder / f"{adt_id}.adt", EXORAMAS_TERRAIN[adt_id])
    placement, = (row for block in chunks(adt)["MODF"] for row in struct.iter_unpack("<II12f4H", block)
                  if row[0] == frame["modelFileId"] and row[1] == 28138588)
    # The doodad set is separate from the area name set in the placed model.
    name, = (row for row in area_rows if int(row["WMOID"]) == frame["modelId"] and row["WMOGroupID"] == "-1"
             and int(row["NameSetID"]) == placement[-2])
    if name["AreaTableID"] != "13505" or name["AreaName_lang"] != "Exoramas" or placement[-1] != 1024:
        raise ValueError("Unverified Exoramas exterior placement")
    yards = base["TILE_YARDS"]
    x, y = 32 * yards - placement[4], 32 * yards - placement[2]
    region = (x - 180, y - 270, x + 180, y + 270)
    if not (float(parent["Region_0"]) <= region[0] < region[2] <= float(parent["Region_3"])
            and float(parent["Region_1"]) <= region[1] < region[3] <= float(parent["Region_4"])):
        raise ValueError("Exoramas exterior extends past its parent terrain")
    tiles = [[39, 25, 2853794, EXORAMAS_TERRAIN[2853794]], [40, 25, 2853795, EXORAMAS_TERRAIN[2853795]]]
    exterior = {"mapId": 1536, "assignmentId": 47601, "gameMapId": 2222, "wdtFileId": 2852007,
                "wdtHash": EXORAMAS_TERRAIN[2852007], "tiles": tiles, "adtFileId": adt_id,
                "adtHash": EXORAMAS_TERRAIN[adt_id], "placementId": placement[1], "placement": placement,
                "terrainAreaId": int(name["AreaTableID"]), "modelNameRecordId": int(name["ID"])}
    crop = {f"Region_{index}": bounds for index, bounds in zip((0, 1, 3, 4), region)} | {"UiMapID": parent["UiMapID"]}
    jpeg = base["render"](folder, exterior, crop)
    return exterior | {"region": crop}, jpeg


def vortrexxis_exterior(folder, frame, assignments, worlds, area_rows):
    source = folder / "exact-exterior-model"
    reviewed = json.loads(checked(source / "coverage.json",
                                  "E183269ADD28DF8665B1DDB70E68C652AC89D3459BA81BA7E867795A0646973C"))
    interior, = (row for row in assignments if row["UiMapID"] == "1724")
    world, = (row for row in worlds if row["ID"] == interior["MapID"])
    parent, = (row for row in assignments if row["UiMapID"] == "1536")
    name, = (row for row in area_rows if row["ID"] == "107593")
    if (interior["ID"] != "51380" or interior["WMOGroupID"] != "63572" or world["ID"] != "2277"
            or world["WdtFileDataID"] != "3074450" or parent["ID"] != "47601" or reviewed["build"] != BUILD
            or frame["modelFileId"] != 3041317 or name != frame["areaName"] or name["AreaTableID"] != "12820"
            or name["AreaName_lang"] != "Vortrexxis" or name["NameSetID"] != "1"):
        raise ValueError("Unverified Vortrexxis model identity")

    root = chunks(checked(folder / "3041317.wmo", frame["modelHash"]))
    group_hash = "156C1FA3442D34FF9090A9F9378C0796FEA9EEA11BA56B89B82F627F05114F6C"
    group = {"fileId": 3045401, "groupId": 63571, "sha256": group_hash}
    if struct.unpack_from("<2I", root["GFID"][0]) != (group["fileId"], frame["groups"][0]["fileId"]):
        raise ValueError("Vortrexxis exterior and chamber must share a root")
    mesh = model_group_mesh(folder, group)
    vertices = list(struct.iter_unpack("<3f", mesh["MOVT"][0]))
    uv = tuple(struct.iter_unpack("<2f", mesh["MOTV"][0]))
    faces = struct.iter_unpack("<3H", mesh["MOVI"][0])
    face_materials = struct.iter_unpack("<BB", mesh["MOPY"][0])
    materials, = root["MOMT"]
    left = min(x for x, _, _ in vertices)
    top = max(y for _, y, _ in vertices)
    scale = 2.5
    points = [((x - left) * scale, (top - y) * scale, z) for x, y, z in vertices]
    size = tuple(math.ceil(max(point[axis] for point in points)) for axis in (0, 1))
    if list(size) != reviewed["imageSize"] or any(edge > limit for edge, limit in zip(size, FRAME_SIZE)):
        raise ValueError("Unexpected Vortrexxis model bounds")
    image = Image.new("RGBA", size)
    depth = [float("-inf")] * math.prod(size)
    textures = {}
    used = set()
    for (a, b, c), (flags, material) in zip(faces, face_materials, strict=True):
        if not flags & 32 or material == 255:
            continue
        x0, y0, _ = points[a]
        x1, y1, _ = points[b]
        x2, y2, _ = points[c]
        if (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0) >= -.00001:
            continue
        material_flags, _, blend, file_id = struct.unpack_from("<4I", materials, material * 64)
        if blend != 0:
            raise ValueError(f"Unexpected Vortrexxis material blend {material}")
        if file_id not in textures:
            data = checked(source / f"{file_id}.blp", reviewed["sourceHashes"][str(file_id)])
            with Image.open(io.BytesIO(data)) as decoded:
                textures[file_id] = decoded.convert("RGB")
        # Render the original opaque base color in local model axes without scene decorations.
        rasterize(image, depth, [points[i] for i in (a, b, c)], [uv[i] for i in (a, b, c)],
                  textures[file_id], material_flags)
        used.add(material)
    if sorted(used) != reviewed["materials"] or {str(file_id) for file_id in textures} != reviewed["sourceHashes"].keys():
        raise ValueError("Unexpected Vortrexxis material inventory")

    canvas = Image.new("RGB", FRAME_SIZE, (24, 26, 28))
    canvas.paste(image, tuple((frame - edge) // 2 for frame, edge in zip(FRAME_SIZE, size)), image)
    encoded = io.BytesIO()
    canvas.save(encoded, "JPEG", quality=94, optimize=True)
    jpeg = encoded.getvalue()
    checksum = "06EDBDB246DED51B63DDA507B06B69601C4469979DFAC344B646F45D7BC00003"
    if digest(jpeg) != checksum:
        raise ValueError("Unexpected Vortrexxis exterior artwork")
    return {
        "mapId": 1536, "gameMapId": 2277, "wdtFileId": 3074450, "terrainAreaId": 12820,
        "positioned": False, "build": BUILD, "sha256": checksum,
        "sourceUiMapId": 1724, "parentReferenceAssignmentId": 47601, "innerAssignmentId": 51380,
        "areaNameRecord": name, "model": {"fileId": 3041317, "sha256": frame["modelHash"]},
        "exteriorGroup": group, "modelMaterials": reviewed,
        "geographySource": "https://warcraft.wiki.gg/wiki/Vortrexxis",
    }, jpeg


def prepare(source, archive_path, authored_previews_only=False):
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        refs = {item["file"]: item for item in json.loads(archive.read("manifest.json"))}
        names = ("UiMapAssignment", "Map", "UiMapXMapArt")
        assignments, worlds, links = (read_table(archive, name, refs) for name in names)
    texture_rows = {}
    texture_data = checked(source / "WmoMinimapTexture.csv", TEXTURES)
    for row in csv.DictReader(io.StringIO(texture_data.decode("utf-8-sig"))):
        texture_rows.setdefault((int(row["WMOID"]), int(row["GroupNum"])), {})[row["ID"]] = row
    area_data = checked(source / "WMOAreaTable.csv", AREAS)
    area_rows = list(csv.DictReader(io.StringIO(area_data.decode("utf-8-sig"))))
    torghast_objects = None
    bundle = io.BytesIO()
    model_receipts = {} if authored_previews_only else RECEIPTS | DETAIL_RECEIPTS | ROOT_DETAIL_RECEIPTS
    preview_receipts = {map_id: entry[2] for map_id, entry in AUTHORED_PREVIEWS.items()}
    with zipfile.ZipFile(archive_path) as prior, zipfile.ZipFile(bundle, "w") as archive:
        replaced = {f"{map_id}.{suffix}" for map_id in preview_receipts for suffix in ("json", "jpg")}
        detail_maps = {}
        if not authored_previews_only:
            replaced.update(f"{map_id}.{suffix}" for map_id in RECEIPTS for suffix in ("json", "jpg"))
            replaced.update(f"{map_id}-illustration.{suffix}"
                            for map_id in ((RECEIPTS | DETAIL_RECEIPTS).keys() & UNLINKED_ILLUSTRATIONS.keys())
                            | LEGACY_TORGHAST_ART.keys() | ALPHA_WORLD_MINIMAPS.keys() | {ALPHA_TORGHAST_MAP}
                            for suffix in ("json", "jpg"))
            replaced.update(f"terrain-{area}.{suffix}" for area in (12820, 13505) for suffix in ("json", "jpg"))
            replaced.update(f"terrain-10472.{suffix}" for suffix in ("json", "jpg"))
            replaced.update(f"terrain-10472-group-61885.{suffix}" for suffix in ("json", "jpg"))
            detail_maps = DETAIL_RECEIPTS | ROOT_DETAIL_RECEIPTS
        for entry in prior.infolist():
            if entry.filename not in replaced and not any(
                entry.filename.startswith((f"{map_id}-detail-", f"{map_id}-positioned-", f"{map_id}-model-overview."))
                for map_id in detail_maps
            ):
                archive.writestr(entry, prior.read(entry))
        sources = [refs[name+".csv"] for name in names] + [
            {"url": f"https://wago.tools/db2/WmoMinimapTexture/csv?build={BUILD}", "sha256": TEXTURES}]
        for map_id, sha256 in (model_receipts | preview_receipts).items():
            root_detail = map_id in ROOT_DETAIL_RECEIPTS
            folder = source / (f"wmo-{map_id}-root" if root_detail else f"wmo-{map_id}")
            frame = json.loads(checked(folder / "receipt.json", sha256))
            rows = [row for row in assignments if int(row["UiMapID"]) == map_id]
            linked_art = [int(row["UiMapArtID"]) for row in links if int(row["UiMapID"]) == map_id]
            if map_id in AUTHORED_PREVIEWS:
                art_id, selected_assignments, _ = AUTHORED_PREVIEWS[map_id]
                rows = [row for row in rows if int(row["ID"]) in selected_assignments]
                if linked_art != [art_id] or frame.get("artId") != art_id or len(rows) != len(selected_assignments):
                    raise ValueError(f"Unverified authored map preview {map_id}")
                frame["authoredArtId"] = frame.pop("artId")
            elif linked_art:
                raise ValueError(f"Unexpected authored map {map_id}")
            world, = {row["MapID"] for row in rows}
            game, = (row for row in worlds if row["ID"] == world)
            wdt = int(game["WdtFileDataID"])
            if (frame["mapId"] != map_id or frame["build"] != BUILD or frame["assignment"] != rows or wdt <= 0
                    or wdt != frame.get("wdtFileId", wdt if root_detail else 0)):
                raise ValueError(f"Unverified model map {map_id}")
            if map_id in DETAIL_RECEIPTS or root_detail:
                details_in_frame = frame.get("detailAssignmentIds")
                detail_rows = rows if details_in_frame is None else [
                    row for row in rows if int(row["ID"]) in details_in_frame]
                groups = list(checked_root_groups(folder, frame, rows, texture_rows, area_rows)
                              if root_detail else checked_groups(folder, frame, detail_rows, texture_rows))
                details = list(render_details(groups))
                if not details:
                    raise ValueError(f"No usable detail for {map_id}")
                detail_sources = sources + [
                    {"url": f"https://wago.tools/db2/WMOAreaTable/csv?build={BUILD}", "sha256": AREAS}
                ] if root_detail else sources
                for detail, jpeg in details:
                    receipt = frame | detail | {"wdtFileId": wdt, "sha256": digest(jpeg), "sources": detail_sources}
                    stem = f"{map_id}-detail-{detail['assignmentId']}"
                    archive.writestr(zipfile.ZipInfo(f"{stem}.json"), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
                    archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), jpeg)
                if map_id == 1724:
                    for exterior_preview, positioned in ((exoramas_exterior, True), (vortrexxis_exterior, False)):
                        exterior, jpeg = exterior_preview(folder, frame, assignments, worlds, area_rows)
                        receipt = exterior | {"build": BUILD, "sha256": digest(jpeg), "sources": detail_sources,
                                              "positioned": positioned}
                        stem = f"terrain-{exterior['terrainAreaId']}"
                        archive.writestr(zipfile.ZipInfo(f"{stem}.json"), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
                        archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), jpeg)
                if map_id == 1611:
                    canvas = Image.new("RGBA", FRAME_SIZE, (19, 23, 23, 255))
                    platform, platform_review = shared_terrace_artwork(folder, groups, assignments, links)
                    canvas.alpha_composite(platform)
                    review = []
                    for assignment, tile_id in ((48083, None), (48084, 2965268)):
                        entry, = [item for item in groups if item[0]["ID"] == str(assignment)]
                        layer, overlap = review_positioned_detail(folder, entry, tile_id)
                        canvas.alpha_composite(layer)
                        group = entry[2]
                        used = [int(tile["row"]["FileDataID"]) for tile in group["tiles"]
                                if tile_id is None or int(tile["row"]["FileDataID"]) == tile_id]
                        review.append({"assignmentId": assignment, "modelGroupId": group["groupId"],
                                       "silhouetteOverlap": overlap, "fileDataIds": used})
                    encoded = io.BytesIO()
                    canvas.convert("RGB").save(encoded, "JPEG", quality=94, optimize=True)
                    jpeg = encoded.getvalue()
                    detail, = [receipt for receipt, _ in details if receipt["assignmentId"] == 48083]
                    receipt = frame | detail | {"wdtFileId": wdt, "sha256": digest(jpeg), "sources": detail_sources,
                                                "positioned": True, "positionedGroups": review,
                                                "sharedArtwork": platform_review}
                    stem = f"{map_id}-positioned-{detail['assignmentId']}"
                    archive.writestr(zipfile.ZipInfo(f"{stem}.json"), json.dumps(receipt, separators=(",", ":")),
                                     zipfile.ZIP_DEFLATED)
                    archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), jpeg)
                    identity = frame | {"gameMapId": int(world), "modelAssignmentIds": sorted(int(row["ID"]) for row in rows)}
                    write_illustration(archive, *unlinked_illustration(folder, identity, sources[:len(names)]))
                if map_id == 1615:
                    for stem, receipt, jpeg in deprecated_floor_world_minimaps(source, rows, sources[:len(names)]):
                        archive.writestr(zipfile.ZipInfo(f"{stem}.json"), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
                        archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), jpeg)
                if map_id == 1728:
                    jpeg, overlap = render_runecarver_model(folder, frame, groups)
                    receipt = frame | {
                        "wdtFileId": wdt, "gameMapId": int(world), "sha256": digest(jpeg), "sources": detail_sources,
                        "modelAssignmentIds": sorted(int(row["ID"]) for row in rows),
                        "modelGroups": [group["groupId"] for _, _, group, _, _ in groups],
                        "sharedPaintedPixels": overlap,
                        "relatedIllustration": torghast_illustration(folder, frame, assignments, links, worlds),
                    }
                    stem = f"{map_id}-model-overview"
                    archive.writestr(zipfile.ZipInfo(f"{stem}.json"), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
                    archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), jpeg)
                print(f"Prepared {map_id} with {len(details)} standalone model details.")
                continue
            if any(tuple(row[k] for k in ("UiMin_0", "UiMin_1", "UiMax_0", "UiMax_1", "Region_5"))
                   != ("0", "0", "1", "1", "1000000") or
                   row["Region_2"] != ("-180" if map_id == 1371 and row["ID"] == "46498" else "-1000000")
                   for row in rows):
                raise ValueError(f"Unverified model frame geometry for {map_id}")
            available_rows = rows
            unavailable = []
            if "unplacedAssignmentIds" in frame:
                if world != "2162" or wdt != 2461919:
                    raise ValueError("Unverified terrain for the Torghast placement review")
                if torghast_objects is None:
                    torghast_objects = torghast_object_placements(source)
                placements, file_count = torghast_objects
                unavailable = [row for row in rows if int(row["WMODoodadPlacementID"]) not in placements]
                if [int(row["ID"]) for row in unavailable] != frame["unplacedAssignmentIds"]:
                    raise ValueError("Unplaced assignments do not match the Torghast object grid")
                available_rows = [row for row in rows if int(row["WMODoodadPlacementID"]) in placements]
                frame["objectGridReview"] = {"objectFileCount": file_count, "sha256": TORGHAST_OBJECT_GRID}
            jpeg, drawn, omitted, outside_tiles, model_layer, reviewed_tiles = render(
                folder, frame, available_rows, texture_rows, capture_models=map_id in ALPHA_WORLD_MINIMAPS or map_id == 1614,
                quality=85 if world == "2163" else 92)
            omitted.extend([int(row["WMODoodadPlacementID"]), int(row["WMOGroupID"]), "Placement absent from indexed objects"]
                           for row in unavailable)
            frame.update(sha256=digest(jpeg), gameMapId=int(world), modelAssignmentIds=sorted(int(row["ID"]) for row in rows),
                         drawnGroups=drawn, omittedGroups=omitted, sources=sources)
            if outside_tiles:
                frame["missingTilesOutsideGroups"] = outside_tiles
            if reviewed_tiles:
                frame["reviewedGroupTiles"] = reviewed_tiles
            if map_id == 1705:
                frame["relatedIllustration"] = torghast_illustration(folder, frame, assignments, links, worlds)
                overview, image = torghast_entrance_overview(folder, frame, rows, texture_rows)
                archive.writestr(zipfile.ZipInfo("terrain-10472.json"), json.dumps(overview, separators=(",", ":")),
                                 zipfile.ZIP_DEFLATED)
                archive.writestr(zipfile.ZipInfo("terrain-10472.jpg"), image)
            if map_id == 1614:
                combined, jpeg = combine_torghast_minimaps(
                    source / "legacy-wdt-art-review", frame, rows[0], model_layer, TORGHAST_JT_WORLD_MINIMAP)
                frame.update(combined)
            archive.writestr(zipfile.ZipInfo(f"{map_id}.json"), json.dumps(frame, separators=(",", ":")), zipfile.ZIP_DEFLATED)
            archive.writestr(zipfile.ZipInfo(f"{map_id}.jpg"), jpeg)
            if map_id in UNLINKED_ILLUSTRATIONS:
                write_illustration(archive, *unlinked_illustration(folder, frame, sources[:len(names)]))
            if map_id == ALPHA_TORGHAST_MAP:
                write_illustration(archive, *alpha_torghast_illustration(source, frame, jpeg))
            if map_id in ALPHA_WORLD_MINIMAPS:
                row, = (r for r in rows if r["OrderIndex"] == "0")
                write_illustration(archive, *combine_torghast_minimaps(
                    source / "alpha-world-minimap-review", frame, row, model_layer, ALPHA_WORLD_MINIMAPS[map_id]))
            print(f"Prepared {map_id} from {len(drawn)} WMO groups ({len(omitted)} omitted).")
        if not authored_previews_only:
            fragment, image = torghast_test_floor_fragment(source, assignments, worlds, links, texture_rows, sources)
            archive.writestr(zipfile.ZipInfo("terrain-10472-group-61885.json"), json.dumps(fragment, separators=(",", ":")),
                             zipfile.ZIP_DEFLATED)
            archive.writestr(zipfile.ZipInfo("terrain-10472-group-61885.jpg"), image)
            for illustration, image in legacy_torghast_illustrations(source, assignments, worlds, links, sources[:len(names)]):
                write_illustration(archive, illustration, image)
                print(f"Prepared archived Torghast illustration for UI map {illustration['mapId']}.")
    archive_path.write_bytes(bundle.getbuffer())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--archive", type=Path, default=VENDOR / "minimap-frames.zip")
    parser.add_argument("--authored-previews-only", action="store_true")
    args = parser.parse_args()
    prepare(args.source, args.archive, authored_previews_only=args.authored_previews_only)
