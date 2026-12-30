"""Prepare display-only local minimaps and painted cave maps for Forever."""

import argparse
from collections import Counter, defaultdict
from contextlib import nullcontext
import csv
from functools import lru_cache
import hashlib
import io
from itertools import chain
from math import ceil, cos, degrees, floor, hypot, radians, sin
import json
from pathlib import Path
import re
import runpy
import struct
import zipfile

from PIL import Image, ImageChops

from ForeverCaveCutaway import MATERIAL_HASHES, dawning_wood_cutaway
from ForeverPalimpsestInteriors import PALIMPSEST_BUILD, PALIMPSEST_HASH, PALIMPSEST_URL, published_layouts, verified_origin
from MapArchiveStorage import MapArchiveStorage
from ModelArtworkRaster import render_opaque_model_floor
from NativeTerrainDetail import (
    lift_terrain_shadows, terrain_area_at, terrain_detail, terrain_detail_source, terrain_jpeg, terrain_window,
    terrain_with_interiors,
)
from RetailTerrainChunks import chunks


INSTANCE_ART = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverNativeModelFloor.py")))
BUILD, CLIENT = INSTANCE_ART["BUILD"], INSTANCE_ART["CLIENT"]
ADDON_REFERENCE = ("https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/"
                   "OpenMap/Data/Forever/CaveMinimap.lua")
OPENMAP_CAVES = ADDON_REFERENCE.replace("CaveMinimap.lua", "Caves.lua")
OPENMAP_MINIMAP_HASH = "893c625268ff19d046c805414bfba4a1347ff227746c16d28daf9c8ee4a8bb4e"
OPENMAP_CAVES_HASH = "5c063a28d76e7f17b239dc85e29c0d7189ffc39e77dad676d49eb84657d67a21"
COMMUNITY_LISTFILE = "https://github.com/wowdev/wow-listfile/releases/tag/202612280032"
COMMUNITY_LISTFILE_HASH = "cf5b051b4787a124884cfea91d20b6c430e0d67483f6068e82b1a7e51eb5df98"
HIDDEN_MAPS = "https://www.curseforge.com/wow/addons/hiddenmaps/files/9496110"
HIDDEN_MAPS_HASH = "522debf5d983e138ef9c91dc61be612d07ebb6e11795378929b8a53d06435f7f"
SEAMLESS_WORLD_MAP = "https://www.curseforge.com/wow/addons/seamless-world-map/files/10559458"
SEAMLESS_WORLD_MAP_HASH = "4b6c7a6faef065c5f6354d017652ccb41dee60dfb0458fc73ae6b612228996e9"
GAP_ART_ENTRY = "SeamlessWorldMap/Modules/Map/Own/GapArtData.lua"
FRONTIER_TERRAIN = (
    (17065, 1415, (412, 523, 511, 589), 2270),
    (16757, 1415, (442, 542, 490, 574), 229),
)
# Reviewed source entry, display name, parent UI map, WDT, object ADT, tile, placement, WMO file and model.
APPROACH_MODELS = (
    ("BlackfathomDeepsApproach", "Blackfathom Deeps approach", 1440, 782779, 784366, (30, 24), 574320, 109179, 726),
    ("BlackrockMountainInterior", "Blackrock Mountain interior", 1427, 775971, 778418, (34, 46), 373730, 7952336, 21070),
    ("DeadminesApproach", "Deadmines approach", 1436, 775971, 777448, (29, 52), 35530, 108444, 499),
    ("GnomereganApproach", "Gnomeregan approach", 1426, 775971, 777593, (30, 41), 324550, 109593, 1220),
    ("MaraudonApproach", "Maraudon approach", 1443, 782779, 783461, (26, 34), 492637, 109381, 1376),
    ("ScarletMonasteryGrounds", "Scarlet Monastery grounds", 1420, 775971, 778118, (33, 26), 129262, 107218, 60),
    ("SunkenTempleApproach", "Sunken Temple approach", 1435, 775971, 779408, (39, 51), 362609, 7962739, 21140),
    ("WailingCavernsApproach", "Wailing Caverns approach", 1413, 782779, 785781, (36, 33), 371662, 109550, 1069),
)
# Keep the original entrance tile where it aligns with the model but leaves some floor unpainted.
APPROACH_PARTIAL_TILE_GROUPS = {371662: (3321,)}
SMOOTH_MAP_ASSETS = "https://www.curseforge.com/wow/addons/smooth-map-assets/files/10690970"
SMOOTH_MAP_PLACES_HASH = "bf3efed1f75243ca1724548e1f33e56ba2eb02b7900484f031c1f4d1d641bbc9"
NORTHSHIRE_ABBEY_REFERENCE = "https://azeroth.wiki/forever/map/elwynn-forest/northshire-abbey"
REGROWTH_REFERENCE = "https://www.icy-veins.com/wow-forever/shapers-terrace-quests"
TERRACE_ROOMS_REFERENCE = "https://foreverbase.org/en/db/instance/the-shapers-terrace/"
REGROWTH_MODEL_HASHES = {
    7278158: "25ad5ee93cc048e44c537697e0bbe0d36434727496e6c36dca17e33d1b8d639d",
    7352880: "ba6b3cde1ced400a09d4e7e8c38d06e65e1ae9f79a62c25353df07679df3fdc9",
    7675287: "f713452fa3431f389d4e6b88ba47799d67806a10a2bf32c9e1db282620456012",
    7678005: "60461eb1cf5a27b3fa6af06da00693055946dc40a6811d7f63386e2a458323a3",
    7678006: "8f299edfa1fa234bc1ebb8bc85aec6af292b462e3ad3e2d06f4b438999eaab28",
    7678010: "c486f678b5bca77bb9cc62699e30158b925ffb95249f10575c12816efb0152b7",
    8112610: "590ec554a23e394084f7a8aaef6eafaff23e44861fdb5729482f986d341a34e2",
    8112612: "21e8c70ebf5e1de0b69f30824d4253d05644115cd21295f30c3e12f19be4cc1b",
}
REGROWTH_MATERIAL_HASHES = {
    129446: "a88440019af846bcb8833d3f57cbef7623c9b65d870c4a6e14a117536225b6c7",
    129448: "fa7c60b1901eec3e820aec76ecf10a84fc20472558b9544482939a7c31c21c30",
    129453: "bd67cf05aca92caa421ecfa4a97c5bb0e43a64ae9dab986af410f6e29e1b57a1",
    129455: "b42f55123f882ba12b58db016c3f12fd7153d4ab0d61166556fdcab1bf029e12",
    129457: "58a81132799d320041cf6be1f8e1e4728b0a1cd3dec8baef8c70fb41c70ed621",
    129459: "a2626ab9d55d3eb13b9583dd97653ac7b27db47a3d1c140b62a2a77e23f0c5a9",
    129460: "6cffb08978b2e440fc52e8a69d815e3dcc04e1086043d0897e08def2858446ba",
    129463: "6c7e7ecbbf189c59b3e0cbf6c89c8bcc9226602e3382e91fd2d8b4cee579f48a",
    129465: "fc06a4ba26d4e1400c21c43409fd04950c366038caa510087dc0b7f877b2d613",
    129466: "b58e3e23b0d58be536fe1dde95ea2536599b1beda6eba3d991fabd9f3fafb2b7",
    129467: "e09833e836eef89c8806594d4d70fc5fa80e709df2c699751450290edc7b3eeb",
    129470: "986b2e6fdbc6402d9d5465d904dc0bbeb662ea481346d7ed3bce2e3c2e8e1a6e",
    129473: "f5d24c1eb719041d4a7bc52d8b0e8f398a5f41cd7d6cb7c5914fa4699eea66ef",
    129474: "faa15fb695be9d1874000b80aef56762ee456b31177893fe95ff3864510c59f3",
    129475: "e37a74347ba332a23cf3f7d6207bad628b72ceb25c154f2e8ef2483ffc195881",
    129476: "4b3b262852480f134223b1e580c9b3f8b0e3e125018980974853cb6632db563c",
    129478: "43c35c6f8d756b232f0d17ea5a83b7c31e2517fa887334d635ade37170dfc5cc",
    129481: "a38ae1fcbf1d7e02f6df6b5b78bc375273b715c8186e930e75227fc8712935fd",
    130340: "7fba56f3b905253b991b91dfc86e01d54976d5f0f3a834102113a5b1a7de5c40",
}
SETTLEMENT_INTERIORS = (
    ((None, "Bandarion Keep · Lower rooms", 1420, 775971, 777123, (28, 27), 65678505, 111454, 228),
     16602, 2350, "", {215334, *range(215336, 215346)},
     {2344: (0, -1), 2346: (0, -1), 2347: (0, -1), 2348: (0, -1), 2349: (0, -1), 2354: (0, -1)},
     (), 2350, "https://wowfdb.com/zones/tirisfal-glades/"),
    ((None, "Bandarion Keep · Upper rooms", 1420, 775971, 777123, (28, 27), 65678505, 111454, 228),
     16602, 2339, "", {215331, 215332, 215333, 215335}, {2340: (0, -1)},
     (), 2339, "https://www.wowhead.com/forever/quest=91282/a-second-home"),
    ((None, "Anvilmar", 1426, 775971, 777803, (31, 43), 158740, 113862, 752),
     132, -1, "Anvilmar", {217378, 217379, 217380, 217381, 217382},
     {118: (0, -1), 119: (0, -1)}, (), None,
     "https://azeroth.wiki/forever/map/dun-morogh/anvilmar"),
    ((None, "The Old Port Authority", 1434, 775971, 777883, (31, 59), 118213, 7952254, 21064),
     1577, 83901, "The Old Port Authority", {8113740, 8113745, 8113749}, {}, (), None,
     "https://www.wow-professions.com/forever/npc/kelsey-yance"),
    ((None, "The Salty Sailor Tavern", 1434, 775971, 777883, (31, 59), 118213, 7952254, 21064),
     1577, 83908, "The Salty Sailor Tavern", {8113761, 8113766, 8113770, 8113774, 8113778, 8113817},
     {83908: (0, -1), 83910: (0, -1), 83924: (0, -1)}, (83910, 83924), 83910,
     "https://azeroth.wiki/forever/quests/talk-of-the-town"),
    ((None, "Farholde Keep · Oratory and library", 2548, 775971, 779758, (41, 49), 67711142, 7578997, 20805),
     16724, 82799, "Oratory", {8111233, 8111235, 8111237, 8111239, 8111241, 8111245, 8111249,
                              8111253, 8111257, 8111261, 8111267},
     {82800: (0, -1), 82806: (0, -1), 82809: (0, -1)}, (82809,), None,
     "https://azeroth.wiki/forever/quests/news-to-farholde"),
    ((None, "Farholde Blacksmith", 2548, 775971, 779758, (41, 49), 68186977, 7575422, 20427),
     16724, -1, "Farholde Blacksmith", {8111232}, {}, (), None,
     "https://zephras.com/forever/enUS/npc/259250/"),
)
SMOOTH_MAP_APPROACHES = (
    (1276, (1277, 1442), 264, range(214445, 214468),
     ("md_stoneashen_tunnel", "The Talondeep Path", 1440, 782779, 785096, (33, 29), 300408, 110563, 1187)),
    (2619, None, 286, range(215405, 215428),
     ("md_stratholme_plaguewood_tunnel", "Terrorweb Tunnel", 1423, 775971, 778913, (37, 26), 392956, 111564, 3953)),
    (1742, None, 102, (214407,),
     ("md_trollden", "Spirit Den cave", 1434, 775971, 778073, (32, 57), 119912, 110500, 1182)),
    (327, None, 133, (214441, 214442),
     ("md_cavetunnel01", "Faldir's Cove passage", 1417, 775971, 778573, (35, 35), 227011, 110553, 693)),
    (103, None, 11, (214407,),
     ("md_mushroomcave03, md_mushroomden, md_trollden", "Ruins of Zul'Mamwe cave",
      1434, 775971, 778268, (33, 56), 117280, 110500, 1182)),
    (1858, None, 194, range(215243, 215251),
     ("md_grogremound", "Boulderfist Outpost cave", 1417, 775971, 778763, (36, 34), 194844, 111333, 270)),
    (2522, None, 197, range(215243, 215251),
     ("md_grogremound", "Ruins of Isildien · Gordunni cave", 1444, 782779, 784456, (30, 42), 338567, 111333, 270)),
    (16723, None, 261, range(217697, 217703),
     (None, "Sunnyglade underground halls", 2548, 775971, 779573, (40, 47), 66781436, 114557, 3915)),
)
SMOOTH_MAP_INTERIORS = (
    (69, "The Mountain Den", 1, (214407,), (1746,),
     (None, "The Mountain Den · Outer chamber", 1426, 775971, 778803, (36, 42), 568885, 110500, 1182),
     "https://www.wowhead.com/forever/quest=94468/call-of-fire",
     "7e2f3a47ae06ae9caa8793d360493ab2943dedb4164db07310596480a4cf9a5b"),
    (209, "Twilight's Run", 3426, range(215049, 215052), (15849, 15847),
     (None, "Twilight's Run · Cave interior", 1451, 782779, 784931, (32, 43), 604994, 111181, 2938),
     "https://wow.gamerstogether.cz/en/forever/quest/8321/",
     "31c1adc2cbc514791f8187a6ee08994009fc53a3788adcdea0de7f1715563004"),
    (260, "The Master's Cellar", 2562, range(217697, 217703), (18742, 18743, 18744),
     (None, "The Master's Cellar · Western wing", 1430, 775971, 778663, (35, 53), 570878, 114557, 3915),
     "https://wowfdb.com/zones/deadwind-pass/map/",
     "aaa75cecc0d211bbfeede3c199f87e5eb036a40875b6fe0325982dab34dafb42"),
    (266, "The Master's Cellar", 2562, range(217703, 217709), (18594, 18593, 18596, 18595, 18592, 18610),
     (None, "The Master's Cellar · Eastern wing", 1430, 775971, 778858, (36, 53), 566705, 114572, 3853),
     "https://wowfdb.com/zones/deadwind-pass/map/",
     "0eecb95a68e83ad1454f3ba16c3eb17c7512b96cba26e4deb462f534e9d36606"),
    (155, "The Deadmines", 920, range(211437, 211445), (252, 254, 250, 249, 248, 251, 247, 253),
     (None, "The Deadmines · Exit tunnel", 1436, 775971, 777453, (29, 53), 76922, 108528, 501),
     "https://gamer-guides.com/warcraft-forever/deadmines-guide/",
     "527726a0dc7478ba09ae0c4fe9a462b7038bd39570adc7f2425e402c4f89ff74"),
    (128, "Stonesplinter Valley", 923, (214441, 214442), (1470, 1471),
     (None, "Stonesplinter Valley · Upper tunnel", 1432, 775971, 778998, (37, 43), 566969, 110553, 693),
     "https://zephras.com/forever/enUS/quest/86585/",
     "1232f566e6673acf6a6a2e6292f34ace7aaee2e6206ae6946c3602aa8dd5c334"),
    (262, "The Writhing Deep", 1101, range(214723, 214733), (1834, 1832, 1830, 1833, 1829, 1835, 1836),
     (None, "The Writhing Deep · Eastern hive", 1444, 782779, 784926, (32, 42), 337630, 110886, 1041),
     "https://azeroth.wiki/forever/map/feralas/tyrant-of-the-hive",
     "2b392a1dc65c440c202beab27fad69147eaaf16e9a758fba850b9ec18a43d0a2"),
)
SMOOTH_MAP_PARTIAL_GROUPS = {76922: (253,)}
SMOOTH_MAP_MODEL_LOCAL_ANCHORS = {
    566969: ((.318, .863), 1471),
    337630: ((.778, .622), 1829),
}
DIRE_MAUL_COURTYARD_TERRAIN = (3217, 1444, (465, 615, 501, 639), 16)
DIRE_MAUL_COURTYARD = (None, "Dire Maul · Courtyard and passages", 1444, 782779, 784191, (29, 39),
                       552535, 7952258, 21065)
DIRE_MAUL_POSITION_SOURCE = "https://www.curseforge.com/wow/addons/world-map-pro/files/10641035"
DARKWHISPER_TERRAIN = (2256, 1452, (618, 360, 672, 396), 1169)
# Exact WDT object tile and terrain area for each independently placed tunnel.
DARKWHISPER_TUNNELS = (
    (359211, 786611, (40, 23), 2256),
    (359212, 786606, (40, 22), 2256),
    (359213, 786611, (40, 23), 2256),
    (359214, 786391, (39, 23), 2256),
    (359215, 786391, (39, 23), 2256),
    (359216, 786391, (39, 23), 2256),
    (359217, 786611, (40, 23), 2256),
    (361693, 786391, (39, 23), 616),
)
DARKWHISPER_DEN = 359228
DARKWHISPER_REFERENCE = "https://conquestcapped.com/guides/wow-forever/how-to-get-to-mount-hyjal/"
APPROACH_TERRAIN = (
    ("DireMaulExterior", "Dire Maul exterior", (2577, 1444, (451, 639, 487, 663), 214)),
    ("RazorfenDownsApproach", "Razorfen Downs approach", (1316, 1413, (563, 638, 605, 666), 447)),
)
OPENMAP_APPROACHES = (
    (("razorfenkraul", "Razorfen Kraul approach", 1413, 782779, 785376, (34, 40), 270107, 109518, 1115),
     {213102}, {213101, 213102}),
    (("kl_onyxiaslair_a", "Onyxia's Lair approach", 1445, 782779, 786256, (38, 40), 384954, 109468, 2332),
     {213041, 213042, 213043, 213044}, {213041, 213042, 213043, 213044}),
)
# AreaTable identity and reviewed OpenMap entry, with the exact outdoor placement.
OPENMAP_NAMED_INTERIORS = (
    (2838, ("largetunnel", "Stonewrought Pass", 1427, 775971, 778613, (35, 43), 163164, 110684, 756)),
    (1021, ("md_mushroomcave04", "Thelgen Rock", 1437, 775971, 778783, (36, 38), 68442253, 111202, 1551)),
    (2539, ("md_trollden_warm", "Malaka'jin", 1442, 782779, 784876, (32, 32), 66604794, 110503, 1183)),
    (479, ("mini-hive_a", "The Rustmaul Dig Site", 1441, 782779, 786276, (38, 44), 24647172, 110881, 1040)),
    (1216, ("21177", "Blackmaw Hold entrance", 1447, 782779, 786831, (41, 23), 70940557, 7973038, 21177)),
    (807, ("smalltunnel_snow", "North Gate Pass", 1426, 775971, 778798, (36, 41), 171979, 110738, 764)),
    (805, ("smalltunnel_snow", "South Gate Pass", 1426, 775971, 778803, (36, 42), 171978, 110738, 764)),
    (116, ("md_grogremound1room", "Misty Valley", 1435, 775971, 778843, (36, 50), 60024, 111334, 273)),
    (541, ("md_junglecave_crystal, nd_titanoverlook05", "Marshal's Refuge cave",
           1449, 782779, 785166, (33, 43), 69460565, 111119, 4015)),
    (2363, ("barrowdensonerm", "Stormrage Barrow Dens · Southern passage",
            1450, 782779, 785921, (37, 17), 309454, 110463, 954)),
    (2363, ("barrowdens, barrowdensonerm", "Stormrage Barrow Dens · Northern passage",
            1450, 782779, 785921, (37, 17), 309456, 110463, 954)),
    (190, ("md_goldmine_1room", "Hearthglen mine", 1422, 775971, 778318, (34, 26), 153834, 110761, 721)),
    (118, ("md_mushroomden", "Whelgar's Excavation Site cave",
           1437, 775971, 778588, (35, 38), 68442679, 110497, 605)),
)
# These interiors share the zone's AreaTable ID. Their WMO name sets identify each place.
OPENMAP_MODEL_NAMED_INTERIORS = (
    ("19312", "Barkskin Burrow", 2482, 782779, 785291, (34, 23), 65876790, 7302482, 19312),
    ("md_mountaincave_medium", "Hermit's Abode", 2482, 782779, 786171, (38, 23), 68204033, 111137, 714),
)
# These interiors use OpenMap's native tile poses. The extra room is the Forlorn Pit entrance.
OPENMAP_POSITIONED_INTERIORS = (
    (17809, ("20519", "Forlorn Pit", 2548, 775971, 779013, (37, 46), 68573427, 7578999, 20519), (81722,)),
    (324, ("md_cryptonerm", "Stromgarde Keep crypt", 1417, 775971, 778568, (35, 34), 223694, 110650, 712), ()),
    (105, ("md_grogremound", "Mosh'Ogg Ogre Mound", 1434, 775971, 778258, (33, 54), 60138, 111333, 270), ()),
    (197, ("md_cryptschool", "Sorrow Hill crypt", 1422, 775971, 778543, (35, 29), 129390, 110656, 963), ()),
    (143, ("md_brogremound", "Mo'grosh Stronghold", 1432, 775971, 779353, (39, 40), 83292, 111320, 269), ()),
    (16916, ("barrowdens, barrowdensonerm", "Stormrage Barrow Dens", 1450, 782779, 785921, (37, 17), 309455, 110359, 833), (287,)),
)
# These models use the surrounding terrain's named area instead of a dedicated WMO area.
OPENMAP_POSITIONED_TERRAIN_INTERIORS = (
    (16723, ("md_cryptonerm", "Sunnyglade crypt", 2548, 775971, 779383, (39, 46), 70157761, 110650, 712)),
    (16723, ("20786", "Sunnyglade underground passage", 2548, 775971, 779388, (39, 47), 70145047, 7765528, 20786)),
    (16335, ("md_cryptsimpleent", "New Avalon crypt", 1423, 775971, 779813, (42, 28), 67550168, 110669, 713)),
    (599, ("md_ogremound1room", "Thunder Axe Fortress cave", 1443, 782779, 783921, (28, 32), 483877, 111366, 213)),
    (2743, ("mini-hive_c_albino, mini-hive_e_albino, mini-hive_f_albino", "Hive'Zora southern tunnels",
            1451, 782779, 783986, (28, 45), 335762, 110944, 3195)),
    (2744, ("mini-hive_c", "Hive'Regal southwest tunnels", 1451, 782779, 784476, (30, 46), 24646307, 110895, 1042)),
    (2744, ("mini-hive_b", "Hive'Regal southern tunnels", 1451, 782779, 784481, (30, 47), 334108, 110886, 1041)),
    (16724, ("md_cryptonerm", "Farholde Keep crypt", 2548, 775971, 779758, (41, 49), 67711148, 110650, 712)),
    (2256, ("md_volcanicden", "Darkwhisper Gorge cave", 1452, 782779, 786606, (40, 22), 359228, 110506, 3054)),
    (2518, ("kl_diremaul__backent", "Dire Maul · Lariss Pavilion approach",
            1444, 782779, 784676, (31, 39), 562271, 109273, 3635)),
    (17052, ("th_obsidianblackdragonshrine", "Scalding Ridge cave",
             1441, 782779, 786696, (40, 40), 70048946, 445769, 6296)),
)
OPENMAP_EXISTING_CAVE_POSES = {
    85944: "md_cryptonerm",
    123908: "md_cryptonerm",
    199899: "md_cryptonerm",
    100387: "md_mushroomcave03, md_mushroomden, md_trollden",
    404723: "md_goldmine_variante, md_trollden",
    398381: "md_goldmine_variantd, md_mushroomcave07",
    355584: "kz_uldaman_c",
    172098: "md_cavetunnel01",
    493773: "21137, md_winterspringcave01",
    10008: "md_mushroomcave, md_ogremound, md_ogremound1room",
    10009: "md_mushroomcave, md_ogremound, md_ogremound1room",
    50545: "md_ogremound",
    53608: "md_brogremound1room",
    56718: "md_mushroomden",
    57976: "md_brogremound, md_mushroomden",
    72860: "md_mushroomcave, md_mushroomcave02",
    73024: "md_goldmine",
    73027: "md_spidermine",
    101741: "md_crypt",
    117279: "md_mushroomcave05",
    119854: "md_mushroomden",
    126417: "md_crypt",
    127328: "md_mushroomcave02",
    140388: "md_mushroomden",
    170822: "md_mountaincave_medium_e",
    184800: "md_mushroomden",
    196091: "md_snogremound",
    197582: "md_mushroomden",
    235342: "md_brogremound, md_mushroomden",
    236739: "corruptbarrowdens",
    245558: "md_ogremound1room",
    250424: "md_mushroomden",
    254584: "md_cavetunnel01",
    277232: "md_mountaincave_medium_f",
    282171: "md_warmcave",
    288682: "md_mountaincave_medium_b",
    289177: "md_mushroomden",
    299387: "md_ogremound",
    337455: "md_mushroomden",
    345837: "md_coldcavetunnel01",
    349081: "md_icecave03, md_iceden",
    349103: "md_icecave02",
    350009: "md_iceden",
    353134: "md_iceden",
    387503: "md_mountaincave_medium_h",
    392977: "md_mushroomcave03",
    398079: "md_mushroomcave03",
    398368: "md_mushroomcave, md_mushroomcave02",
    398483: "md_goldmine_variantd, md_mushroomcave07",
    398484: "md_mushroomcave05",
    475727: "md_mushroomcave03",
    475912: "md_mountaincave_medium_e",
    493789: "md_mountaincave_medium_d",
    497832: "md_mountaincave_medium_c",
    562503: "md_ogremound1room",
    24647056: "md_brogremound1room",
    65808843: "md_spidermine",
    66604799: "md_mountaincave_medium_g_warm, md_trollden",
    67224304: "md_ogremound",
    69460539: "md_warmcave_medium",
    70049859: "barrowdens_b",
    70052166: "md_ogremound1room",
    73026: "mediumtunnel",
    87027: "smalltunnel",
    123907: "md_goldmine_1room",
    126354: "mediumtunnel",
    183554: "md_goldmine_1room",
    209084: "md_goldmine_varianta",
    234554: "md_hordemine",
    251988: "corruptbarrowdensoneroom",
    301421: "md_mushroomcave08",
    335909: "md_hordemine",
    372018: "md_timbermawhold",
    445701: "barrowdens_c",
    475416: "md_hordemine",
}
# Exact placement IDs reviewed against the original tile poses and room geometry.
# Placements that use additional OpenMap tile positions for their existing room sets.
OPENMAP_REVIEWED_APPROACHES = {
    362609: ("21140", (84905, 84906)),
    73025: ("mediumtunnel", (1783,)),
    309454: ("barrowdensonerm", (305,)),
    481867: ("stratholme_c", (17831,)),
    392806: ("ruinedkeep_crypt", ()),
    67551018: ("md_goldmine_varianta", (1530,)),
    559408: ("barrowdens", (298, 287)),
    281496: ("corruptbarrowdens", (4558,)),
}
OPENMAP_EXISTING_APPROACH_POSES = {
    51586: "md_iceden",
    53274: "md_iceden",
    60024: "md_grogremound1room",
    66629: "md_iceden",
    72862: "md_mushroomden",
    83293: "md_brogremound1room",
    83294: "md_brogremound1room",
    119399: "md_iceden",
    146172: "md_jungleden",
    172402: "md_mushroomden",
    181145: "md_cavetunnel01",
    228054: "md_mushroomden",
    350085: "md_iceden",
    350089: "md_iceden",
    350091: "md_iceden",
    350092: "md_iceden",
    350099: "md_iceden",
    354085: "md_cavetunnel01",
    66604794: "md_trollden_warm",
    66784064: "md_mushroomden",
    68442679: "md_mushroomden",
    153834: "md_goldmine_1room",
    163164: "largetunnel",
    171978: "smalltunnel_snow",
    171979: "smalltunnel_snow",
    309456: "barrowdens, barrowdensonerm",
    70940557: "21177",
}

OPENMAP_SUPPLEMENTAL_ROOMS = {
    73026: (1783, 1785),
    87027: (2453,),
    123907: (1524,),
    126354: (1783, 1785),
    153834: (1524,),
    163164: (1308, 1321),
    171978: (2457, 2459),
    171979: (2459,),
    183554: (1524,),
    209084: (1530,),
    234554: (1563,),
    236739: (4558,),
    251988: (4562,),
    309456: (305,),
    335909: (1563,),
    372018: (13471,),
    445701: (16635,),
    475416: (1563,),
    70940557: (86598,),
}
OPENMAP_TERRAIN_BOUND_INTERIORS = (
    (354, ("md_cavetunnel01", "Jintha'Alor tunnel", 1425, 775971, 779313, (39, 32), 181145, 110553, 693)),
    (143, ("md_brogremound1room", "Mo'grosh Stronghold · Southeast cave", 1432, 775971, 779358, (39, 41), 83293, 111321, 272)),
    (143, ("md_brogremound1room", "Mo'grosh Stronghold · Northwest cave", 1432, 775971, 779358, (39, 41), 83294, 111321, 272)),
    (358, ("md_mushroomden", "Brambleblade Ravine cave", 1412, 782779, 785361, (34, 37), 172402, 110497, 605)),
    (288, ("md_goldmine_variantb", "Azurelode Mine", 1424, 775971, 777753, (31, 33), 209515, 110796, 2593)),
    (283, ("md_snogremound1room", "Slaughter Hollow", 1416, 775971, 777938, (32, 30), 197583, 111385, 275)),
    (2625, ("stratholme_c", "Eastwall Gate tunnel", 1423, 775971, 779278, (39, 25), 481867, 110243, 3455)),
    (2265, ("md_underwatercave_medium", "Scarlet Base Camp cave", 1423, 775971, 779653, (41, 28), 67556289, 111281, 1351)),
)
SCHOLOMANCE_ENTRANCE = ("ruinedkeep_crypt", "Scholomance entrance", 1422, 775971, 778738, (36, 29), 392806, 111471, 3213)
CLOUDE_MAP = "https://www.curseforge.com/wow/addons/cloudemap/files/10520618"
CLOUDE_MAP_HASH = "157cde2c4bcc86d18c46cdd01083fa1f1c0244d2262032f971bbd1b161f8f292"
CLOUDE_MAP_CAVES = "CloudeMap/CaveData.lua"
# Exact placement IDs and their rows in the pinned CaveData.lua.
CLOUDE_BUILDING_ROWS = {
    71670: 900,
    123909: 547,
    126362: 710,
    126622: 441,
    188552: 750,
    247606: 1082,
    266726: 1173,
    300129: 1237,
    397992: 572,
    172370: 701,
    494529: 1214,
    15377: 882,
    71434: 898,
    35496: 961,
    146160: 622,
    200881: 468,
    200775: 496,
    67736833: 371,
    168038: 373,
    125892: 359,
    198453: 459,
    199493: 460,
    199494: 464,
    252579: 1147,
    274287: 1188,
    483488: 1260,
    386619: 1283,
    474621: 1051,
    71644: 930,
    96048: 894,
    67711310: 876,
    67228847: 755,
    69547103: 771,
    359836: 1157,
    359589: 1195,
}

CLOUDE_BUILDING_APPROACHES = (
    (2198, False, (None, "Shadowbreak Ravine tower", 1443, 782779, 784421, (30, 35), 494529, 113039, 669)),
    (881, True, (None, "Thandol Span tower", 1437, 775971, 778773, (36, 36), 172370, 113982, 820)),
    (69, False, (None, "Lakeshire Town Hall", 1433, 775971, 778838, (36, 49), 15377, 107210, 149)),
    (91, True, (None, "Tower of Azora", 1429, 775971, 778233, (33, 49), 71434, 107037, 113)),
    (20, True, (None, "Moonbrook house", 1436, 775971, 777448, (29, 52), 35496, 107046, 175)),
    (233, True, (None, "Ambermill Town Hall", 1421, 775971, 777548, (30, 32), 146160, 106781, 137)),
    (2268, True, (None, "Light's Hope Chapel", 1423, 775971, 779648, (41, 27), 200881, 106695, 961)),
    (2260, True, (None, "The Marris Stead house", 1423, 775971, 779108, (38, 28), 200775, 106803, 121)),
    (556, False, (None, "The Loch · Northern cottage cellar", 1432, 775971, 778988, (37, 41), 67736833, 113869, 554)),
    (556, False, (None, "The Loch · Fishing cottage cellar", 1432, 775971, 778988, (37, 41), 168038, 113869, 554)),
    (205, False, (None, "Dun Modr · House cellar", 1437, 775971, 778773, (36, 36), 125892, 113878, 585)),
    (2258, True, (None, "The Fungal Vale · Northeast ziggurat", 1423, 775971, 779288, (39, 27), 198453, 114191, 1078)),
    (2258, True, (None, "The Fungal Vale · West ziggurat", 1423, 775971, 779103, (38, 27), 199493, 114191, 1078)),
    (2258, True, (None, "The Fungal Vale · Southeast ziggurat", 1423, 775971, 779288, (39, 27), 199494, 114191, 1078)),
    (382, True, (None, "Sludge Fen oil platform", 1413, 782779, 785981, (37, 29), 252579, 107094, 1177)),
    (392, True, (None, "Ratchet engineering building", 1413, 782779, 786221, (38, 33), 274287, 112816, 1106)),
    (2097, True, (None, "Darkcloud Pinnacle hut", 1441, 782779, 785601, (35, 41), 483488, 113164, 699)),
    (1336, True, (None, "Lost Rigger Cove pirate building", 1446, 782779, 786951, (41, 47), 386619, 107113, 2953)),
    (2255, True, (None, "Everlook alchemy shop", 1452, 782779, 786591, (40, 19), 474621, 112796, 3574)),
    (42, True, (None, "Darkshire Town Hall", 1431, 775971, 778443, (34, 51), 71644, 106787, 138)),
    (87, True, (None, "Goldshire blacksmith", 1429, 775971, 777833, (31, 49), 96048, 106848, 52)),
    (16724, True, (None, "Elk's Horn Inn", 2548, 775971, 779758, (41, 49), 67711310, 7964231, 21141)),
    (16743, True, (None, "Rog'mar inn", 2548, 775971, 779568, (40, 46), 67228847, 113003, 457)),
    (16727, True, (None, "Powderfuse Port inn", 2548, 775971, 779908, (42, 47), 69547103, 112806, 1770)),
    (362, True, (None, "Razor Hill inn", 1411, 782779, 786651, (40, 31), 359836, 113021, 1849)),
    (392, True, (None, "Ratchet inn", 1413, 782779, 786221, (38, 33), 359589, 107924, 1916)),
)
# CloudeMap positions the upper rooms and cellars independently on these models.
CLOUDE_BUILDING_FLOORS = (
    (87, (None, "Lion's Pride Inn", 1429, 775971, 777833, (31, 49), 71414, 7952345, 21072), (
        ("Above ground", 893, (8113217, 8113225, 8113230, 8113236, 8113242, 8113261, 8505350, 8505352)),
        ("Cellar", 400, (8113248,)),
    )),
    (42, (None, "Scarlet Raven Tavern", 1431, 775971, 778443, (34, 51), 28659, 106747, 133), (
        ("Above ground", 927, (209888, 209889, 209890, 209891, 209892, 209894, 209895, 209896, 209897)),
        ("Cellar", 402, (209893,)),
    )),
    (69, (None, "Lakeshire Inn", 1433, 775971, 778838, (36, 49), 15123, 107182, 144), (
        ("Above ground", 880, (210126, 210127, 210128, 210129, 210130, 210132, 210133, 210134, 210135)),
        ("Cellar", 398, (210131,)),
    )),
)

# Section identity, reviewed world bounds, source rows, native supplemental rooms and excluded poses.
CLOUDE_CITY_SECTIONS = {
    (10047, 84750): (  # Stormwind Keep
        (-8573, 266, -8316, 522),
        (778, 790), (),
        ()),
    (10047, 84682): (  # Cathedral of Light
        (-8626, 700, -8431, 960),
        (786,), (),
        ()),
    (10047, 84609): (  # Dwarven District
        (-8578, 335, -8226, 743),
        (776, 777, 779, 781, 782, 783, 784, 785, 792), (84698,),
        (("8115582", "-8416.9", "346.0"), ("8115584", "-8237.1", "325.5"), ("8115586", "-8337.2", "245.8"))),
    (165042, 84999): (  # Cleft of Shadow
        (1705, -4475, 1919, -4234),
        (1106, 1112), (85045,),
        ()),
    (165042, 84936): (  # The Drag
        (1637, -4696, 2074, -4286),
        (1100, 1102, 1103, 1105, 1106, 1107, 1110, 1113, 1115, 1117, 1118), (86057,),
        (("8114505", "2017.6", "-4645.1"), ("8114418", "1774.5", "-4490.2"), ("8114407", "1654.2", "-4635.2"),
         ("8114411", "1831.9", "-4669.8"), ("8114415", "1725.8", "-4741.3"))),
    (10047, 84853): (  # Champion's Hall
        (-8791, 398, -8757, 436),
        (825,), (),
        ()),
    (165042, 85060): (  # Hall of Legends
        (1613, -4253, 1696, -4170),
        (1126,), (),
        (("8114953", "1519.2", "-4386.9"), ("8114957", "1696.9", "-4421.4"), ("8114961", "1590.8", "-4493.0"),
         ("8114965", "1768.5", "-4527.5"), ("8114969", "1662.4", "-4599.1"), ("8114977", "1520.6", "-4366.1"),
         ("8114981", "1698.3", "-4400.7"), ("8114985", "1592.1", "-4472.2"), ("8114989", "1769.8", "-4506.8"),
         ("8114993", "1663.7", "-4578.4"))),
    (352798, 562): (  # Tradesmen's Terrace
        (9632, 2155, 9896, 2364),
        (1021, 1022, 1023, 1024, 1025, 1026, 1027, 1028, 1030, 1031, 1032, 1034, 1036, 1038, 1039, 1040, 1041, 1042, 1044), (),
        ()),
    (352798, 632): (  # Temple of the Moon
        (9549, 2426, 9731, 2609),
        (1043,), (),
        ()),
    (352798, 508): (  # The Temple Gardens
        (9716, 2369, 9812, 2662),
        (1035, 1037), (),
        ()),
    (352798, 520): (  # Craftsmen's Terrace
        (10037, 2167, 10245, 2444),
        (993, 994, 998, 999, 1000, 1001, 1002, 1003, 1004, 1005, 1006, 1008, 1009, 1010, 1011, 1012, 1013, 1014, 1015, 1016, 1017, 1018), (),
        ()),
    (352798, 7696): (  # Cenarion Enclave
        (10029, 2412, 10239, 2619),
        (995, 996, 1007), (),
        ()),
}

CAPITAL_INTERIORS = (
    (1537, 108, (None, "Ironforge interior", 1455, 775971, 778188, (33, 40), 7706, 7801267, 20884)),
    (1497, 217, (None, "Undercity interior", 1458, 775971, 777528, (30, 28), 239598, 7675285, 20736)),
)
HIGH_FIDELITY_MAP = "https://www.curseforge.com/wow/addons/hfwm/files/9958461"
HIGH_FIDELITY_MAP_HASH = "b616524caf0954be4271a95d487951ef6e447e27fa2188e9c8752936320f9d89"
HIGH_FIDELITY_CAVES = "HighFidelityWorldMap/data/CaveData.lua"
LEATRIX_CAVE_MAP = "https://www.curseforge.com/wow/addons/leatrix-maps/files/10657441"
LEATRIX_CAVE_MAP_HASH = "550ba8076a2ea72347afd5fa5dd847cece67266e3ec2dfe651009e282e3d0d5d"
LEATRIX_CAVE_DATA = "Leatrix_Maps/Leatrix_Maps_Caves.lua"
LEATRIX_CAVE_NAMES = {
    134: "Gol'Bolar Quarry Mine", 16672: "Gustberry Lowlands", 16674: "Shen'dar Highlands",
    16720: "Shadowgale Forest", 16985: "Prismatic Talus", 17144: "Deadwood Den",
}
# The named interiors are identified by their placed WMO rather than the terrain above.
LEATRIX_MODEL_BOUND_AREAS = {3486, 16672, 16674, 16720}
# Some published room lists omit native tiles inside the exact placed model.
LEATRIX_NATIVE_CAVE_TILES = {
    462620: set(range(215023, 215029)),
    494932: set(range(215428, 215438)),
}
# Room list, native area, matching source tiles and exact outdoor placement.
LEATRIX_CAVE_INTERIORS = (
    (58, 445, 5, (None, "Cliffspring Falls cave", 1439, 782779, 785046, (33, 19), 462620, 111160, 2935)),
    (85, 2301, 8, (None, "Thistlefur Hold", 1440, 782779, 785076, (33, 25), 494932, 111590, 3493)),
    (47, 132, 12, (None, "Coldridge Valley cave", 1426, 775971, 777808, (31, 44), 8515, 111043, 603)),
    (60, 16737, 5, (None, "Bristle Hills cave", 2548, 775971, 779208, (38, 48), 66782694, 111177, 3713)),
    (31, 16335, 21, (None, "New Avalon interior", 1423, 775971, 779808, (42, 27), 67551018, 110773, 996)),
    (41, 2742, 11, (None, "Hive'Ashi · Northern tunnels", 1451, 782779, 784211, (29, 43), 681641, 110933, 1044)),
    (40, 2742, 6, (None, "Hive'Ashi · Eastern tunnels", 1451, 782779, 784466, (30, 44), 322975, 110917, 1043)),
    (36, 2742, 3, (None, "Hive'Ashi · Southern tunnels", 1451, 782779, 784216, (29, 44), 322979, 110881, 1040)),
    (41, 2744, 11, (None, "Hive'Regal tunnels", 1451, 782779, 784711, (31, 46), 334110, 110933, 1044)),
    (44, 2743, 13, (None, "Hive'Zora tunnels", 1451, 782779, 783986, (28, 45), 335495, 110969, 3196)),
    (2, 2253, 32, (None, "Starfall Village cave", 1452, 782779, 786146, (38, 18), 559408, 110359, 833)),
    (94, 2252, 11, (None, "Ruins of Kel'Theril cave", 1452, 782779, 786156, (38, 20), 70062766, 7960309, 21137)),
    (58, 16672, 5, (None, "Shriekling Den", 2521, 7198644, 7200045, (29, 27), 65486678, 111160, 2935)),
    (68, 16720, 7, (None, "Nightclaw Cavern", 2521, 7198644, 7199915, (30, 24), 65890340, 111226, 1749)),
    (54, 16674, 7, (None, "Bandit Hideout", 2521, 7198644, 7199910, (29, 24), 65973408, 111137, 714)),
    (13, 16623, 1, (None, "Shen'dar Highlands · Southern cave", 2521, 7198644, 7200045, (29, 27), 70932395, 110506, 3054)),
    (63, 1957, 7, (None, "Blackchar Cave", 1427, 775971, 778013, (32, 45), 213871, 111186, 1549)),
    (10, 327, 1, (None, "Faldir's Cove · Small cave", 1417, 775971, 778573, (35, 35), 228054, 110497, 605)),
    (50, 134, 6, (None, "Gol'Bolar Quarry Mine", 1426, 775971, 778398, (34, 42), 350748, 111061, 1491)),
    (15, 3486, 2, (None, "Ravenholdt Manor tunnel", 1416, 775971, 778343, (34, 31), 354085, 110553, 693)),
    (19, 321, 3, (None, "Hammerfall tunnel", 1417, 775971, 779133, (38, 33), 600550, 110594, 3973)),
    (19, 320, 3, (None, "Refuge Pointe tunnel", 1417, 775971, 778758, (36, 33), 600565, 110594, 3973)),
    (15, 17780, 2, (None, "Krol'dok Stronghold entrance cave", 2548, 775971, 779198,
                   (38, 46), 70157956, 110553, 693)),
    (5, 436, 32, (None, "Demon Fall Ridge cave", 1440, 782779, 785976, (37, 28), 281496, 110429, 1289)),
    (15, 1227, 2, (None, "Bay of Storms cave", 1447, 782779, 787281, (43, 25), 289178, 110553, 693)),
    (85, 17144, 8, (None, "Deadwood Den", 2482, 782779, 785506, (35, 22), 68121825, 111590, 3493)),
    (53, 16985, 7, (None, "The Shaper's Terrace · Outdoor cave", 1449, 782779, 785611,
                   (35, 43), 69460919, 111119, 4015)),
    (10, 1777, 1, (None, "Itharius's Cave", 1435, 775971, 778853, (36, 52), 560834, 110497, 605)),
    (11, 17044, 1, (None, "Gloomrise cave", 1412, 782779, 784636, (31, 31), 69281620, 110500, 1182)),
    (10, 997, 1, (None, "Render's Valley cave", 1433, 775971, 779218, (38, 50), 72862, 110497, 605)),
    (8, 803, 1, (None, "Amberstill Ranch cave", 1426, 775971, 778398, (34, 42), 119399, 110491, 608)),
    (8, 801, 1, (None, "Chill Breeze Valley cave", 1426, 775971, 777998, (32, 42), 51584, 110491, 608)),
    (9, 259, 1, (None, "Lake Al'Ameth cave", 1438, 782779, 784066, (29, 14), 146172, 110494, 719)),
    (8, 2244, 1, (None, "Winterfall Village cave", 1452, 782779, 786811, (41, 19), 349029, 110491, 608)),
    (8, 2250, 1, (None, "Owl Wing Thicket · North cave", 1452, 782779, 786821, (41, 21), 350085, 110491, 608)),
    (8, 2250, 1, (None, "Owl Wing Thicket · Northeast cave", 1452, 782779, 786821, (41, 21), 350089, 110491, 608)),
    (8, 2250, 1, (None, "Owl Wing Thicket · West cave", 1452, 782779, 786821, (41, 21), 350091, 110491, 608)),
    (8, 2250, 1, (None, "Owl Wing Thicket · East cave", 1452, 782779, 786821, (41, 21), 350092, 110491, 608)),
    (8, 2250, 1, (None, "Owl Wing Thicket · South cave", 1452, 782779, 786821, (41, 21), 350099, 110491, 608)),
    (72, 1699, 7, (None, "Thorn Hill cave", 1413, 782779, 785996, (37, 32), 70379870, 111304, 706)),
    (78, 16726, 1, (None, "Bolder'ok cave", 2548, 775971, 779733, (41, 44), 69361585, 111366, 213)),
    (14, 359, 1, (None, "Bael Modan cave", 1413, 782779, 785811, (36, 39), 253879, 110512, 720)),
    (78, 496, 1, (None, "Brackenwall Village cave", 1445, 782779, 786021, (37, 37), 299348, 111366, 213)),
    (8, 801, 1, (None, "Chill Breeze Valley · Northwest cave", 1426, 775971, 777798, (31, 42), 51586, 110491, 608)),
    (10, 936, 1, (None, "Grizzlepaw Ridge cave", 1432, 775971, 778993, (37, 42), 53026, 110497, 605)),
    (8, 211, 1, (None, "Iceflow Lake cave", 1426, 775971, 777993, (32, 41), 53274, 110491, 608)),
    (8, 802, 1, (None, "Shimmer Ridge cave", 1426, 775971, 777993, (32, 41), 66629, 110491, 608)),
    (11, 246, 1, (None, "The Cauldron cave", 1427, 775971, 778408, (34, 44), 394303, 110500, 1182)),
    (12, 16737, 1, (None, "Bristle Hills cave · North", 2548, 775971, 779018, (37, 47), 66782607, 110503, 1183)),
    (89, 16737, 1, (None, "Bristle Hills cave · Southwest", 2548, 775971, 779023, (37, 48), 66782752, 384722, 6050)),
    (10, 1000, 1, (None, "Galardell Valley cave", 1433, 775971, 779023, (37, 48), 66784064, 110497, 605)),
    (12, 16737, 1, (None, "Bristle Hills cave · Central", 2548, 775971, 779023, (37, 48), 66784274, 110503, 1183)),
    (12, 978, 1, (None, "Zul'Farrak · Outdoor cave", 1446, 782779, 786051, (37, 43), 495818, 110503, 1183)),
    (11, 2744, 1, (None, "Hive'Regal · Small cave", 1451, 782779, 784711, (31, 46), 607503, 110500, 1182)),
)
# Public location reference, area, terrain-bound identity, and exact outdoor placement.
NAMED_QUEST_INTERIORS = (
    ("https://www.warcrafttavern.com/forever/guides/zephras-isle-walkthrough/", 16673, False,
     (None, "Thendal Cave", 2521, 7198644, 7199905, (28, 24), 65486681, 111221, 1752)),
    ("https://zephras.com/forever/enUS/npc/275980/", None, False,
     (None, "Farholde Iron Mine", 2548, 775971, 779753, (41, 48), 70604235, 110761, 721)),
    ("https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/confront-lorthuna/", 16629, True,
     (None, "Shrine of Akir · Interior", 2521, 7198644, 7199960, (30, 25), 65420576, 7873738, 21029)),
    ("https://www.wowhead.com/forever/object=676838/shendralar-vault", 2522, True,
     (None, "Ruins of Isildien · Vault temple", 1444, 782779, 784206, (29, 42), 338524, 112707, 1184)),
    ("https://www.wowhead.com/forever/item=215820/mummies-a-guide-to-the-unsavory-undead", None, False,
     (None, "Badlands mountain crypt", 1418, 775971, 779188, (38, 44), 183551, 110669, 713)),
    ("https://www.wowhead.com/forever/item=228132/undead-potatoes", 199, True,
     (None, "Felstone Field farmhouse", 1422, 775971, 778328, (34, 28), 127324, 106803, 121)),
)
# These interiors need independently verified tile positions to meet the coverage threshold.
QUEST_INTERIORS_REQUIRING_PUBLISHED_POSITIONS = {183551, 127324}
WISERUNNER_LOCATION = "https://azeroth.wiki/forever/creatures/seer-wiserunner"
WISERUNNER_QUEST = "https://www.wowhead.com/forever/quest=772/rite-of-vision"
DUN_ALGAZ_SOURCE = "https://loreforeverwow.com/lore/subzone/dun-algaz"
DUN_ALGAZ_TUNNEL = (None, "Dun Algaz tunnel", 1432, 775971, 778983, (37, 40), 73025, 110707, 441)
LOCH_MODAN_SOURCE = "https://warcraftforever.games/maps/loch-modan"
DUSKWOOD_SOURCE = "https://foreverchanges.pro/map/eastern-kingdoms/duskwood"
LOCAL_TERRAIN = (
    (DUN_ALGAZ_SOURCE, (836, 1437, (571, 627, 607, 651), 173)),
    (DUN_ALGAZ_SOURCE, (837, 1432, (583, 648, 604, 662), 23)),
    ("https://loreforeverwow.com/lore/subzone/thunder-ridge", (369, 1411, (623, 475, 650, 493), 100)),
    ("https://forever-codex.com/map/thousand-needles/", (17052, 1441, (608, 648, 656, 680), 410)),
    ("https://www.wowhead.com/forever/quest=95613/keeping-the-light-on", (16724, 2548, (651, 781, 672, 795), 133)),
    ("https://foreverbase.org/en/db/zone/17738/", (17738, 1437, (584, 640, 593, 646), 4)),
)
ULDAMAN_REFERENCE = "https://questing.wiki/wow-forever/dungeons/uldaman/"
ULDAMAN_ENTRANCES = {
    180253: "Uldaman · Main entrance",
    355584: "Uldaman · Back entrance",
}
NAMED_TERRAIN_DETAILS = (
    ("https://wowhandbook.com/zones/dungeons/stratholme/", "Stratholme · Main gate",
     (2279, 1423, (604, 404, 622, 416), 91)),
    ("https://foreverbase.org/en/db/instance/stratholme-service-entrance/", "Stratholme · Service gate",
     (2625, 1423, (625, 409, 643, 421), 21)),
    ("https://azeroth.wiki/forever/achievements/explore-tanaris", "Caverns of Time · Approach",
     (2300, 1446, (643, 751, 661, 763), 111)),
    ("https://www.wowhead.com/forever/quest=2946/seeing-what-happens", "Gates of Uldum",
     (989, 1446, (587, 794, 605, 806), 21)),
    ("https://www.wowhead.com/forever/guide/riverglades-zone-overview", "Steamwheedle Port · Dock",
     (977, 1446, (644, 708, 671, 726), 143)),
    ("https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/riverglades-travel/", "Powderfuse Port · Dock",
     (16727, 2548, (674, 752, 695, 766), 119)),
    (ULDAMAN_REFERENCE, "Uldaman · Main entrance approach", (1897, 1418, (600, 690, 615, 700), 60)),
    (ULDAMAN_REFERENCE, "Uldaman · Back entrance approach", (1898, 1418, (616, 704, 631, 714), 72)),
)
BETTERMAPS_DALARAN_REFERENCE = "https://www.curseforge.com/wow/addons/bettermaps/files/9616272"
BETTERMAPS_DALARAN_HASH = "1c387deab484ee6070dc1f18613ad775c1a99fb15b51b143e4f36db7b2fa5bf8"
BETTERMAPS_DALARAN_ENTRY = "BetterMaps/MapCaves.lua"
BETTERMAPS_DALARAN_ENTRY_HASH = "68f3f4d959829249860f5e19714fd73269e719ad9680b82a21aee52d24548cd7"
DALARAN_INTERIORS = (
    "Antonidas' Antiquities", "Archival Exhibit", "Cartier & Co. Fine Jewelry", "Dalaran Merchant's Bank",
    "Dalaran Orphanage", "Dalaran Visitor Center", "Eclipse with Shears", "First to your Aid", "Forge of Fate",
    "Glorious Goods", "Langrom's Leather", "Magical Menagerie", "One More Glass", "Talismanic Textiles",
    "Tempered Tomes", "The Agronomical Apothecary", "The Arsenal Absolute", "The Dalaran Charter",
    "The Militant Mystic", "The Purple Parlor", "The Scribes' Sacellum", "The Sky Enclave", "The Violet Citadel",
    "The Violet Gate", "The Wonder Works", "Violet Plates and Framing",
)
DALARAN_INTERIOR_FRAGMENTS = {"The Sky Enclave", "The Violet Citadel"}
THANDOL_SPAN_REFERENCE = "https://wowforever.gg/en/atlas/knowledge/quests/the-thandol-span-q633/"
THORADIN_WALL_REFERENCE = "https://www.wowbuddyguides.com/forever/guides/cozy-sleeping-bag"
LANDMARK_TERRAIN_DETAILS = (
    ("https://zephras.com/forever/enUS/quest/79974/", "Stonewrought Dam", (146, 1432, (603, 647, 621, 659), 77)),
    ("https://azeroth.wiki/forever/map/silverpine-forest/shadowfang-keep", "Shadowfang Keep · Exterior",
     (236, 1421, (457, 514, 472, 524), 59)),
    (THANDOL_SPAN_REFERENCE, "Thandol Span", (880, 1417, (580, 578, 595, 588), 23)),
    (THANDOL_SPAN_REFERENCE, "Thandol Span", (881, 1437, (580, 578, 595, 588), 30)),
    (THORADIN_WALL_REFERENCE, "Thoradin's Wall", (1057, 1424, (530, 521, 575, 551), 59)),
    (THORADIN_WALL_REFERENCE, "Thoradin's Wall", (1857, 1417, (541, 524, 583, 552), 61)),
    ("https://www.warcraftforever.wiki/wiki/Morgan%27s_Vigil", "Morgan's Vigil", (2418, 1428, (588, 757, 603, 767), 52)),
)
WETLANDS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/wetlands/"
WETLANDS_TERRAIN_DETAILS = tuple((WETLANDS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Whelgar's Excavation Site · Surface", (118, 1437, (555, 608, 579, 624), 94)),
    ("Menethil Harbor", (150, 1437, (524, 616, 548, 632), 112)),
    ("Dun Modr", (205, 1437, (578, 586, 593, 596), 62)),
    ("Direforge Hill", (1016, 1437, (586, 591, 613, 609), 160)),
    ("Raptor Ridge · Surface", (1017, 1437, (600, 598, 627, 616), 134)),
    ("Black Channel Marsh", (1018, 1437, (537, 612, 567, 632), 143)),
    ("Mosshide Fen", (1020, 1437, (588, 614, 615, 632), 155)),
    ("Thelgen Rock · Surface", (1021, 1437, (583, 624, 598, 634), 66)),
    ("Bluegill Marsh", (1022, 1437, (535, 597, 562, 615), 165)),
    ("Saltspray Glen", (1023, 1437, (555, 586, 576, 600), 176)),
    ("Sundown Marsh", (1024, 1437, (541, 593, 571, 613), 218)),
    ("The Green Belt", (1025, 1437, (585, 598, 615, 618), 184)),
    ("Angerfang Encampment", (1036, 1437, (569, 609, 593, 625), 133)),
    ("Grim Batol", (1037, 1437, (602, 630, 632, 650), 177)),
    ("Dragonmaw Gates", (1038, 1437, (599, 610, 647, 642), 368)),
    ("The Lost Fleet", (1039, 1437, (532, 592, 553, 606), 69)),
    ("Dragonmaw Retreat", (17716, 1437, (596, 608, 617, 622), 67)),
))
HILLSBRAD_TERRAIN_REFERENCE = "https://raiddex.com/en/wow-forever/zones/hillsbrad-foothills"
HILLSBRAD_TERRAIN_DETAILS = tuple((HILLSBRAD_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Southshore", (271, 1424, (518, 530, 539, 544), 99)),
    ("Tarren Mill", (272, 1424, (529, 507, 550, 521), 112)),
    ("Durnholde Keep", (275, 1424, (542, 516, 572, 536), 249)),
    ("Southpoint Tower", (285, 1424, (493, 529, 508, 539), 45)),
    ("Hillsbrad Fields", (286, 1424, (497, 512, 527, 532), 224)),
    ("Azurelode Mine · Surface", (288, 1424, (496, 532, 517, 546), 93)),
    ("Nethander Stead", (289, 1424, (530, 532, 554, 548), 122)),
    ("Dun Garok · Surface", (290, 1424, (533, 540, 560, 558), 90)),
    ("Eastern Strand", (294, 1424, (512, 536, 566, 572), 476)),
    ("Western Strand", (295, 1424, (490, 533, 532, 561), 281)),
    ("Purgation Isle", (896, 1424, (484, 544, 511, 562), 204)),
    ("Darrow Hill · Surface", (1056, 1424, (517, 515, 535, 527), 60)),
))
DUN_MOROGH_TERRAIN_REFERENCE = "https://wowfdb.com/zones/dun-morogh/"
DUN_MOROGH_TERRAIN_DETAILS = tuple((DUN_MOROGH_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Kharanos", (131, 1426, (517, 672, 538, 686), 44)),
    ("Coldridge Valley", (132, 1426, (481, 690, 514, 712), 392)),
    ("Gnomeregan · Surface", (133, 1426, (484, 658, 511, 676), 118)),
    ("Gol'Bolar Quarry · Surface", (134, 1426, (551, 680, 569, 692), 69)),
    ("Frostmane Hold · Surface", (135, 1426, (484, 673, 511, 691), 89)),
    ("The Grizzled Den · Surface", (136, 1426, (510, 677, 531, 691), 80)),
    ("Brewnall Village", (137, 1426, (496, 668, 514, 680), 77)),
    ("Misty Pine Refuge", (138, 1426, (536, 666, 551, 676), 55)),
    ("Steelgrill's Depot", (189, 1426, (525, 672, 537, 680), 26)),
    ("Iceflow Lake", (211, 1426, (498, 660, 522, 676), 147)),
    ("Helm's Bed Lake", (212, 1426, (563, 676, 584, 690), 90)),
    ("Ironband's Compound", (716, 1426, (565, 684, 580, 694), 57)),
    ("Chill Breeze Valley", (801, 1426, (502, 671, 526, 687), 90)),
    ("Shimmer Ridge", (802, 1426, (507, 660, 531, 676), 52)),
    ("Amberstill Ranch", (803, 1426, (544, 672, 562, 684), 70)),
    ("The Tundrid Hills", (804, 1426, (533, 678, 557, 694), 200)),
    ("South Gate Pass · Surface", (805, 1426, (571, 676, 586, 686), 41)),
    ("South Gate Outpost", (806, 1426, (576, 672, 594, 684), 73)),
    ("North Gate Pass · Surface", (807, 1426, (567, 667, 585, 679), 74)),
    ("North Gate Outpost", (808, 1426, (565, 656, 592, 674), 180)),
    ("Gates of Ironforge", (809, 1426, (529, 660, 544, 670), 42)),
))
LOCH_MODAN_LANDMARK_TERRAIN_REFERENCE = "https://wowfdb.com/zones/loch-modan/"
LOCH_MODAN_LANDMARK_TERRAIN_DETAILS = tuple((LOCH_MODAN_LANDMARK_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Ironband's Excavation Site", (142, 1432, (614, 676, 641, 694), 151)),
    ("Mo'grosh Stronghold · Surface", (143, 1432, (619, 652, 643, 668), 182)),
    ("Thelsamar", (144, 1432, (594, 668, 612, 680), 61)),
    ("The Farstrider Lodge", (147, 1432, (626, 675, 653, 693), 142)),
    ("Silver Stream Mine · Surface", (149, 1432, (589, 650, 613, 666), 119)),
    ("The Loch", (556, 1432, (591, 655, 639, 687), 331)),
    ("Stonesplinter Valley · Surface", (923, 1432, (584, 681, 614, 701), 153)),
    ("Valley of Kings", (924, 1432, (576, 681, 603, 699), 131)),
    ("Algaz Station", (925, 1432, (585, 651, 600, 661), 35)),
    ("Grizzlepaw Ridge", (936, 1432, (589, 675, 616, 693), 97)),
))
ELWYNN_TERRAIN_REFERENCE = "https://wowfdb.com/zones/elwynn-forest/"
ELWYNN_TERRAIN_DETAILS = tuple((ELWYNN_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Northshire Valley", (9, 1429, (504, 768, 537, 790), 251)),
    ("Crystal Lake", (18, 1429, (511, 787, 532, 801), 139)),
    ("Echo Ridge Mine · Surface", (34, 1429, (511, 768, 523, 776), 34)),
    ("Jasperlode Mine · Surface", (54, 1429, (523, 783, 541, 795), 75)),
    ("Heroes' Vigil", (56, 1429, (538, 782, 550, 790), 24)),
    ("Fargodeep Mine · Surface", (57, 1429, (496, 804, 517, 818), 49)),
    ("Northshire Vineyards", (59, 1429, (518, 781, 530, 789), 41)),
    ("Forest's Edge", (60, 1429, (471, 791, 513, 819), 174)),
    ("Thunder Falls", (61, 1429, (480, 787, 498, 799), 58)),
    ("Brackwell Pumpkin Patch", (62, 1429, (529, 800, 547, 812), 88)),
    ("The Stonefield Farm", (63, 1429, (491, 804, 509, 816), 63)),
    ("The Maclure Vineyards", (64, 1429, (501, 806, 519, 818), 50)),
    ("Stone Cairn Lake", (86, 1429, (526, 771, 562, 795), 419)),
    ("Goldshire · Surface", (87, 1429, (503, 791, 518, 801), 48)),
    ("Eastvale Logging Camp", (88, 1429, (543, 788, 564, 802), 160)),
    ("Mirror Lake Orchard", (89, 1429, (493, 794, 502, 800), 17)),
    ("Tower of Azora · Surface", (91, 1429, (526, 793, 541, 803), 54)),
    ("Mirror Lake", (92, 1429, (491, 788, 506, 798), 42)),
    ("Westbrook Garrison · Surface", (120, 1429, (484, 796, 499, 806), 33)),
    ("Jerod's Landing", (797, 1429, (509, 806, 524, 816), 40)),
    ("Ridgepoint Tower", (798, 1429, (547, 801, 562, 811), 51)),
))
WESTFALL_TERRAIN_REFERENCE = "https://wowfdb.com/zones/westfall/"
WESTFALL_TERRAIN_DETAILS = tuple((WESTFALL_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Longshore", (2, 1436, (400, 784, 529, 870), 1859)),
    ("Moonbrook", (20, 1436, (461, 837, 479, 849), 102)),
    ("Saldean's Farm", (107, 1436, (469, 812, 487, 824), 61)),
    ("Sentinel Hill", (108, 1436, (470, 824, 488, 836), 78)),
    ("Furlbrow's Pumpkin Farm", (109, 1436, (465, 802, 486, 816), 69)),
    ("Jangolode Mine · Surface", (111, 1436, (459, 803, 477, 815), 64)),
    ("Gold Coast Quarry · Surface", (113, 1436, (450, 820, 462, 828), 43)),
    ("Westfall Lighthouse", (115, 1436, (447, 851, 459, 859), 39)),
    ("Alexston Farmstead", (219, 1436, (447, 825, 471, 841), 126)),
    ("The Jansen Stead", (916, 1436, (473, 800, 491, 812), 47)),
    ("The Dead Acre", (917, 1436, (480, 831, 495, 841), 68)),
    ("The Molsen Farm", (918, 1436, (460, 814, 478, 826), 70)),
    ("Stendel's Pond", (919, 1436, (465, 830, 480, 840), 61)),
    ("The Dagger Hills", (920, 1436, (455, 841, 482, 859), 160)),
    ("Demont's Place", (921, 1436, (451, 841, 466, 851), 54)),
    ("The Dust Plains", (922, 1436, (474, 838, 498, 854), 175)),
))
COASTAL_TERRAIN_DETAILS = (
    ("https://wowfdb.com/zones/wetlands/", "Baradin Bay", (298, 1437, (492, 581, 582, 641), 927)),
    ("https://wowfdb.com/zones/durotar/", "Echo Isles", (368, 1411, (641, 526, 707, 570), 995)),
    ("https://wowfdb.com/zones/durotar/", "Bladefist Bay", (374, 1411, (645, 448, 693, 480), 508)),
    ("https://wowfdb.com/zones/ashenvale/", "The Zoram Strand", (414, 1440, (429, 384, 489, 424), 1393)),
    ("https://wowfdb.com/zones/tanaris/", "Land's End Beach", (987, 1446, (559, 775, 661, 843), 2030)),
    ("https://wowfdb.com/zones/azshara/", "Jagged Reef", (1230, 1447, (668, 343, 761, 405), 1701)),
    ("https://wowfdb.com/zones/azshara/", "The Ruined Reaches", (1256, 1447, (676, 430, 739, 472), 1052)),
    ("https://worldofwarcraft.blizzard.com/en-gb/news/24304071/world-of-warcraft-forever-found-photos-panel-recap", "Stormwind Harbor", (17203, 1453, (442, 752, 490, 784), 989)),
)
ZEPHRAS_ISLE_TERRAIN_REFERENCE = "https://wowfdb.com/zones/zephras-isle/"
ZEPHRAS_ISLE_TERRAIN_DETAILS = tuple((ZEPHRAS_ISLE_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Thendal Grove", (16622, 2521, (436, 380, 475, 406), 318)),
    ("Shen'dar Highlands", (16623, 2521, (422, 397, 494, 445), 1063)),
    ("Shen'dar Village · Surface", (16624, 2521, (448, 407, 469, 421), 98)),
    ("Windsong Lake", (16625, 2521, (449, 406, 491, 434), 255)),
    ("Gustberry Lowlands", (16626, 2521, (447, 424, 504, 462), 547)),
    ("Valanaar Skydocks", (16628, 2521, (479, 453, 494, 463), 16)),
    ("Shrine of Akir", (16629, 2521, (476, 411, 503, 429), 241)),
    ("Rohashi Spires", (16630, 2521, (496, 415, 514, 427), 91)),
    ("Shadowgale Forest", (16631, 2521, (467, 385, 512, 415), 632)),
    ("Thendal Village · Surface", (16635, 2521, (450, 385, 462, 393), 27)),
    ("Falaath Village · Surface", (16636, 2521, (460, 421, 472, 429), 30)),
    ("Valanaar · Surface", (16638, 2521, (473, 439, 509, 463), 317)),
    ("Windfield Orchard", (16663, 2521, (454, 446, 475, 460), 79)),
    ("Sanctum of Storms · Surface", (16679, 2521, (491, 416, 500, 422), 16)),
    ("Ruins of Ban'aethal", (16833, 2521, (466, 385, 496, 405), 104)),
    ("Rise of Spirits", (16988, 2521, (462, 388, 471, 394), 13)),
    ("West Pylon Watchtower · Surface", (17674, 2521, (445, 431, 457, 439), 34)),
    ("East Pylon Watchtower · Surface", (17675, 2521, (495, 434, 507, 442), 41)),
    ("Windsong Standing Stones", (17676, 2521, (458, 403, 467, 409), 8)),
    ("Overlook Standing Stones", (17677, 2521, (461, 437, 470, 443), 9)),
    ("Thendal Standing Stones", (17678, 2521, (458, 381, 470, 389), 21)),
    ("Fairweather Stables", (17684, 2521, (470, 450, 479, 456), 11)),
))
RIVERGLADES_TERRAIN_REFERENCE = "https://wowfdb.com/zones/riverglades/"
RIVERGLADES_TERRAIN_DETAILS = tuple((RIVERGLADES_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Twilight's Shroud · Surface", (16685, 2548, (575, 739, 635, 779), 167)),
    ("Sunnyglade · Surface", (16723, 2548, (626, 745, 653, 763), 135)),
    ("Wheeler's Grange", (16725, 2548, (640, 774, 655, 784), 49)),
    ("Bolder'ok", (16726, 2548, (650, 714, 677, 732), 205)),
    ("Eastwind Shore · Surface", (16728, 2548, (606, 719, 714, 791), 926)),
    ("Terral's Watch", (16729, 2548, (651, 766, 660, 772), 19)),
    ("Windstead", (16731, 2548, (663, 730, 693, 750), 215)),
    ("Elbrim's Farm", (16734, 2548, (636, 742, 654, 754), 48)),
    ("Meadowsbrook", (16735, 2548, (624, 778, 642, 790), 81)),
    ("Turner's Logging Camp", (16736, 2548, (615, 759, 636, 773), 105)),
    ("Bristle Hills · Surface", (16737, 2548, (585, 752, 627, 780), 403)),
    ("Rog'mar · Surface", (16743, 2548, (648, 746, 660, 754), 34)),
    ("Southern Watch", (16744, 2548, (618, 775, 630, 783), 40)),
    ("Krol'dok Stronghold · Surface", (17780, 2548, (609, 710, 669, 750), 769)),
    ("Twilight Hollow", (17847, 2548, (674, 728, 686, 736), 20)),
))
TIRISFAL_TERRAIN_REFERENCE = "https://wowfdb.com/zones/tirisfal-glades/"
TIRISFAL_TERRAIN_DETAILS = tuple((TIRISFAL_TERRAIN_REFERENCE, name, target) for name, target in (
    ("The Bulwark", (152, 1420, (522, 452, 546, 468), 55)),
    ("Ruins of Lordaeron · Surface", (153, 1420, (487, 450, 523, 474), 297)),
    ("Deathknell", (154, 1420, (446, 444, 482, 468), 380)),
    ("Night Web's Hollow · Surface", (155, 1420, (451, 446, 463, 454), 24)),
    ("Solliden Farmstead", (156, 1420, (464, 438, 476, 446), 40)),
    ("Agamand Mills · Surface", (157, 1420, (470, 417, 503, 439), 252)),
    ("Brill · Surface", (159, 1420, (493, 437, 508, 447), 54)),
    ("Whispering Gardens", (160, 1420, (530, 425, 539, 431), 18)),
    ("Terrace of Repose", (161, 1420, (527, 420, 539, 428), 20)),
    ("Brightwater Lake", (162, 1420, (499, 427, 529, 447), 118)),
    ("Gunther's Retreat", (163, 1420, (510, 432, 519, 438), 17)),
    ("Garren's Haunt", (164, 1420, (490, 422, 508, 434), 74)),
    ("Balnir Farmstead", (165, 1420, (518, 447, 536, 459), 86)),
    ("Cold Hearth Manor", (166, 1420, (487, 445, 499, 453), 36)),
    ("Crusader Outpost", (167, 1420, (521, 442, 533, 450), 46)),
    ("The North Coast", (168, 1420, (494, 406, 536, 434), 361)),
    ("Whispering Shore", (169, 1420, (443, 412, 485, 440), 593)),
    ("Faol's Rest", (173, 1420, (525, 432, 531, 436), 4)),
    ("Scarlet Watch Post", (459, 1420, (513, 416, 540, 434), 82)),
    ("Stillwater Pond", (810, 1420, (476, 436, 497, 450), 93)),
    ("Nightmare Vale", (811, 1420, (465, 445, 495, 465), 193)),
    ("Venomweb Vale", (812, 1420, (520, 428, 556, 452), 304)),
    ("Bandarion Keep · Surface", (16602, 1420, (440, 432, 461, 446), 80)),
    ("Whispering Forest", (16616, 1420, (424, 439, 463, 465), 283)),
    ("Shadowvale · Surface", (16881, 1420, (431, 452, 443, 460), 21)),
))
SILVERPINE_TERRAIN_REFERENCE = "https://wowfdb.com/zones/silverpine-forest/"
SILVERPINE_TERRAIN_DETAILS = tuple((SILVERPINE_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Fenris Isle · Surface", (172, 1421, (478, 474, 511, 496), 196)),
    ("Pyrewood Village", (204, 1421, (460, 519, 472, 527), 36)),
    ("Deep Elem Mine · Surface", (213, 1421, (473, 497, 485, 505), 24)),
    ("The Skittering Dark · Surface", (226, 1421, (447, 470, 462, 480), 57)),
    ("Valgan's Field", (227, 1421, (470, 480, 482, 488), 43)),
    ("The Sepulcher · Surface", (228, 1421, (456, 491, 471, 501), 35)),
    ("Olsen's Farthing", (229, 1421, (461, 503, 473, 511), 23)),
    ("The Greymane Wall", (230, 1421, (454, 525, 490, 549), 195)),
    ("Beren's Peril · Surface", (231, 1421, (479, 520, 491, 528), 30)),
    ("The Dawning Isles", (232, 1421, (489, 473, 519, 493), 110)),
    ("Ambermill · Surface", (233, 1421, (474, 507, 498, 523), 171)),
    ("The Decrepit Ferry", (237, 1421, (473, 485, 488, 495), 42)),
    ("Malden's Orchard", (238, 1421, (474, 465, 486, 473), 32)),
    ("The Ivar Patch", (239, 1421, (466, 468, 481, 478), 35)),
    ("The Dead Field", (240, 1421, (458, 475, 473, 485), 33)),
    ("North Tide's Run", (305, 1421, (422, 469, 473, 503), 334)),
    ("South Tide's Run", (306, 1421, (431, 500, 479, 532), 303)),
    ("The Shining Strand", (927, 1421, (474, 464, 501, 482), 99)),
    ("North Tide's Hollow", (928, 1421, (449, 478, 470, 492), 77)),
    ("Lordamere Lake", (1338, 1421, (469, 470, 514, 500), 254)),
))
ASHENVALE_TERRAIN_REFERENCE = "https://wowfdb.com/zones/ashenvale/"
ASHENVALE_TERRAIN_DETAILS = tuple((ASHENVALE_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Bathran's Haunt", (411, 1440, (512, 392, 527, 402), 85)),
    ("The Ruins of Ordil'Aran", (412, 1440, (506, 398, 527, 412), 91)),
    ("Maestra's Post", (413, 1440, (493, 406, 523, 426), 131)),
    ("Astranaar", (415, 1440, (508, 420, 541, 442), 280)),
    ("The Shrine of Aessina", (416, 1440, (476, 417, 518, 445), 415)),
    ("Fire Scar Shrine", (417, 1440, (494, 437, 515, 451), 144)),
    ("The Ruins of Stardust", (418, 1440, (507, 441, 534, 459), 188)),
    ("The Howling Vale · Surface", (419, 1440, (542, 413, 554, 421), 41)),
    ("Silverwind Refuge", (420, 1440, (542, 444, 554, 452), 34)),
    ("Mystral Lake", (421, 1440, (533, 446, 560, 464), 218)),
    ("Fallen Sky Lake", (422, 1440, (557, 458, 584, 476), 161)),
    ("Iris Lake", (424, 1440, (524, 413, 551, 431), 169)),
    ("Moonwell", (425, 1440, (530, 422, 590, 462), 49)),
    ("Raynewood Retreat · Surface", (426, 1440, (547, 420, 583, 444), 138)),
    ("The Shady Nook · Surface", (427, 1440, (558, 438, 579, 452), 57)),
    ("Night Run", (428, 1440, (563, 419, 596, 441), 169)),
    ("Xavian", (429, 1440, (583, 417, 607, 433), 170)),
    ("Satyrnaar", (430, 1440, (593, 425, 608, 435), 49)),
    ("Splintertree Post · Surface", (431, 1440, (574, 438, 598, 454), 63)),
    ("The Dor'Danil Barrow Den · Surface", (432, 1440, (578, 449, 602, 465), 112)),
    ("Falfarren River", (433, 1440, (545, 426, 608, 468), 204)),
    ("Felfire Hill", (434, 1440, (591, 442, 615, 458), 104)),
    ("Demon Fall Canyon", (435, 1440, (599, 453, 623, 469), 154)),
    ("Demon Fall Ridge", (436, 1440, (590, 457, 608, 469), 52)),
    ("Warsong Lumber Camp", (437, 1440, (596, 427, 629, 449), 284)),
    ("Bough Shadow", (438, 1440, (607, 404, 634, 422), 219)),
    ("Lake Falathim", (441, 1440, (480, 409, 507, 427), 154)),
    ("Southfury River", (879, 1440, (532, 395, 634, 463), 128)),
    ("The Talondeep Path · Surface", (1276, 1440, (527, 450, 542, 460), 45)),
    ("Thistlefur Village", (2301, 1440, (510, 402, 534, 418), 166)),
    ("Bloodtooth Camp", (2357, 1440, (549, 458, 564, 468), 46)),
    ("Forest Song", (2358, 1440, (598, 413, 625, 431), 142)),
    ("Greenpaw Village", (2359, 1440, (550, 440, 565, 450), 75)),
    ("Silverwing Outpost", (2360, 1440, (566, 453, 581, 463), 43)),
    ("Nightsong Woods", (2457, 1440, (514, 393, 634, 473), 1619)),
    ("Zoram'gar Outpost", (2897, 1440, (475, 407, 487, 415), 21)),
    ("Warsong Labor Camp", (3177, 1440, (581, 461, 593, 469), 44)),
    ("Silverwing Grove", (3319, 1440, (564, 465, 573, 471), 19)),
))
DUROTAR_TERRAIN_REFERENCE = "https://wowfdb.com/zones/durotar/"
DUROTAR_TERRAIN_DETAILS = tuple((DUROTAR_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Razor Hill", (362, 1411, (649, 498, 661, 506), 52)),
    ("Valley of Trials", (363, 1411, (622, 512, 661, 538), 327)),
    ("Kolkar Crag", (366, 1411, (640, 536, 655, 546), 54)),
    ("Sen'jin Village", (367, 1411, (652, 532, 667, 542), 39)),
    ("Drygulch Ravine · Surface", (370, 1411, (644, 476, 665, 490), 58)),
    ("Tiragarde Keep · Surface", (372, 1411, (650, 509, 674, 525), 96)),
    ("Scuttle Coast", (373, 1411, (648, 494, 699, 528), 411)),
    ("Deadeye Shore", (375, 1411, (656, 479, 683, 497), 208)),
    ("Darkspear Strand", (393, 1411, (637, 526, 682, 556), 228)),
    ("Razorwind Canyon", (410, 1411, (635, 478, 662, 496), 62)),
    ("Hidden Path", (638, 1411, (633, 533, 642, 539), 11)),
    ("Spirit Rock", (639, 1411, (636, 536, 645, 542), 15)),
    ("Shrine of the Dormant Flame", (640, 1411, (627, 516, 636, 522), 15)),
    ("Southfury River", (814, 1411, (571, 458, 688, 536), 168)),
    ("Razormane Grounds", (816, 1411, (628, 494, 658, 514), 173)),
    ("Skull Rock · Surface", (817, 1411, (649, 463, 664, 473), 36)),
    ("Rocktusk Farm", (1296, 1411, (630, 469, 645, 479), 44)),
    ("Jaggedswine Farm", (1297, 1411, (642, 471, 654, 479), 29)),
    ("Tor'kren Farm", (2979, 1411, (635, 487, 644, 493), 19)),
))
TELDRASSIL_TERRAIN_REFERENCE = "https://forever-codex.com/map/teldrassil/"
TELDRASSIL_TERRAIN_DETAILS = tuple((TELDRASSIL_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Dolanaar", (186, 1438, (476, 213, 491, 223), 37)),
    ("Shadowglen", (188, 1438, (468, 181, 510, 209), 491)),
    ("Aldrassil · Surface", (256, 1438, (481, 194, 493, 202), 25)),
    ("Lake Al'Ameth", (259, 1438, (469, 219, 496, 237), 199)),
    ("Starbreeze Village", (260, 1438, (492, 212, 504, 220), 41)),
    ("Gnarlpine Hold", (261, 1438, (449, 230, 467, 242), 73)),
    ("The Cleft · Surface", (263, 1438, (461, 193, 485, 209), 45)),
    ("The Oracle Glade", (264, 1438, (438, 179, 468, 199), 246)),
    ("Wellspring River", (265, 1438, (450, 180, 477, 198), 60)),
    ("Wellspring Lake", (266, 1438, (456, 195, 471, 205), 46)),
    ("Pools of Arlithrien", (478, 1438, (447, 216, 468, 230), 113)),
    ("Rut'theran Village", (702, 1438, (469, 242, 496, 260), 107)),
    ("Ban'ethil Hollow · Surface", (736, 1438, (458, 208, 476, 220), 61)),
))
DARKSHORE_TERRAIN_REFERENCE = "https://forever-codex.com/map/darkshore/"
DARKSHORE_TERRAIN_DETAILS = tuple((DARKSHORE_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Auberdine", (442, 1439, (488, 312, 506, 324), 71)),
    ("Ruins of Mathystra", (443, 1439, (525, 279, 558, 301), 192)),
    ("Tower of Althalaxx · Surface", (444, 1439, (527, 291, 542, 301), 36)),
    ("Cliffspring Falls", (445, 1439, (525, 301, 537, 309), 22)),
    ("Bashal'Aran", (446, 1439, (507, 306, 525, 318), 131)),
    ("Ameth'Aran", (447, 1439, (499, 333, 520, 347), 132)),
    ("Grove of the Ancients", (448, 1439, (500, 358, 518, 370), 47)),
    ("The Master's Glaive", (449, 1439, (491, 369, 509, 381), 60)),
    ("Remtravel's Excavation", (450, 1439, (484, 367, 502, 379), 40)),
    ("Mist's Edge", (452, 1439, (468, 258, 561, 320), 1555)),
    ("The Long Wash", (453, 1439, (471, 316, 501, 336), 366)),
    ("Wildbend River", (454, 1439, (498, 353, 513, 363), 53)),
    ("Blackwood Den · Surface", (455, 1439, (506, 370, 515, 376), 15)),
    ("Cliffspring River", (456, 1439, (509, 287, 542, 309), 100)),
    ("Twilight Vale", (2077, 1439, (461, 334, 548, 392), 937)),
    ("Twilight Shore", (2078, 1439, (443, 334, 521, 386), 1104)),
))
BARRENS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/the-barrens/map/"
BARRENS_TERRAIN_DETAILS = tuple((BARRENS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Bael Modan", (359, 1413, (568, 630, 589, 644), 140)),
    ("Camp Taurajo", (378, 1413, (563, 578, 578, 588), 65)),
    ("Far Watch Post", (379, 1413, (617, 501, 626, 507), 10)),
    ("The Crossroads", (380, 1413, (583, 520, 598, 530), 48)),
    ("Boulder Lode Mine · Surface", (381, 1413, (608, 464, 632, 480), 94)),
    ("The Sludge Fen", (382, 1413, (598, 475, 613, 485), 45)),
    ("The Dry Hills", (383, 1413, (531, 479, 573, 507), 422)),
    ("Dreadmist Peak", (384, 1413, (568, 496, 586, 508), 81)),
    ("Northwatch Hold", (385, 1413, (601, 563, 634, 585), 277)),
    ("The Forgotten Pools", (386, 1413, (556, 501, 583, 519), 97)),
    ("Lushwater Oasis", (387, 1413, (563, 535, 587, 551), 124)),
    ("The Stagnant Oasis", (388, 1413, (587, 541, 614, 559), 123)),
    ("Field of Giants", (390, 1413, (555, 596, 588, 618), 326)),
    ("Ratchet", (392, 1413, (611, 533, 632, 547), 115)),
    ("The Tidus Stair", (401, 1413, (626, 548, 638, 556), 24)),
    ("Gold Road", (458, 1413, (522, 477, 651, 563), 131)),
    ("Fray Island", (720, 1413, (633, 556, 651, 568), 83)),
    ("Southfury River", (815, 1413, (570, 461, 684, 537), 149)),
    ("Southern Barrens", (1156, 1413, (505, 560, 646, 654), 1813)),
    ("Southern Gold Road", (1157, 1413, (510, 560, 645, 650), 122)),
    ("Mor'shan Base Camp", (1599, 1413, (570, 476, 582, 484), 29)),
    ("Raptor Grounds", (1697, 1413, (599, 567, 617, 579), 62)),
    ("Bramblescar", (1698, 1413, (577, 565, 610, 587), 272)),
    ("Thorn Hill", (1699, 1413, (592, 508, 622, 528), 302)),
    ("Agama'gor", (1700, 1413, (537, 547, 588, 581), 598)),
    ("Blackthorn Ridge", (1701, 1413, (540, 616, 585, 646), 336)),
    ("Honor's Stand", (1702, 1413, (530, 507, 569, 533), 236)),
    ("The Mor'shan Rampart", (1703, 1413, (571, 469, 589, 481), 87)),
    ("Grol'dom Farm", (1704, 1413, (591, 499, 609, 511), 101)),
    ("Razorfen Kraul · Surface", (1717, 1413, (557, 642, 569, 650), 26)),
    ("The Great Lift", (1718, 1413, (563, 646, 572, 652), 18)),
    ("Shrine of the Fallen Warrior", (2757, 1413, (571, 519, 583, 527), 25)),
))

STRANGLETHORN_TERRAIN_REFERENCE = "https://forever-codex.com/map/stranglethorn-vale/"
STRANGLETHORN_TERRAIN_DETAILS = tuple((STRANGLETHORN_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Zul'Gurub · Surface", (19, 1434, (524, 849, 593, 895), 1311)),
    ("Booty Bay", (35, 1434, (488, 937, 506, 949), 92)),
    ("Lake Nazferiti", (37, 1434, (513, 863, 534, 877), 54)),
    ("Rebel Camp", (99, 1434, (513, 849, 522, 855), 15)),
    ("Nesingwary's Expedition", (100, 1434, (507, 857, 519, 865), 37)),
    ("Kurzen's Compound", (101, 1434, (525, 852, 543, 864), 97)),
    ("Ruins of Zul'Kunda", (102, 1434, (484, 855, 502, 867), 91)),
    ("Ruins of Zul'Mamwe", (103, 1434, (526, 895, 544, 907), 106)),
    ("Mosh'Ogg Ogre Mound · Surface", (105, 1434, (531, 877, 549, 889), 73)),
    ("Grom'gol Base Camp", (117, 1434, (500, 880, 512, 888), 41)),
    ("Zuuldaia Ruins", (122, 1434, (476, 857, 494, 869), 58)),
    ("Bal'lal Ruins", (123, 1434, (497, 869, 506, 875), 16)),
    ("Kal'ai Ruins", (125, 1434, (505, 872, 517, 880), 29)),
    ("Tkashi Ruins", (126, 1434, (503, 862, 515, 870), 24)),
    ("Balia'mah Ruins", (127, 1434, (527, 883, 542, 893), 45)),
    ("Ziata'jai Ruins", (128, 1434, (522, 888, 534, 896), 34)),
    ("Mizjah Ruins", (129, 1434, (510, 882, 522, 890), 25)),
    ("Jaguero Isle", (297, 1434, (505, 941, 535, 961), 193)),
    ("Crystalvein Mine · Surface", (310, 1434, (516, 906, 531, 916), 52)),
    ("Ruins of Aboraz", (311, 1434, (512, 916, 530, 928), 59)),
    ("Janeiro's Point", (312, 1434, (484, 933, 496, 941), 20)),
    ("Ruins of Jubuwal", (477, 1434, (506, 908, 518, 916), 21)),
    ("The Cape of Stranglethorn", (1577, 1434, (464, 894, 551, 952), 616)),
    ("Mistvale Valley", (1737, 1434, (500, 926, 518, 938), 67)),
    ("Nek'mani Wellspring", (1738, 1434, (494, 923, 506, 931), 22)),
    ("Bloodsail Compound", (1739, 1434, (479, 905, 503, 921), 67)),
    ("Venture Co. Base Camp", (1740, 1434, (519, 866, 543, 882), 117)),
    ("Gurubashi Arena", (1741, 1434, (491, 899, 521, 919), 156)),
    ("Spirit Den", (1742, 1434, (507, 922, 516, 928), 6)),
    ("Venture Co. Operations Center · Surface", (1760, 1434, (522, 867, 531, 873), 8)),
    ("Battle Ring", (2177, 1434, (499, 905, 508, 911), 13)),
    ("Yojamba Isle", (3357, 1434, (466, 862, 481, 872), 48)),
))

EASTERN_PLAGUELANDS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/eastern-plaguelands/map/"
EASTERN_PLAGUELANDS_TERRAIN_DETAILS = tuple((EASTERN_PLAGUELANDS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("The Fungal Vale", (2258, 1423, (613, 432, 634, 446), 121)),
    ("The Marris Stead", (2260, 1423, (601, 451, 616, 461), 57)),
    ("The Undercroft · Surface", (2261, 1423, (600, 459, 621, 473), 98)),
    ("Darrowshire", (2262, 1423, (613, 460, 634, 474), 152)),
    ("Crown Guard Tower", (2263, 1423, (618, 452, 630, 460), 45)),
    ("Corin's Crossing", (2264, 1423, (637, 443, 658, 457), 90)),
    ("Scarlet Base Camp", (2265, 1423, (649, 458, 664, 468), 57)),
    ("Tyr's Hand", (2266, 1423, (661, 452, 688, 470), 196)),
    ("Light's Hope Chapel · Surface", (2268, 1423, (662, 437, 683, 451), 94)),
    ("Browman Mill", (2269, 1423, (658, 430, 676, 442), 59)),
    ("The Noxious Glade", (2270, 1423, (662, 422, 689, 440), 166)),
    ("Eastwall Tower", (2271, 1423, (646, 428, 664, 440), 78)),
    ("Northdale", (2272, 1423, (652, 415, 673, 429), 146)),
    ("Zul'Mashar", (2273, 1423, (646, 402, 670, 418), 200)),
    ("Northpass Tower", (2275, 1423, (636, 413, 648, 421), 32)),
    ("Quel'Lithien Lodge", (2276, 1423, (630, 406, 648, 418), 67)),
    ("Plaguewood", (2277, 1423, (589, 407, 634, 437), 881)),
    ("Thondroril River", (2619, 1423, (580, 425, 634, 461), 133)),
    ("Lake Mereldar", (2621, 1423, (636, 454, 660, 470), 145)),
    ("Pestilent Scar", (2622, 1423, (653, 439, 674, 453), 76)),
    ("The Infectis Scar", (2623, 1423, (630, 445, 648, 457), 80)),
    ("Blackwood Lake", (2624, 1423, (626, 428, 647, 442), 115)),
    ("Terrordale", (2627, 1423, (586, 417, 604, 429), 78)),
))

FERALAS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/feralas/map/"
FERALAS_TERRAIN_DETAILS = tuple((FERALAS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Thalanaar", (489, 1444, (529, 643, 541, 651), 10)),
    ("Camp Mojache", (1099, 1444, (497, 638, 515, 650), 62)),
    ("Grimtotem Compound", (1100, 1444, (483, 632, 501, 644), 89)),
    ("The Writhing Deep · Surface", (1101, 1444, (491, 661, 518, 679), 210)),
    ("Wildwind Lake", (1102, 1444, (495, 641, 516, 655), 47)),
    ("Gordunni Outpost · Surface", (1103, 1444, (497, 617, 524, 635), 172)),
    ("Feral Scar Vale · Surface", (1105, 1444, (455, 656, 470, 666), 73)),
    ("Frayfeather Highlands", (1106, 1444, (444, 670, 477, 692), 152)),
    ("Dream Bough", (1111, 1444, (448, 592, 463, 602), 34)),
    ("Jademir Lake", (1112, 1444, (441, 586, 471, 606), 247)),
    ("Oneiros", (1113, 1444, (448, 602, 466, 614), 94)),
    ("Ruins of Ravenwind", (1114, 1444, (417, 584, 453, 608), 466)),
    ("Rage Scar Hold · Surface", (1115, 1444, (452, 622, 464, 630), 23)),
    ("Feathermoon Stronghold", (1116, 1444, (401, 635, 428, 653), 174)),
    ("Ruins of Solarsal", (1117, 1444, (392, 647, 422, 667), 327)),
    ("The Twin Colossals", (1119, 1444, (401, 583, 485, 639), 1024)),
    ("Sardor Isle", (1120, 1444, (377, 621, 446, 667), 1061)),
    ("High Wilderness", (1136, 1444, (426, 637, 510, 693), 472)),
    ("Lower Wilds", (1137, 1444, (495, 629, 540, 659), 503)),
    ("Lariss Pavilion", (2518, 1444, (501, 630, 516, 640), 50)),
    ("Woodpaw Hills", (2519, 1444, (476, 651, 518, 679), 401)),
    ("Woodpaw Den · Surface", (2520, 1444, (480, 652, 492, 660), 34)),
    ("Verdantis River", (2521, 1444, (467, 648, 491, 664), 55)),
    ("Ruins of Isildien", (2522, 1444, (447, 656, 501, 692), 434)),
))

AZSHARA_TERRAIN_REFERENCE = "https://wowfdb.com/zones/azshara/map/"
AZSHARA_TERRAIN_DETAILS = tuple((AZSHARA_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Blackmaw Hold", (1216, 1447, (658, 376, 682, 392), 170)),
    ("Legashi Encampment", (1219, 1447, (680, 360, 713, 382), 288)),
    ("Thalassian Base Camp", (1220, 1447, (685, 373, 703, 385), 112)),
    ("Ruins of Eldarath", (1221, 1447, (641, 389, 692, 423), 389)),
    ("Hetaera's Clutch · Surface", (1222, 1447, (683, 395, 716, 417), 196)),
    ("Temple of Zin-Malor · Surface", (1223, 1447, (661, 399, 682, 413), 76)),
    ("Bear's Head", (1224, 1447, (648, 389, 669, 403), 138)),
    ("Ursolan", (1225, 1447, (662, 368, 698, 392), 240)),
    ("Temple of Arkkoran · Surface", (1226, 1447, (714, 387, 741, 405), 268)),
    ("The Shattered Strand", (1228, 1447, (673, 366, 745, 414), 604)),
    ("Tower of Eldara", (1229, 1447, (737, 378, 758, 392), 83)),
    ("Southridge Beach", (1231, 1447, (671, 401, 731, 441), 561)),
    ("Ravencrest Monument", (1232, 1447, (703, 429, 730, 447), 141)),
    ("Forlorn Ridge", (1233, 1447, (642, 414, 669, 432), 256)),
    ("Lake Mennar", (1234, 1447, (650, 419, 689, 445), 337)),
    ("Shadowsong Shrine", (1235, 1447, (625, 420, 640, 430), 27)),
    ("Haldarr Encampment", (1236, 1447, (629, 405, 653, 421), 105)),
    ("Valormok", (1237, 1447, (633, 394, 654, 408), 81)),
    ("Bitter Reaches", (2497, 1447, (704, 360, 743, 386), 430)),
    ("Talrendis Point", (3137, 1447, (623, 428, 632, 434), 11)),
    ("Rethress Sanctum", (3138, 1447, (700, 443, 709, 449), 14)),
    ("Legashi Stronghold", (16234, 1447, (701, 361, 722, 375), 130)),
    ("Thalassian Vanguard Camp", (16577, 1447, (707, 376, 722, 386), 50)),
))

MULGORE_TERRAIN_REFERENCE = "https://wowfdb.com/zones/mulgore/map/"
MULGORE_TERRAIN_DETAILS = tuple((MULGORE_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Red Cloud Mesa", (220, 1412, (505, 592, 550, 622), 727)),
    ("Camp Narache", (221, 1412, (514, 596, 523, 602), 16)),
    ("Bloodhoof Village", (222, 1412, (513, 574, 534, 588), 60)),
    ("Stonebull Lake", (223, 1412, (508, 567, 544, 591), 192)),
    ("Ravaged Caravan", (224, 1412, (528, 565, 540, 573), 27)),
    ("Red Rocks", (225, 1412, (530, 536, 557, 554), 130)),
    ("Brambleblade Ravine · Surface", (358, 1412, (535, 595, 559, 611), 193)),
    ("The Venture Co. Mine · Surface", (360, 1412, (536, 566, 551, 576), 40)),
    ("Winterhoof Water Well", (396, 1412, (526, 583, 541, 593), 37)),
    ("Thunderhorn Water Well", (397, 1412, (512, 561, 527, 571), 39)),
    ("Wildmane Water Well", (398, 1412, (509, 529, 524, 539), 37)),
    ("Bael'dun Digsite", (404, 1412, (493, 565, 508, 575), 50)),
    ("Galak Camp", (474, 1412, (538, 573, 562, 589), 83)),
    ("Kodo Rock", (637, 1412, (529, 599, 538, 605), 9)),
    ("Palemane Rock · Surface", (818, 1412, (498, 580, 510, 588), 36)),
    ("Windfury Ridge", (819, 1412, (519, 522, 540, 536), 135)),
    ("The Golden Plains", (820, 1412, (503, 533, 554, 567), 554)),
    ("The Rolling Plains", (821, 1412, (537, 582, 561, 598), 194)),
    ("Gloomrise", (17044, 1412, (492, 510, 507, 520), 51)),
    ("Skywatcher Plateau", (17045, 1412, (487, 517, 517, 537), 160)),
    ("Camp Gev'rek", (17223, 1412, (493, 527, 505, 535), 20)),
))

HINTERLANDS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/the-hinterlands/map/"
HINTERLANDS_TERRAIN_DETAILS = tuple((HINTERLANDS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("The Overlook Cliffs", (307, 1425, (578, 480, 674, 544), 1060)),
    ("Aerie Peak · Surface", (348, 1425, (567, 498, 582, 508), 81)),
    ("Wildhammer Keep · Surface", (349, 1425, (571, 499, 580, 505), 11)),
    ("Quel'Danil Lodge · Surface", (350, 1425, (586, 497, 604, 509), 97)),
    ("Skulk Rock · Surface", (351, 1425, (618, 495, 636, 507), 90)),
    ("Zun'watha", (352, 1425, (579, 510, 591, 518), 40)),
    ("Shadra'Alor", (353, 1425, (587, 516, 611, 532), 166)),
    ("Jintha'Alor · Surface", (354, 1425, (614, 515, 647, 537), 318)),
    ("The Altar of Zul", (355, 1425, (603, 512, 624, 526), 143)),
    ("Seradane", (356, 1425, (610, 472, 655, 502), 504)),
    ("Featherbeard's Hovel · Surface", (1880, 1425, (570, 507, 579, 513), 15)),
    ("Shindigger's Camp", (1881, 1425, (585, 502, 594, 508), 12)),
    ("Plaguemist Ravine", (1882, 1425, (572, 486, 599, 504), 61)),
    ("Valorwind Lake", (1883, 1425, (599, 508, 614, 518), 61)),
    ("Agol'watha", (1884, 1425, (605, 495, 620, 505), 63)),
    ("Hiri'watha", (1885, 1425, (589, 508, 604, 518), 33)),
    ("The Creeping Ruin", (1886, 1425, (610, 504, 622, 512), 30)),
    ("Bogen's Ledge · Surface", (1887, 1425, (582, 514, 597, 524), 34)),
    ("Shaol'watha", (1917, 1425, (637, 504, 649, 512), 28)),
    ("Revantusk Village", (3317, 1425, (642, 524, 657, 534), 62)),
))

DUSTWALLOW_TERRAIN_REFERENCE = "https://wowfdb.com/zones/dustwallow-marsh/map/"
DUSTWALLOW_TERRAIN_DETAILS = tuple((DUSTWALLOW_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Shady Rest Inn", (403, 1445, (585, 622, 591, 626), 4)),
    ("Brackenwall Village", (496, 1445, (589, 600, 604, 610), 57)),
    ("Swamplight Manor", (497, 1445, (625, 597, 634, 603), 8)),
    ("Bloodfen Burrow · Surface", (498, 1445, (587, 638, 599, 646), 39)),
    ("Darkmist Cavern · Surface", (499, 1445, (585, 588, 606, 602), 74)),
    ("Beezil's Wreck", (501, 1445, (612, 622, 639, 640), 116)),
    ("Witch Hill", (502, 1445, (609, 591, 645, 615), 274)),
    ("Sentry Point", (503, 1445, (630, 613, 639, 619), 10)),
    ("North Point Tower", (504, 1445, (610, 595, 619, 601), 9)),
    ("Lost Point", (506, 1445, (593, 626, 602, 632), 9)),
    ("Bluefen", (507, 1445, (589, 578, 619, 598), 204)),
    ("Stonemaul Ruins", (508, 1445, (604, 638, 616, 646), 37)),
    ("The Den of Flame · Surface", (509, 1445, (596, 635, 611, 645), 48)),
    ("The Dragonmurk", (510, 1445, (580, 634, 628, 666), 473)),
    ("Wyrmbog", (511, 1445, (599, 642, 638, 668), 492)),
    ("Theramore Isle", (513, 1445, (632, 616, 665, 638), 249)),
    ("Dustwallow Bay", (516, 1445, (600, 600, 651, 634), 421)),
    ("Tidefury Cove", (517, 1445, (618, 631, 645, 649), 122)),
    ("Dreadmurk Shore", (518, 1445, (604, 574, 673, 620), 685)),
    ("Alcaz Island", (2079, 1445, (643, 577, 685, 605), 531)),
    ("The Quagmire", (2302, 1445, (591, 613, 630, 639), 407)),
))

STONETALON_TERRAIN_REFERENCE = "https://wowfdb.com/zones/stonetalon-mountains/map/"
STONETALON_TERRAIN_DETAILS = tuple((STONETALON_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Sun Rock Retreat", (460, 1442, (473, 476, 494, 490), 119)),
    ("Windshear Crag", (461, 1442, (485, 458, 545, 498), 732)),
    ("Cragpool Lake", (463, 1442, (501, 458, 519, 470), 107)),
    ("Mirkfallon Lake", (464, 1442, (471, 453, 504, 475), 301)),
    ("The Charred Vale", (465, 1442, (444, 478, 480, 502), 411)),
    ("The Talon Den · Surface", (468, 1442, (451, 433, 466, 443), 49)),
    ("Greatwood Vale", (469, 1442, (513, 500, 546, 522), 248)),
    ("Blackwolf River", (636, 1442, (502, 467, 526, 483), 93)),
    ("Webwinder Path", (1076, 1442, (469, 472, 535, 516), 380)),
    ("The Talondeep Path · Surface", (1277, 1442, (522, 458, 543, 472), 129)),
    ("Grimtotem Post", (2537, 1442, (519, 502, 534, 512), 78)),
    ("Camp Aparaje", (2538, 1442, (520, 508, 535, 518), 46)),
    ("Malaka'jin · Surface", (2539, 1442, (512, 510, 530, 522), 54)),
    ("Boulderslide Ravine · Surface", (2540, 1442, (498, 509, 516, 521), 82)),
    ("Sishir Canyon", (2541, 1442, (483, 489, 504, 503), 114)),
))

DESOLACE_TERRAIN_REFERENCE = "https://wowfdb.com/zones/desolace/map/"
DESOLACE_TERRAIN_DETAILS = tuple((DESOLACE_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Kodo Graveyard", (596, 1443, (441, 543, 465, 559), 151)),
    ("Ghost Walker Post", (597, 1443, (449, 543, 467, 555), 61)),
    ("Thunder Axe Fortress · Surface", (599, 1443, (447, 515, 471, 531), 163)),
    ("Mannoroc Coven", (602, 1443, (438, 558, 471, 580), 269)),
    ("Sargeron", (603, 1443, (469, 504, 505, 528), 303)),
    ("Magram Village", (604, 1443, (465, 555, 498, 577), 294)),
    ("Gelkis Village", (606, 1443, (422, 567, 449, 585), 165)),
    ("Valley of Spears", (607, 1443, (415, 541, 445, 561), 247)),
    ("Nijel's Point", (608, 1443, (462, 499, 486, 515), 115)),
    ("Kolkar Village", (609, 1443, (469, 530, 499, 550), 213)),
    ("Shadowbreak Ravine", (2198, 1443, (484, 563, 502, 575), 71)),
    ("Tethris Aran", (2404, 1443, (444, 500, 465, 514), 73)),
    ("Ethel Rethor", (2405, 1443, (428, 518, 449, 532), 87)),
    ("Ranazjar Isle", (2406, 1443, (418, 502, 430, 510), 36)),
    ("Kormek's Hut · Surface", (2407, 1443, (462, 529, 474, 537), 17)),
    ("Shadowprey Village", (2408, 1443, (409, 555, 427, 567), 83)),
    ("Scrabblescrew's Camp", (2617, 1443, (461, 547, 476, 557), 42)),
))

TANARIS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/tanaris/map/"
TANARIS_TERRAIN_DETAILS = tuple((TANARIS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Gadgetzan", (976, 1446, (614, 716, 638, 732), 120)),
    ("Zul'Farrak · Surface", (978, 1446, (570, 690, 615, 720), 469)),
    ("Sandsorrow Watch", (979, 1446, (582, 712, 618, 736), 409)),
    ("Thistleshrub Valley", (980, 1446, (564, 771, 591, 789), 148)),
    ("The Gaping Chasm · Surface", (981, 1446, (606, 769, 654, 801), 561)),
    ("The Noxious Lair · Surface", (982, 1446, (564, 731, 612, 763), 399)),
    ("Dunemaul Compound · Surface", (983, 1446, (586, 754, 619, 776), 236)),
    ("Eastmoon Ruins", (984, 1446, (598, 766, 628, 786), 209)),
    ("Waterspring Field", (985, 1446, (620, 723, 671, 757), 459)),
    ("Zalashji's Den · Surface", (986, 1446, (654, 729, 666, 737), 32)),
    ("Wavestrider Beach", (988, 1446, (623, 704, 698, 754), 348)),
    ("Valley of the Watchers", (990, 1446, (581, 784, 608, 802), 180)),
    ("Southmoon Ruins", (992, 1446, (584, 773, 623, 799), 248)),
    ("Lost Rigger Cove · Surface", (1336, 1446, (645, 736, 696, 770), 522)),
    ("Noonshade Ruins", (1937, 1446, (630, 710, 657, 728), 173)),
    ("Broken Pillar", (1938, 1446, (618, 743, 642, 759), 149)),
    ("Abyssal Sands", (1939, 1446, (591, 733, 633, 761), 617)),
    ("Southbreak Shore", (1940, 1446, (638, 755, 689, 789), 651)),
))

SILITHUS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/silithus/map/"
SILITHUS_TERRAIN_DETAILS = tuple((SILITHUS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("The Scarab Wall", (2737, 1451, (458, 749, 473, 759), 56)),
    ("Southwind Village", (2738, 1451, (488, 718, 515, 736), 196)),
    ("Twilight Base Camp", (2739, 1451, (469, 717, 484, 727), 50)),
    ("The Crystal Vale · Surface", (2740, 1451, (450, 693, 471, 707), 107)),
    ("The Scarab Dais", (2741, 1451, (459, 751, 468, 757), 14)),
    ("Hive'Ashi · Surface", (2742, 1451, (462, 691, 513, 725), 454)),
    ("Hive'Zora · Surface", (2743, 1451, (444, 718, 480, 742), 346)),
    ("Hive'Regal · Surface", (2744, 1451, (476, 733, 515, 759), 406)),
    ("Valor's Rest", (3077, 1451, (513, 698, 528, 708), 49)),
    ("The Swarming Pillar", (3097, 1451, (481, 718, 499, 730), 79)),
    ("Twilight Post", (3098, 1451, (454, 708, 472, 720), 47)),
    ("Twilight Outpost", (3099, 1451, (451, 746, 460, 752), 19)),
    ("Ravaged Twilight Camp", (3100, 1451, (454, 694, 463, 700), 16)),
    ("Bones of Grakkarond", (3257, 1451, (478, 724, 493, 734), 25)),
    ("Cenarion Hold", (3425, 1451, (482, 711, 497, 721), 51)),
    ("Staghelm Point", (3426, 1451, (494, 697, 518, 713), 99)),
    ("Bronzebeard Encampment", (3427, 1451, (474, 750, 483, 756), 12)),
))

THOUSAND_NEEDLES_TERRAIN_REFERENCE = "https://wowfdb.com/zones/thousand-needles/map/"
THOUSAND_NEEDLES_TERRAIN_DETAILS = tuple((THOUSAND_NEEDLES_TERRAIN_REFERENCE, name, target) for name, target in (
    ("The Shimmering Flats", (439, 1441, (588, 672, 657, 718), 864)),
    ("The Rustmaul Dig Site · Surface", (479, 1441, (606, 699, 624, 711), 75)),
    ("Camp E'thok", (480, 1441, (539, 643, 557, 655), 58)),
    ("Splithoof Crag", (481, 1441, (572, 657, 590, 669), 65)),
    ("Highperch", (482, 1441, (530, 655, 554, 671), 119)),
    ("The Screeching Canyon", (483, 1441, (552, 667, 573, 681), 108)),
    ("Freewind Post", (484, 1441, (574, 669, 595, 683), 77)),
    ("The Great Lift", (485, 1441, (561, 647, 573, 655), 16)),
    ("Darkcloud Pinnacle · Surface", (2097, 1441, (556, 651, 586, 671), 189)),
    ("Whitereach Post", (2237, 1441, (548, 657, 557, 663), 15)),
    ("Mirage Raceway", (2240, 1441, (607, 677, 655, 709), 415)),
    ("Windbreak Canyon", (2303, 1441, (588, 665, 609, 679), 93)),
    ("Ironstone Camp", (3037, 1441, (610, 684, 619, 690), 8)),
    ("Weazel's Crater", (3038, 1441, (623, 682, 635, 690), 32)),
    ("Tahonda Ruins", (3039, 1441, (622, 704, 634, 712), 22)),
))

FELWOOD_TERRAIN_REFERENCE = "https://wowfdb.com/zones/felwood/map/"
FELWOOD_TERRAIN_DETAILS = tuple((FELWOOD_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Deadwood Village", (1761, 1448, (533, 396, 557, 412), 122)),
    ("Felpaw Village", (1762, 1448, (557, 300, 581, 316), 122)),
    ("Jaedenar", (1763, 1448, (516, 358, 537, 372), 149)),
    ("Bloodvenom River", (1764, 1448, (517, 347, 535, 359), 47)),
    ("Bloodvenom Falls", (1765, 1448, (528, 348, 546, 360), 50)),
    ("Shatter Scar Vale", (1766, 1448, (523, 333, 556, 355), 277)),
    ("Irontree Woods", (1767, 1448, (531, 312, 573, 340), 452)),
    ("Timbermaw Hold · Surface", (1769, 1448, (566, 303, 584, 315), 26)),
    ("Bloodvenom Post ", (1997, 1448, (515, 353, 530, 363), 27)),
    ("Talonbranch Glade ", (1998, 1448, (559, 317, 583, 333), 160)),
    ("Morlos'Aran", (2478, 1448, (548, 390, 572, 406), 155)),
    ("Emerald Sanctuary", (2479, 1448, (541, 385, 559, 397), 60)),
    ("Jadefire Glen", (2480, 1448, (520, 387, 547, 405), 114)),
    ("Ruins of Constellas", (2481, 1448, (510, 366, 543, 388), 240)),
    ("Jadefire Run", (2618, 1448, (523, 309, 550, 327), 166)),
))

UNGORO_TERRAIN_REFERENCE = "https://wowfdb.com/zones/un-goro-crater/map/"
UNGORO_TERRAIN_DETAILS = tuple((UNGORO_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Fire Plume Ridge · Surface", (537, 1449, (536, 717, 566, 737), 232)),
    ("Lakkari Tar Pits", (538, 1449, (533, 692, 578, 722), 560)),
    ("Terror Run", (539, 1449, (516, 736, 555, 762), 350)),
    ("The Slithering Scar · Surface", (540, 1449, (536, 742, 569, 764), 215)),
    ("Marshal's Refuge", (541, 1449, (539, 692, 554, 702), 61)),
    ("Fungal Rock · Surface", (542, 1449, (560, 699, 572, 707), 29)),
    ("Golakka Hot Springs", (543, 1449, (513, 721, 540, 739), 345)),
    ("The Marshlands", (1942, 1449, (545, 722, 602, 760), 738)),
    ("Ironstone Plateau", (1943, 1449, (574, 711, 595, 725), 86)),
))

WINTERSPRING_TERRAIN_REFERENCE = "https://wowfdb.com/zones/winterspring/map/"
WINTERSPRING_TERRAIN_DETAILS = tuple((WINTERSPRING_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Frostsaber Rock", (2241, 1452, (609, 260, 654, 290), 539)),
    ("The Hidden Grove · Surface", (2242, 1452, (650, 272, 668, 284), 73)),
    ("Timbermaw Post", (2243, 1452, (595, 309, 622, 327), 186)),
    ("Winterfall Village", (2244, 1452, (650, 296, 677, 314), 219)),
    ("Mazthoril · Surface", (2245, 1452, (632, 320, 659, 338), 258)),
    ("Frostfire Hot Springs", (2246, 1452, (578, 297, 611, 319), 330)),
    ("Ice Thistle Hills · Surface", (2247, 1452, (640, 308, 685, 338), 299)),
    ("Dun Mandarr · Surface", (2248, 1452, (638, 335, 656, 347), 112)),
    ("Frostwhisper Gorge", (2249, 1452, (639, 344, 669, 364), 298)),
    ("Owl Wing Thicket", (2250, 1452, (649, 335, 673, 351), 161)),
    ("Lake Kel'Theril", (2251, 1452, (622, 305, 646, 321), 165)),
    ("The Ruins of Kel'Theril", (2252, 1452, (622, 314, 646, 330), 151)),
    ("Starfall Village", (2253, 1452, (614, 286, 647, 308), 167)),
    ("Everlook", (2255, 1452, (643, 303, 661, 315), 89)),
))

ZONE_BOUNDARY_TERRAIN_DETAILS = (
    ("https://wowfdb.com/zones/redridge-mountains/map/", "Three Corners", (1002, 1433, (563, 792, 596, 814), 192)),
    ("https://wowfdb.com/zones/swamp-of-sorrows/map/", "Misty Reed Strand", (300, 1435, (578, 799, 650, 847), 270)),
    ("https://wowfdb.com/zones/stonetalon-mountains/map/", "Stonetalon Peak", (467, 1442, (443, 424, 485, 452), 628)),
    ("https://wowfdb.com/zones/desolace/map/", "Sar'theris Strand", (598, 1443, (400, 495, 526, 579), 1358)),
    ("https://wowfdb.com/zones/feralas/map/", "The Forgotten Coast", (1108, 1444, (384, 586, 609, 736), 2017)),
    ("https://wowfdb.com/zones/feralas/map/", "Isle of Dread", (1121, 1444, (368, 663, 464, 727), 2677)),
    ("https://wowfdb.com/zones/azshara/map/", "Southfury River", (878, 1447, (611, 393, 713, 461), 169)),
    ("https://bytetavern.com/wow-forever-shapers-terrace-guide/", "The Shaper's Terrace · Surface", (16985, 1449, (528, 673, 570, 701), 573)),
    ("https://wowfdb.com/zones/darnassus/map/", "Cenarion Enclave · Surface", (1658, 1457, (424, 196, 454, 216), 128)),
    ("https://wowfdb.com/zones/darnassus/map/", "Craftsmen's Terrace · Surface", (1659, 1457, (431, 198, 455, 214), 96)),
    ("https://wowfdb.com/zones/darnassus/map/", "The Temple Gardens · Surface", (1661, 1457, (424, 211, 451, 229), 137)),
    ("https://wowfdb.com/zones/darnassus/map/", "Tradesmen's Terrace · Surface", (1662, 1457, (430, 212, 454, 228), 106)),
)

ALTERAC_TERRAIN_REFERENCE = "https://wowfdb.com/zones/alterac-mountains/map/"
ALTERAC_TERRAIN_DETAILS = tuple((ALTERAC_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Lordamere Internment Camp", (278, 1416, (494, 512, 509, 522), 49)),
    ("Strahnbrad", (280, 1416, (531, 487, 546, 497), 61)),
    ("Ruins of Alterac", (281, 1416, (502, 482, 538, 506), 227)),
    ("Crushridge Hold · Surface", (282, 1416, (523, 486, 538, 496), 39)),
    ("Slaughter Hollow · Surface", (283, 1416, (517, 480, 535, 492), 52)),
    ("The Uplands", (284, 1416, (512, 468, 545, 490), 225)),
    ("Lordamere Lake", (1339, 1416, (489, 468, 531, 496), 165)),
    ("Gallows' Corner", (1357, 1416, (521, 491, 542, 505), 77)),
    ("Gavin's Naze", (1677, 1416, (507, 506, 525, 518), 46)),
    ("Sofera's Naze", (1678, 1416, (527, 497, 545, 509), 41)),
    ("Corrahn's Dagger", (1679, 1416, (515, 503, 539, 519), 83)),
    ("The Headland", (1680, 1416, (511, 508, 532, 522), 55)),
    ("Misty Shore", (1681, 1416, (501, 484, 522, 498), 46)),
    ("Dandred's Fold", (1682, 1416, (511, 470, 532, 484), 87)),
    ("Growless Cave · Surface", (1683, 1416, (512, 499, 530, 511), 73)),
    ("Chillwind Point", (1684, 1416, (533, 481, 572, 507), 152)),
    ("Ravenholdt Manor", (3486, 1416, (551, 506, 566, 516), 29)),
    ("Old Dalaran Ruins", (17707, 1416, (497, 493, 521, 509), 66)),
))

ARATHI_TERRAIN_REFERENCE = "https://wowfdb.com/zones/arathi-highlands/map/"
ARATHI_TERRAIN_DETAILS = tuple((ARATHI_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Northfold Manor", (313, 1417, (563, 528, 584, 542), 93)),
    ("Go'Shek Farm", (314, 1417, (593, 550, 614, 564), 97)),
    ("Dabyrie's Farmstead", (315, 1417, (587, 536, 608, 550), 103)),
    ("Boulderfist Hall · Surface", (316, 1417, (589, 566, 604, 576), 58)),
    ("Witherbark Village · Surface", (317, 1417, (594, 556, 624, 576), 297)),
    ("Drywhisker Gorge · Surface", (318, 1417, (616, 537, 634, 549), 67)),
    ("Refuge Pointe", (320, 1417, (579, 544, 597, 556), 73)),
    ("Hammerfall", (321, 1417, (605, 531, 632, 549), 108)),
    ("Stromgarde Keep · Surface", (324, 1417, (552, 555, 573, 569), 144)),
    ("Faldir's Cove", (327, 1417, (558, 569, 579, 583), 112)),
    ("Circle of East Binding", (333, 1417, (603, 532, 618, 542), 67)),
    ("Circle of West Binding", (334, 1417, (558, 532, 573, 542), 38)),
    ("Circle of Inner Binding", (335, 1417, (567, 552, 585, 564), 81)),
    ("Circle of Outer Binding", (336, 1417, (588, 548, 600, 556), 32)),
    ("Boulder'gor", (1858, 1417, (565, 540, 586, 554), 102)),
))

BADLANDS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/badlands/map/"
BADLANDS_TERRAIN_DETAILS = tuple((BADLANDS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Apocryphan's Rest", (337, 1418, (578, 713, 593, 723), 50)),
    ("Angor Fortress · Surface", (338, 1418, (598, 699, 616, 711), 57)),
    ("Lethlor Ravine", (339, 1418, (607, 699, 649, 727), 372)),
    ("Kargath", (340, 1418, (575, 706, 590, 716), 44)),
    ("Camp Kosh", (341, 1418, (617, 696, 629, 704), 31)),
    ("Camp Boff", (342, 1418, (613, 718, 628, 728), 50)),
    ("Camp Wurg", (343, 1418, (590, 712, 602, 720), 25)),
    ("Camp Cagg", (344, 1418, (575, 723, 596, 737), 82)),
    ("Agmond's End", (345, 1418, (603, 718, 621, 730), 67)),
    ("Hammertoe's Digsite", (346, 1418, (608, 701, 620, 709), 35)),
    ("Dustbelch Grotto · Surface", (347, 1418, (575, 727, 587, 735), 23)),
    ("Valley of Fangs", (1877, 1418, (601, 710, 616, 720), 61)),
    ("The Dustbowl", (1878, 1418, (582, 705, 606, 721), 200)),
    ("Mirage Flats", (1879, 1418, (589, 718, 610, 732), 165)),
))

WESTERN_PLAGUELANDS_TERRAIN_REFERENCE = "https://wowfdb.com/zones/western-plaguelands/map/"
WESTERN_PLAGUELANDS_TERRAIN_DETAILS = tuple((WESTERN_PLAGUELANDS_TERRAIN_REFERENCE, name, target) for name, target in (
    ("Hearthglen", (190, 1422, (544, 416, 568, 432), 181)),
    ("Northridge Lumber Camp", (192, 1422, (548, 431, 572, 447), 211)),
    ("Ruins of Andorhal", (193, 1422, (542, 460, 569, 478), 234)),
    ("Uther's Tomb", (196, 1422, (559, 476, 574, 486), 22)),
    ("Sorrow Hill", (197, 1422, (554, 471, 578, 487), 141)),
    ("The Weeping Cave · Surface", (198, 1422, (572, 439, 596, 455), 80)),
    ("Felstone Field", (199, 1422, (539, 451, 557, 463), 101)),
    ("Dalson's Tears", (200, 1422, (548, 447, 569, 461), 106)),
    ("Gahrron's Withering", (201, 1422, (570, 454, 591, 468), 95)),
    ("The Writhing Haunt", (202, 1422, (556, 459, 580, 475), 112)),
    ("The Bulwark", (813, 1422, (526, 451, 553, 469), 87)),
    ("Darrowmere Lake", (2297, 1422, (564, 459, 609, 489), 588)),
    ("Caer Darrow", (2298, 1422, (576, 467, 600, 483), 129)),
    ("Thondroril River", (2620, 1422, (558, 425, 612, 461), 85)),
    ("Chillwind Camp", (3197, 1422, (551, 481, 560, 487), 22)),
))

BARRENS_COAST_REGION_REFERENCE = "https://wowfdb.com/zones/the-barrens/map/"
BARRENS_COAST_REGION_DETAILS = tuple((BARRENS_COAST_REGION_REFERENCE, name, target) for name, target in (
    ("The Merchant Coast · Shore", (391, 1413, (598, 532, 673, 582), 773)),
))

BLASTED_LANDS_REGION_REFERENCE = "https://wowfdb.com/zones/blasted-lands/map/"
BLASTED_LANDS_REGION_DETAILS = tuple((BLASTED_LANDS_REGION_REFERENCE, name, target) for name, target in (
    ("The Dark Portal", (72, 1419, (595, 858, 619, 874), 214)),
    ("The Tainted Scar · Surface", (73, 1419, (557, 855, 617, 895), 600)),
    ("Dreadmaul Hold · Surface", (1437, 1419, (583, 832, 607, 848), 124)),
    ("Nethergarde Keep", (1438, 1419, (601, 835, 622, 849), 140)),
    ("Dreadmaul Post · Surface", (1439, 1419, (591, 853, 603, 861), 25)),
    ("Serpent's Coil · Surface", (1440, 1419, (604, 844, 622, 856), 53)),
    ("Altar of Storms", (1441, 1419, (582, 846, 594, 854), 35)),
    ("Garrison Armory · Surface", (1457, 1419, (603, 835, 612, 841), 9)),
    ("Rise of the Defiler", (2517, 1419, (589, 842, 607, 854), 60)),
))

COLDRIDGE_REGION_REFERENCE = "https://wowfdb.com/zones/dun-morogh/map/"
COLDRIDGE_REGION_DETAILS = tuple((COLDRIDGE_REGION_REFERENCE, name, target) for name, target in (
    ("Coldridge Pass · Surface", (800, 1426, (496, 687, 520, 703), 61)),
))

SEARING_GORGE_REGION_REFERENCE = "https://wowfdb.com/zones/searing-gorge/map/"
SEARING_GORGE_REGION_DETAILS = tuple((SEARING_GORGE_REGION_REFERENCE, name, target) for name, target in (
    ("The Cauldron", (246, 1427, (541, 709, 565, 725), 154)),
    ("Grimesilt Dig Site", (247, 1427, (558, 719, 570, 727), 32)),
    ("Firewatch Ridge · Surface", (1442, 1427, (527, 703, 551, 719), 143)),
    ("The Sea of Cinders", (1444, 1427, (546, 719, 570, 735), 110)),
    ("Blackrock Mountain · Surface", (1445, 1427, (539, 726, 554, 736), 42)),
    ("Thorium Point", (1446, 1427, (540, 703, 552, 711), 35)),
    ("Blackchar Cave · Surface", (1957, 1427, (528, 723, 543, 733), 41)),
    ("Tanner Camp", (1958, 1427, (557, 724, 572, 734), 42)),
    ("Dustfire Valley", (1959, 1427, (558, 698, 582, 714), 131)),
))

BURNING_STEPPES_REGION_REFERENCE = "https://wowfdb.com/zones/burning-steppes/map/"
BURNING_STEPPES_REGION_DETAILS = tuple((BURNING_STEPPES_REGION_REFERENCE, name, target) for name, target in (
    ("Dreadmaul Rock · Surface", (249, 1428, (574, 735, 607, 757), 148)),
    ("Ruins of Thaurissan", (250, 1428, (560, 732, 590, 752), 224)),
    ("Flame Crest · Surface", (251, 1428, (571, 734, 583, 742), 22)),
    ("Blackrock Stronghold · Surface", (252, 1428, (544, 735, 565, 749), 96)),
    ("The Pillar of Ash · Surface", (253, 1428, (559, 749, 574, 759), 46)),
    ("Blackrock Mountain · Surface", (254, 1428, (526, 732, 562, 756), 250)),
    ("Altar of Storms", (255, 1428, (525, 734, 543, 746), 76)),
    ("Blackrock Pass", (2417, 1428, (578, 759, 599, 773), 64)),
    ("Slither Rock · Surface", (2419, 1428, (595, 737, 607, 745), 29)),
    ("Terror Wing Path", (2420, 1428, (590, 733, 608, 766), 326)),
    ("Draco'dar", (2421, 1428, (523, 747, 553, 767), 187)),
))

DEADWIND_REGION_REFERENCE = "https://wowfdb.com/zones/deadwind-pass/map/"
DEADWIND_REGION_DETAILS = tuple((DEADWIND_REGION_REFERENCE, name, target) for name, target in (
    ("Deadwind Ravine", (2558, 1430, (555, 825, 579, 841), 90)),
    ("Ariden's Camp", (2560, 1430, (570, 821, 582, 829), 17)),
    ("The Vice · Surface", (2561, 1430, (563, 831, 593, 851), 113)),
    ("Karazhan · Surface", (2562, 1430, (563, 839, 581, 851), 111)),
    ("Morgan's Plot", (2563, 1430, (562, 841, 571, 847), 9)),
    ("Deadman's Crossing", (2697, 1430, (559, 822, 568, 828), 9)),
    ("Sleeping Gorge", (2938, 1430, (565, 828, 580, 838), 23)),
))

DUSKWOOD_REGION_REFERENCE = "https://wowfdb.com/zones/duskwood/map/"
DUSKWOOD_REGION_DETAILS = tuple((DUSKWOOD_REGION_REFERENCE, name, target) for name, target in (
    ("Darkshire", (42, 1431, (536, 823, 560, 839), 109)),
    ("Vul'Gol Ogre Mound · Surface", (93, 1431, (509, 838, 524, 848), 74)),
    ("Raven Hill", (94, 1431, (496, 829, 508, 837), 50)),
    ("Tranquil Gardens Cemetery", (121, 1431, (542, 836, 560, 848), 57)),
    ("The Rotting Orchard", (241, 1431, (529, 835, 547, 847), 70)),
    ("Brightwood Grove", (242, 1431, (521, 814, 554, 836), 247)),
    ("The Yorgen Farmstead", (245, 1431, (522, 839, 537, 849), 63)),
    ("Raven Hill Cemetery", (492, 1431, (493, 817, 514, 831), 115)),
    ("Addle's Stead", (536, 1431, (494, 835, 515, 849), 127)),
    ("The Darkened Bank", (799, 1431, (488, 804, 563, 854), 327)),
    ("Twilight Grove", (856, 1431, (513, 817, 537, 833), 145)),
    ("The Hushed Bank", (1097, 1431, (487, 818, 517, 838), 98)),
))

REDRIDGE_REGION_REFERENCE = "https://wowfdb.com/zones/redridge-mountains/map/"
REDRIDGE_REGION_DETAILS = tuple((REDRIDGE_REGION_REFERENCE, name, target) for name, target in (
    ("Lake Everstill", (68, 1433, (568, 783, 601, 805), 186)),
    ("Lakeshire", (69, 1433, (570, 783, 585, 793), 43)),
    ("Stonewatch", (70, 1433, (589, 782, 616, 800), 56)),
    ("Stonewatch Falls", (71, 1433, (603, 791, 618, 801), 69)),
    ("Redridge Canyons", (95, 1433, (566, 772, 590, 788), 112)),
    ("Tower of Ilgalar · Surface", (96, 1433, (607, 787, 616, 793), 9)),
    ("Alther's Mill", (97, 1433, (584, 781, 602, 793), 70)),
    ("Rethban Caverns · Surface", (98, 1433, (567, 779, 576, 785), 12)),
    ("Render's Camp", (996, 1433, (577, 769, 588, 779), 62)),
    ("Render's Valley", (997, 1433, (599, 799, 617, 811), 89)),
    ("Render's Rock · Surface", (998, 1433, (576, 770, 585, 776), 12)),
    ("Stonewatch Tower · Surface", (999, 1433, (591, 782, 609, 794), 34)),
    ("Galardell Valley", (1000, 1433, (596, 776, 626, 796), 156)),
    ("Lakeridge Highway", (1001, 1433, (572, 794, 599, 812), 167)),
))

STRANGLETHORN_COAST_REGION_REFERENCE = "https://wowfdb.com/zones/stranglethorn-vale/map/"
STRANGLETHORN_COAST_REGION_DETAILS = tuple((STRANGLETHORN_COAST_REGION_REFERENCE, name, target) for name, target in (
    ("Wild Shore · Coast and wrecks", (43, 1434, (482, 934, 542, 974), 791)),
    ("The Savage Coast · Shore", (301, 1434, (455, 854, 518, 896), 836)),
    ("The Crystal Shore · Shoreline", (302, 1434, (485, 910, 560, 960), 590)),
    ("Southern Savage Coast · Shore", (1578, 1434, (446, 889, 560, 965), 1027)),
))

SWAMP_OF_SORROWS_REGION_REFERENCE = "https://wowfdb.com/zones/swamp-of-sorrows/map/"
SWAMP_OF_SORROWS_REGION_DETAILS = tuple((SWAMP_OF_SORROWS_REGION_REFERENCE, name, target) for name, target in (
    ("Pool of Tears", (74, 1435, (614, 817, 638, 833), 152)),
    ("Stonard", (75, 1435, (601, 820, 619, 832), 64)),
    ("Fallow Sanctuary", (76, 1435, (610, 805, 628, 817), 49)),
    ("Misty Valley · Surface", (116, 1435, (579, 810, 597, 822), 93)),
    ("The Harborage", (657, 1435, (590, 811, 602, 819), 38)),
    ("Itharius's Cave · Surface", (1777, 1435, (579, 824, 597, 836), 57)),
    ("Sorrowmurk", (1778, 1435, (617, 814, 647, 834), 137)),
    ("Splinterspear Junction", (1780, 1435, (585, 819, 597, 827), 25)),
    ("Stagalbog", (1797, 1435, (613, 830, 637, 846), 81)),
    ("The Shifting Mire", (1798, 1435, (596, 808, 620, 824), 189)),
    ("Misty Reed Post", (1978, 1435, (630, 835, 639, 841), 11)),
))

WETLANDS_SURFACE_REGION_REFERENCE = "https://wowfdb.com/zones/wetlands/map/"
WETLANDS_SURFACE_REGION_DETAILS = tuple((WETLANDS_SURFACE_REGION_REFERENCE, name, target) for name, target in (
    ("Menethil Bay", (299, 1437, (529, 614, 559, 634), 133)),
    ("Ironbeard's Tomb · Surface", (309, 1437, (571, 591, 589, 603), 86)),
    ("Excavation Site: Wetlands · Surface", (17732, 1437, (554, 614, 590, 638), 404)),
))

AZSHARA_REEFS_REGION_REFERENCE = "https://wowfdb.com/zones/azshara/map/"
AZSHARA_REEFS_REGION_DETAILS = tuple((AZSHARA_REEFS_REGION_REFERENCE, name, target) for name, target in (
    ("Bay of Storms · Reefs", (1227, 1447, (675, 385, 762, 443), 1714)),
))

MOONGLADE_REGION_REFERENCE = "https://wowfdb.com/zones/moonglade/map/"
MOONGLADE_REGION_DETAILS = tuple((MOONGLADE_REGION_REFERENCE, name, target) for name, target in (
    ("Lake Elune'ara", (656, 1450, (573, 272, 603, 292), 161)),
    ("Nighthaven", (2361, 1450, (576, 265, 600, 281), 114)),
    ("Shrine of Remulos", (2362, 1450, (571, 272, 583, 280), 28)),
    ("Stormrage Barrow Dens · Surface", (2363, 1450, (591, 276, 612, 290), 105)),
))

VALLEY_OF_HEROES_REGION_REFERENCE = "https://wowfdb.com/zones/stormwind-city/map/"
VALLEY_OF_HEROES_REGION_DETAILS = tuple((VALLEY_OF_HEROES_REGION_REFERENCE, name, target) for name, target in (
    ("Valley of Heroes", (1617, 1453, (489, 774, 507, 786), 72)),
))

MOUNT_HYJAL_REGION_REFERENCE = "https://wowfdb.com/zones/mount-hyjal/map/"
MOUNT_HYJAL_REGION_DETAILS = tuple((MOUNT_HYJAL_REGION_REFERENCE, name, target) for name, target in (
    ("Elderwild", (16848, 2482, (541, 349, 565, 365), 113)),
    ("Summit of Eternity", (16849, 2482, (598, 334, 640, 362), 379)),
    ("Tainted Foothills", (16853, 2482, (592, 365, 619, 383), 218)),
    ("Dae'gun", (16866, 2482, (578, 335, 620, 363), 464)),
    ("Shrine of Aviana", (16867, 2482, (582, 356, 603, 370), 124)),
    ("Mourning's Rest", (16868, 2482, (552, 352, 579, 370), 112)),
    ("Felblood Scar", (17050, 2482, (572, 364, 602, 384), 211)),
    ("Malorne's Retreat", (17144, 2482, (560, 362, 584, 378), 165)),
    ("Cradle of Tranquility", (17145, 2482, (560, 344, 593, 366), 279)),
))

SHENDRALAS_REGION_REFERENCE = "https://wowfdb.com/zones/shen-dralas/map/"
SHENDRALAS_REGION_DETAILS = tuple((SHENDRALAS_REGION_REFERENCE, name, target) for name, target in (
    ("Valley of Bones", (2657, 2652, (462, 569, 492, 589), 276)),
    ("Magram Front", (16675, 2652, (484, 588, 493, 594), 20)),
    ("Outcast Hideaway", (16676, 2652, (466, 595, 478, 603), 21)),
    ("Bristleback Retreat", (16677, 2652, (480, 572, 504, 588), 149)),
    ("Evenshade's Overlook", (16678, 2652, (464, 581, 479, 591), 31)),
    ("Forlorn Gardens", (16742, 2652, (484, 592, 502, 604), 74)),
))

REGIONAL_TERRAIN_DETAILS = (EASTERN_PLAGUELANDS_TERRAIN_DETAILS + FERALAS_TERRAIN_DETAILS
                            + AZSHARA_TERRAIN_DETAILS + MULGORE_TERRAIN_DETAILS
                            + HINTERLANDS_TERRAIN_DETAILS + DUSTWALLOW_TERRAIN_DETAILS
                            + STONETALON_TERRAIN_DETAILS + DESOLACE_TERRAIN_DETAILS
                            + TANARIS_TERRAIN_DETAILS + SILITHUS_TERRAIN_DETAILS
                            + THOUSAND_NEEDLES_TERRAIN_DETAILS + FELWOOD_TERRAIN_DETAILS
                            + UNGORO_TERRAIN_DETAILS + WINTERSPRING_TERRAIN_DETAILS
                            + ZONE_BOUNDARY_TERRAIN_DETAILS + ALTERAC_TERRAIN_DETAILS
                            + ARATHI_TERRAIN_DETAILS + BADLANDS_TERRAIN_DETAILS
                            + WESTERN_PLAGUELANDS_TERRAIN_DETAILS + BARRENS_COAST_REGION_DETAILS
                            + BLASTED_LANDS_REGION_DETAILS + COLDRIDGE_REGION_DETAILS + SEARING_GORGE_REGION_DETAILS
                            + BURNING_STEPPES_REGION_DETAILS + DEADWIND_REGION_DETAILS + DUSKWOOD_REGION_DETAILS
                            + REDRIDGE_REGION_DETAILS + STRANGLETHORN_COAST_REGION_DETAILS + SWAMP_OF_SORROWS_REGION_DETAILS
                            + WETLANDS_SURFACE_REGION_DETAILS + AZSHARA_REEFS_REGION_DETAILS + MOONGLADE_REGION_DETAILS
                            + VALLEY_OF_HEROES_REGION_DETAILS + MOUNT_HYJAL_REGION_DETAILS + SHENDRALAS_REGION_DETAILS)

REVIEWED_LANDMARK_TERRAIN = (
    LANDMARK_TERRAIN_DETAILS + WETLANDS_TERRAIN_DETAILS + HILLSBRAD_TERRAIN_DETAILS
    + DUN_MOROGH_TERRAIN_DETAILS + LOCH_MODAN_LANDMARK_TERRAIN_DETAILS
    + ELWYNN_TERRAIN_DETAILS + WESTFALL_TERRAIN_DETAILS + COASTAL_TERRAIN_DETAILS
    + ZEPHRAS_ISLE_TERRAIN_DETAILS + RIVERGLADES_TERRAIN_DETAILS
    + TIRISFAL_TERRAIN_DETAILS + SILVERPINE_TERRAIN_DETAILS
    + ASHENVALE_TERRAIN_DETAILS + DUROTAR_TERRAIN_DETAILS
    + TELDRASSIL_TERRAIN_DETAILS + DARKSHORE_TERRAIN_DETAILS
    + BARRENS_TERRAIN_DETAILS + STRANGLETHORN_TERRAIN_DETAILS
)
# These named areas include tagged chunks beyond their zone illustration.
LANDMARK_CHUNKS_OUTSIDE_PARENT = {
    (2, 1436): 249,
    (230, 1421): 1,
    (294, 1424): 115,
    (298, 1437): 198,
    (368, 1411): 70,
    (374, 1411): 120,
    (414, 1440): 449,
    (452, 1439): 29,
    (702, 1438): 4,
    (815, 1413): 12,
    (1002, 1433): 8,
    (300, 1435): 1,
    (1658, 1457): 65,
    (1659, 1457): 32,
    (1661, 1457): 22,
    (1662, 1457): 8,
    (878, 1447): 21,
    (467, 1442): 20,
    (598, 1443): 6,
    (1108, 1444): 102,
    (1121, 1444): 126,
    (16985, 1449): 496,
    (987, 1446): 147,
    (1230, 1447): 134,
    (1256, 1447): 465,
    (17203, 1453): 384,
}
LOCH_DUSKWOOD_TERRAIN = (
    (LOCH_MODAN_SOURCE, (838, 1432, (580, 651, 595, 661), 28)),
    (LOCH_MODAN_SOURCE, (839, 1432, (581, 676, 596, 686), 19)),
    (DUSKWOOD_SOURCE, (576, 1431, (549, 815, 567, 827), 48)),
    (DUSKWOOD_SOURCE, (1098, 1431, (542, 815, 560, 827), 50)),
    (DUSKWOOD_SOURCE, (243, 1431, (493, 816, 508, 826), 28)),
)
STORMWIND_DISTRICTS = "https://theforeverguides.com/zones/stormwind/"
ORGRIMMAR_DISTRICTS = "https://allthings.how/ragefire-chasm-entrance-location-in-orgrimmar-world-of-warcraft/"
DARNASSUS_DISTRICTS = "https://forever.warcraftdb.com/data/zone/1457"
PVP_HALLS = "https://www.warcrafttavern.com/forever/guides/pvp-vendors/"
CITY_DISTRICTS = (
    (STORMWIND_DISTRICTS, 1453, 1519, 775971, 777418, (29, 46), 10047, 7962574, 21138,
     ("Stormwind Keep", "Cathedral of Light", "Dwarven District", "Mage Quarter")),
    (ORGRIMMAR_DISTRICTS, 1454, 1637, 782779, 786411, (39, 27), 165042, 7964229, 21142,
     ("Cleft of Shadow", "The Drag", "Valley of Wisdom")),
    (PVP_HALLS, 1453, 1519, 775971, 777418, (29, 46), 10047, 7962574, 21138,
     ("Champion's Hall",)),
    (PVP_HALLS, 1454, 1637, 782779, 786411, (39, 27), 165042, 7964229, 21142,
     ("Hall of Legends",)),
    (DARNASSUS_DISTRICTS, 1457, 1657, 782779, 783351, (26, 12), 352798, 113359, 1079,
     ("Tradesmen's Terrace", "Temple of the Moon", "The Temple Gardens", "Craftsmen's Terrace", "Cenarion Enclave")),
)
THUNDER_BLUFF_DISTRICTS = "https://wowhandbook.com/zones/kalimdor/thunder-bluff/"
ADDITIONAL_CITY_TERRAIN = (
    (THUNDER_BLUFF_DISTRICTS, (1639, 1456, (509, 538, 527, 550), 44)),
    (THUNDER_BLUFF_DISTRICTS, (1640, 1456, (497, 538, 515, 550), 48)),
    (THUNDER_BLUFF_DISTRICTS, (1641, 1456, (507, 548, 522, 558), 32)),
    (DARNASSUS_DISTRICTS, (1660, 1457, (434, 208, 449, 218), 19)),
)
# OpenMap source map, exact Forever dungeon map and root area, and reviewed surface zone.
CAVE_APPROACHES = {
    11: (43, 718, 1413),
    19: (189, 796, 1420),
    30: (90, 721, 1426),
    55: (36, 1581, 1436),
    67: (349, 2100, 1443),
    68: (349, 2100, 1443),
}
MAPS_FOREVER = "https://www.curseforge.com/wow/addons/maps-forever/files/10720967"
MAPS_FOREVER_HASH = "fe0364814f46b3b71369e4ea9ccce5e7ba4340adfda9e18fd2978c038ab31d1f"
FROSTMANE_HOVEL_SOURCE = "https://loreforeverwow.com/lore/subzone/frostmane-hovel"
ART_TABLES = {
    "UiMapArt": "4e41d771db74b6d6135ad695243ca054760cd8c163f6d7496582152908175fb8",
    "UiMapArtStyleLayer": "a8322f8c5c119f6c018ba47f750b42a8ad7f00f0881f4cec8ad36a35285af499",
    "UiMapArtTile": "5e72ffb01f2a54e44d80c40c5cb7ef6724e7c5d0e4cadc84a341227f4e683c74",
    "UiMapXMapArt": "81092d619701f0b31a3537129ec5667b38630b5291e211034971a1dde05678dc",
}
TILE_REVIEW = ("https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/"
               "tools/map-caves/minimap.py")
OPAQUE_BLOCK_TILE = 215101
OPAQUE_BLOCK_HASH = "1437e062db5506c77d3af79ffcf51860ecb7d22d32e1061626c138fbfe18c7e3"
OPAQUE_BLOCK_RECT = (28, 190, 118, 256)
OPAQUE_BLOCK_COLOR = (248, 252, 248, 255)
TABLES = {
    "Map": "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887",
    "UiMap": "1f4aac70eaac015b1d2d0ea0faf6e3d7fb2cf7afdf45e5bb6772d9b80a72346b",
    "UiMapAssignment": "79267e8be8034e47daab14350411b3acc0b1f64e86efc9d821a217497254ca0a",
    "AreaTable": "a27b4d7e8fecd42b8841ab57738fc503417fb8fceeb8015be78755540de060bf",
    "WMOAreaTable": "7c7d993af2639e903e429613e260b5871a99262d7777dc0cfc8063f695fd71f2",
    "WmoMinimapTexture": "0f4180245b26bf881b06f4f7d16e46e3c21b9d3cab979e1cc39dd568a75c928f",
}
# Area, parent UI map, terrain object tile, WDT column/row, placement, WMO file, name set.
CAVES = (
    (135, 1426, 777598, (30, 42), 349103, 111044, 1),
    (57, 1429, 777838, (31, 50), 210351, 110773, 3),
    (54, 1429, 778028, (32, 48), 71446, 111538, 3),
    (365, 1411, 786431, (39, 31), 176000, 111290, 3),
    (817, 1411, 786641, (40, 29), 250582, 111290, 2),
    (317, 1417, 778958, (37, 35), 493789, 111156, 1),
    (1517, 1418, 779188, (38, 44), 355584, 109834, 1),
    (1457, 1419, 779038, (37, 51), 398381, 110819, 1),
    (158, 1420, 777518, (30, 26), 126417, 110602, 3),
    (226, 1421, 777133, (28, 29), 65808843, 111538, 1),
    (198, 1422, 778728, (36, 27), 127328, 111186, 3),
    (1056, 1424, 777948, (32, 32), 475912, 111160, 1),
    (351, 1425, 779123, (38, 31), 170822, 111160, 2),
    (1443, 1427, 778203, (33, 43), 404723, 110833, 1),
    (998, 1433, 778638, (35, 48), 72860, 111185, 7),
    (106, 1434, 778253, (33, 53), 117279, 111211, 1),
    (310, 1434, 778268, (33, 56), 100387, 111194, 3),
    (1817, 1435, 779228, (38, 52), 398483, 111226, 1),
    (309, 1437, 778778, (36, 37), 101741, 110602, 4),
    (432, 1440, 785756, (36, 28), 236739, 110429, 2),
    (487, 1441, 785606, (35, 42), 69460539, 111304, 1),
    (1557, 1441, 785821, (36, 41), 282171, 111290, 1),
    (468, 1442, 783896, (28, 27), 70049859, 110393, 1),
    (2160, 1442, 784866, (32, 30), 209084, 110773, 2),
    (3157, 1442, 784636, (31, 31), 66604799, 111177, 2),
    (600, 1443, 783706, (27, 36), 497832, 111152, 1),
    (1105, 1444, 783966, (28, 41), 277232, 111165, 1),
    (3117, 1444, 783086, (24, 42), 288682, 111146, 2),
    (499, 1445, 785801, (36, 37), 73027, 111538, 2),
    (2158, 1445, 786481, (39, 41), 475727, 111194, 4),
    (1769, 1448, 785706, (36, 18), 372018, 111596, 1),
    (1770, 1448, 784821, (32, 21), 445701, 110411, 1),
    (2245, 1452, 786596, (40, 20), 493773, 113856, 1),
    (318, 1417, 779318, (39, 33), 398380, 111233, 2),
    (354, 1425, 779128, (38, 32), 398083, 111233, 3),
    (542, 1449, 785611, (35, 43), 301421, 111233, 1),
    (1017, 1437, 778968, (37, 37), 398079, 111194, 2),
    (1442, 1427, 778208, (33, 44), 392977, 111194, 1),
    (98, 1433, 778638, (35, 48), 398368, 111186, 1),
    (1768, 1448, 785271, (34, 19), 398484, 111211, 2),
    (2247, 1452, 786811, (41, 19), 349081, 111052, 2),
    (1115, 1444, 783956, (28, 39), 387503, 111181, 1),
    (1440, 1419, 779228, (38, 52), 335909, 110984, 2),
    (381, 1413, 786201, (38, 29), 234554, 110984, 1),
)
RENDERED_FACE_MAPS = {1440, 381, 364}
LEGACY_CAVE_TILE_REGISTRATION = {
    15737: 107196,   # Tower of Ilgalar
    125539: 113925,  # Thunderbrew Distillery
    118214: 113933,  # Stoutlager Inn
    125898: 106747,  # Gallows' End Tavern
    125899: 106787,  # Brill Town Hall
    135712: 7952345,  # Deepwater Tavern
    163106: 107196,  # Tower of Althalaxx
    199878: 114151,  # The Scarlet Basilica
    210351: 110773,  # Fargodeep Mine
    212869: 106761,  # The Tower of Arathor
    562500: 111365,  # Grosh'gok Compound
    596436: 116226,  # Silverwing Hold
    597166: 116236,  # Warsong Lumber Mill
    599012: 107973,  # Trollbane Hall
}
ELWYNN_MINE_CUTAWAYS = {
    (110773, 210351): (1529, {127868, 128597, 130148, 130307, 130308, 130315, 1053689, 8180086}),
    (111538, 71446): (1708, {127868, 127915, 128160, 128567, 128762, 130307, 130308, 130315, 189083}),
}
CAVE_ROOM_CUTAWAYS = ELWYNN_MINE_CUTAWAYS | {
    (111290, 176000): (1758, {128496, 128497, 128498, 128499, 128500, 128524, 128526, 128532, 128533}),
    (111290, 250582): (1758, {128496, 128497, 128498, 128499, 128500, 128524, 128526, 128532, 128533}),
    (111233, 398380): (8286, {128470, 128472, 128478, 128480, 128481, 128483, 128484}),
    (111233, 398083): (8286, {128470, 128472, 128478, 128480, 128481, 128483, 128484}),
}
CAVE_ROOM_MATERIAL_HASHES = {
    127868: "b72a9b72445a3914e80b29ba725635adf9b2a834061ce9cc374f218897d9ca01",
    127915: "9ea268660dd382c138d963b692cd1969ff7fa7f71fc7a57ccf82a43dfcd1fe9e",
    128160: "b1452685a2c8d57eaa1de734b255f9f0d3c05157f67e6d1559d54950fc0afa42",
    128470: "f7447890c44284c587270d862bedcabbdea903c788737242dbda7fda77b25695",
    128472: "082f68ce99cd1f38aab430783d5db4e125fc7964af91d31c3eccdb54a9ff70e8",
    128478: "6aa20e066bfc519aea83013bbd883fd8c120ef1c5c5cfc869d13a49d27403ea9",
    128480: "e3bc7f885bd2ec1362209fce8d7f268555e71baea88ba207e2ed5ac4935538ff",
    128481: "4cf8f1e514f29040e2ba63b0c6f6c1505f4ff04babcfd5a2c1e5508223c5463b",
    128483: "44eef6eedb330d299289ddb13649049dcc2e1e705a8df74264572df32a8c9194",
    128484: "9fdce6588dc274f91464c22d42946d1ac5b2e6b790d1ebc4d3d3133807b644be",
    128496: "a1e48e373a4b4dc45e542e37800a647698145bc9d85c311550b2b05c6b2c1101",
    128497: "6cdab8c184ec05b7f2a8d6eb05ecca274ae3a28acdec2c75a4f9178f12ea2965",
    128498: "c53102b0f18da39035e9666dec448ce67d43fe3e0fa2bc68e5f872ec091813d5",
    128499: "b1e51fcab35fc22ad1cf4b2764e402f317d88d30585115037a0e09ce34f8c456",
    128500: "d899c6771cf93e86d46fbb711905845e8617d77d7628af2db3d89a02f3627036",
    128524: "67e5f2d6068bb941c7af5f47a2ab06bc47c2f94ad60d912b6c7b9fd1f4684cff",
    128526: "0264e9c31ed8251bde80ef8753e986d0be4efb7df991e47361e8b1755de2079c",
    128532: "7b2fa9468114918e35e3a5949b6db536687940b7b815d51083356639426a2f01",
    128533: "cc1046753402655a426312c5c54914070543a0df0d69cb251689b471ca1a8700",
    128567: "c0fb800a22e4affc8aa8c9a4dbc57e35750a24448ff9d33dad95997121320cd9",
    128597: "6bfffe270841fdb7ee497c9e8c94d8e15ce33095357237ad884d522eb6fd7dbf",
    128762: "2014bf6ea7e7922ef6b60d3fcd20082c21dc38b067a37676f226726c97b0f659",
    130148: "ad59075c3c0002a23eb9ac74fd21f3f49c529f6eb3d6c49ca43fcbd178bebf64",
    130307: "6486d444e158eeedeeb9af04a2102d8641464453eea9b1772ae263643390cd4b",
    130308: "deb6f1a8deb2d396da75c338ed9d667218610860b28e733c8e3302f9aee334d7",
    130315: "a83a23784eb7d2a271444e85b55f37904d03dbde971e116a5b99fb50ec2ac25a",
    189083: "7892ca09e4094eb5e422fa8efb6701093e83380642a08580f5cd6a913273e044",
}
# These named caves have exterior groups. Compare and compose their interior groups only.
INTERIOR_GROUP = 0x2000
INTERIOR_CAVES = (
    (1683, 1416, 777943, (32, 31), 197582, 110497, 21),
    (282, 1416, 778138, (33, 30), 196091, 111384, 1),
    (213, 1421, 777343, (29, 31), 123907, 110761, 1),
    (231, 1421, 777348, (29, 32), 127585, 111137, 1),
    (1887, 1425, 778753, (36, 32), 184800, 110497, 22),
    (326, 1417, 778568, (35, 34), 212491, 106695, 1),
    (838, 1432, 778793, (36, 40), 73026, 110707, 4),
    (836, 1437, 778793, (36, 40), 126354, 110707, 3),
    (149, 1432, 778988, (37, 41), 73024, 110750, 2),
    (839, 1432, 778803, (36, 42), 87027, 110729, 1),
    (251, 1428, 778818, (36, 45), 57976, 110497, 5),
    (347, 1418, 778818, (36, 45), 235342, 111320, 1),
    (17847, 2548, 779898, (42, 45), 67224304, 111365, 6),
    (2419, 1428, 779013, (37, 46), 56718, 110497, 29),
    (2098, 1431, 777838, (31, 50), 464691, 110616, 1),
    (93, 1431, 778048, (32, 52), 50545, 111365, 2),
    (1439, 1419, 779048, (37, 53), 53608, 111321, 1),
    (2161, 1431, 778448, (34, 52), 183554, 110761, 3),
    (2561, 1430, 778853, (36, 52), 562503, 111366, 4),
    (263, 1438, 784056, (29, 12), 128855, 110494, 1),
    (736, 1438, 784061, (29, 13), 153861, 110494, 3),
    (3139, 1452, 786586, (40, 18), 353134, 110491, 7),
    (2242, 1452, 786801, (41, 17), 345837, 110558, 1),
    (2248, 1452, 786601, (40, 21), 350009, 110491, 5),
    (1771, 1448, 784826, (32, 22), 251988, 110476, 1),
    (455, 1439, 784831, (32, 23), 140388, 110497, 3),
    (2256, 1452, 786391, (39, 23), 359216, 110553, 7),
    (3140, 1447, 787281, (43, 25), 289177, 110497, 31),
    (419, 1440, 785301, (34, 25), 254584, 110553, 5),
    (427, 1440, 785531, (35, 27), 250424, 110497, 2),
    (2138, 1413, 785771, (36, 31), 234388, 110512, 1),
    (2540, 1442, 784641, (31, 32), 70195699, 110512, 6),
    (599, 1443, 783921, (28, 32), 266725, 112904, 1),
    (358, 1412, 785136, (33, 37), 172098, 110553, 1),
    (1103, 1444, 784676, (31, 39), 245558, 111366, 3),
    (2097, 1441, 785596, (35, 40), 491970, 110512, 5),
    (498, 1445, 785816, (36, 40), 119854, 110497, 1),
    (509, 1445, 786036, (37, 40), 299387, 111365, 1),
    (488, 1441, 786041, (37, 41), 281971, 110512, 2),
    (2520, 1444, 784451, (30, 41), 337455, 110497, 30),
    (1101, 1444, 784686, (31, 41), 337629, 110917, 1),
    (986, 1446, 786941, (41, 45), 294681, 110512, 3),
    (1336, 1446, 786946, (41, 46), 386503, 110589, 2),
    (983, 1446, 786071, (37, 47), 24647056, 111321, 3),
    (364, 1411, 786441, (39, 33), 175999, 110985, 1),
)

# Named interior placements from the full scan of current Forever world object tiles.
SURFACE_INTERIORS = (
    (2119, 1420, 777723, (31, 27), 125898, 106747, 1),
    (2118, 1420, 777723, (31, 27), 125899, 106787, 1),
    (16881, 1420, 776743, (26, 28), 68463626, 114572, 1),
    (2267, 1423, 779813, (42, 28), 199878, 114151, 1),
    (349, 1425, 778553, (35, 31), 188252, 113897, 3),
    (1880, 1425, 778553, (35, 31), 362913, 113869, 4),
    (290, 1424, 778358, (34, 34), 173770, 113897, 4),
    (2102, 1426, 777998, (32, 42), 125539, 113925, 1),
    (2101, 1432, 778993, (37, 42), 118214, 113933, 1),
    (338, 1418, 778998, (37, 43), 190433, 113897, 2),
    (253, 1428, 778633, (35, 47), 79081, 113045, 1),
    (999, 1433, 779028, (37, 49), 15561, 106869, 3),
    (2937, 1430, 778853, (36, 52), 562500, 111365, 5),
    (1760, 1434, 778058, (32, 54), 326952, 107094, 1),
    (1226, 1447, 787556, (45, 24), 298611, 112707, 1),
    (1223, 1447, 786841, (41, 25), 293181, 112734, 1),
    (1222, 1447, 787281, (43, 25), 298609, 112735, 1),
    (426, 1440, 785526, (35, 26), 250674, 112848, 1),
    (370, 1411, 786646, (40, 30), 190827, 110589, 1),
    (2337, 1411, 786651, (40, 31), 397576, 112909, 3),
    (2407, 1443, 784161, (29, 33), 464925, 113013, 1),
    (2197, 1456, 784646, (31, 33), 179682, 113816, 1),
)

# Named interiors whose model roots retain more than one detail level.
MULTI_LOD_INTERIORS = (
    (325, 1417, 778363, (34, 35), 212869, 106761, 1),
    (2104, 1437, 778183, (33, 39), 135712, 7952345, 2),
    (96, 1433, 779213, (38, 49), 15737, 107196, 2),
    (1437, 1419, 778853, (36, 52), 335933, 112899, 1),
    (444, 1439, 785041, (33, 18), 163106, 107196, 3),
)

# Separate native placements for a name also used by another structure.
PLACED_INTERIORS = (
    (2839, 1416, 778138, (33, 30), 574090, 110594, 1),
    (2839, 1416, 777943, (32, 31), 574091, 110594, 1),
    (348, 1425, 778553, (35, 31), 171768, 113916, 1),
    (348, 1425, 778553, (35, 31), 188253, 113913, 1),
    (348, 1425, 778748, (36, 31), 188675, 113922, 1),
    (316, 1417, 778958, (37, 35), 70052017, 111378, 1),
    (316, 1417, 778958, (37, 35), 70052166, 111366, 1),
    (923, 1432, 778998, (37, 43), 53025, 111185, 8),
    (923, 1432, 778998, (37, 43), 53545, 110497, 12),
    (1517, 1418, 778998, (37, 43), 180253, 109758, 1),
    (249, 1428, 778823, (36, 46), 10001, 111185, 6),
    (249, 1428, 778823, (36, 46), 10008, 111366, 2),
    (249, 1428, 778823, (36, 46), 10009, 111365, 3),
    (2561, 1430, 778658, (35, 52), 562507, 111366, 4),
    (17853, 1434, 777663, (30, 55), 68222883, 111137, 15),
    (17853, 1434, 777068, (27, 56), 70920303, 111137, 15),
    (431, 1440, 785751, (36, 27), 475416, 110984, 3),
    (431, 1440, 785751, (36, 27), 475430, 113021, 1),
    (1105, 1444, 783966, (28, 41), 276930, 110553, 6),
    (537, 1449, 785401, (34, 45), 317115, 110506, 1),
    (537, 1449, 785401, (34, 45), 454613, 110506, 1),
    (982, 1446, 785846, (36, 46), 24646413, 110917, 2),
    (982, 1446, 785846, (36, 46), 24646472, 110933, 1),
    (981, 1446, 786516, (39, 48), 298596, 110955, 1),
    (981, 1446, 786521, (39, 49), 299116, 110881, 1),
)


# Area, parent zone, crop in world terrain chunks, and verified AreaTable chunk count.
TERRAIN_DETAILS = ((279, 1416, (489, 493, 528, 519), 263),)

FOREVER_DUNGEON_MAP = "https://www.curseforge.com/wow/addons/foreverdungeonmap/files/9853306"
FOREVER_DUNGEON_MAP_HASH = "1f3ea8ded7f09852ff18b52f0ae4fbda6594064b7bcde32d7afdd9dcc411d4ee"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"
# Exact instance, parent zone, native crop, and reviewed terrain chunk counts.
DUNGEON_TERRAIN = (
    (2959, 1416, (488, 492, 527, 518), {16558: 149, 16560: 184}),
    (2998, 1437, (544, 608, 592, 640), {16732: 237, 16877: 52, 16878: 36, 16879: 34, 16880: 46}),
    (2999, 1420, (480, 448, 528, 480), {16611: 91, 16612: 54, 16614: 9, 16615: 38, 16617: 20}),
    (3065, 1455, (494, 492, 530, 516), {16919: 3072}),
)



# Exact Forever battleground placements with identifiable interior groups.
BATTLEGROUND_INTERIORS = (
    (2959, 1459, 790189, (32, 30), 492638, 113944, 1),
    (2959, 1459, 790189, (32, 30), 573177, 113944, 1),
    (2958, 1459, 790194, (32, 31), 574508, 113875, 1),
    (3320, 1460, 790323, (28, 29), 597166, 116236, 1),
    (3321, 1460, 790346, (29, 29), 596436, 116226, 1),
    (3417, 1461, 790404, (29, 29), 599012, 107973, 1),
)


# Reviewed partial interiors whose surviving tiles independently match their original groups.
INTERIOR_FRAGMENTS = (
    (203, 1422, 778318, (34, 26), 126622, 107142, 1),
    (2117, 1420, 777128, (28, 28), 85944, 110650, 1),
    (2261, 1423, 779108, (38, 28), 199899, 110650, 4),
    (228, 1421, 777138, (28, 30), 123908, 110650, 3),
    (235, 1421, 777538, (30, 30), 123909, 106705, 1),
    (350, 1425, 778938, (37, 31), 397992, 112893, 1),
    (324, 1417, 778573, (35, 35), 188716, 111454, 1),
    (2103, 1437, 778178, (33, 38), 126362, 106907, 1),
    (252, 1428, 778418, (34, 46), 188552, 112927, 1),
    (120, 1429, 777633, (30, 49), 71670, 106907, 2),
    (2099, 1433, 779028, (37, 49), 53677, 111454, 2),
    (2562, 1430, 778658, (35, 52), 560804, 108546, 1),
    (256, 1438, 784301, (30, 11), 163142, 112832, 1),
    (2637, 1440, 786191, (38, 27), 247606, 112949, 2),
    (514, 1445, 786686, (40, 38), 300129, 106907, 3),
    (599, 1443, 783921, (28, 32), 266726, 112927, 2),
)


# The original painted pixels and the part hidden behind lower layers in the overview.
BLACKROCK_MOUNTAIN_PLACEMENT = 373730
BLACKROCK_ORIGINS = {84131: (868, 1044), 84140: (986, 993)}
BLACKROCK_FLOOR_REFERENCE = "https://coachcarry.com/blog/wow-forever-blackrock-spire-dungeon-guide"
PUBLISHED_BUILDING_FLOORS = {
    BLACKROCK_MOUNTAIN_PLACEMENT: ("Blackrock Mountain", {
        1: (45172, 0), 2: (30089, 3697), 3: (210119, 12953), 4: (359302, 17867),
    }),
    53677: ("Stonewatch Keep", {1: (4611, 0), 2: (1752, 34), 3: (6574, 3893)}),
    127324: ("Felstone Field farmhouse", {1: (1691, 0), 2: (1537, 1057)}),
    163142: ("Aldrassil", {1: (1395, 0), 2: (6755, 127), 3: (5146, 1732)}),
    183551: ("Badlands mountain crypt", {1: (817, 0), 2: (3094, 60)}),
    188716: ("Stromgarde Keep", {1: (4585, 0), 2: (1721, 39), 3: (6431, 3797)}),
    560804: ("Karazhan tower", {1: (3710, 0), 2: (2389, 829), 3: (5206, 2755)}),
}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def read_tables(source, expected=TABLES):
    tables = {}
    for name, checksum in expected.items():
        data = (source / f"{name}.csv").read_bytes()
        if digest(data) != checksum:
            raise ValueError(f"Unexpected {name} for Forever {BUILD}")
        tables[name] = list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))
    return tables


def cave_texture(file_id, read):
    raw = read(file_id)
    with Image.open(io.BytesIO(raw)) as tile:
        if tile.format != "BLP" or not all(0 < size <= 256 for size in tile.size):
            raise ValueError(f"Unexpected cave texture {file_id}")
        part = tile.convert("RGBA")
    if file_id == OPAQUE_BLOCK_TILE:
        if digest(raw) != OPAQUE_BLOCK_HASH:
            raise ValueError("Unexpected source for the reviewed cave texture")
        # Clear only the baked block pixels inside the reviewed rectangle.
        pixels = part.load()
        left, top, right, bottom = OPAQUE_BLOCK_RECT
        for y in range(top, bottom):
            for x in range(left, right):
                if pixels[x, y] == OPAQUE_BLOCK_COLOR:
                    pixels[x, y] = (0, 0, 0, 0)
    return part


def group_texture(rows, read):
    if not rows:
        return None
    parts = []
    for row in rows:
        column, line, file_id = (int(row[key]) for key in ("BlockX", "BlockY", "FileDataID"))
        parts.append((column * 256, line * 256, cave_texture(file_id, read)))
    positions = {(x, y) for x, y, _ in parts}
    width = max(x + tile.width for x, _, tile in parts)
    height = max(y + tile.height for _, y, tile in parts)
    if len(positions) != len(parts) or (0, 0) not in positions or not (width <= 4096 and height <= 4096):
        raise ValueError("Invalid cave minimap grid")
    image = Image.new("RGBA", (width, height))
    for x, y, part in parts:
        image.alpha_composite(part, (x, height - y - part.height))
    return image


def base_group_layout(root):
    group_ids, = root["GFID"]
    group_info, = root["MOGI"]
    header, = root["MOHD"]
    group_count, = struct.unpack_from("<I", header, 4)
    if len(group_info) != group_count * 32:
        raise ValueError("Invalid root group metadata for cave interiors")
    base_size = group_count * 4
    if len(group_ids) == base_size:
        return group_ids, group_info, 0
    flags, lod_count = struct.unpack_from("<HH", header, 60)
    if not flags & 0x10 or lod_count < 2 or len(group_ids) != base_size * lod_count:
        raise ValueError("Invalid model detail levels for cave interiors")
    return group_ids[:base_size], group_info, lod_count - 1


def model_groups(root, tables, model_id, expected_groups, read, *, interior_only, reviewed_tiles=None):
    texture_rows = [r for r in tables["WmoMinimapTexture"] if int(r["WMOID"]) == model_id]
    groups, inventory, exterior_groups = [], set(), []
    if interior_only:
        group_ids, group_info, omitted_lod_levels = base_group_layout(root)
    else:
        group_ids, = root["GFID"]
        omitted_lod_levels = 0
    for number, (group_file,) in enumerate(struct.iter_unpack("<I", group_ids)):
        if not group_file:
            continue
        raw, = chunks(read(group_file))["MOGP"]
        group_id, = struct.unpack_from("<I", raw, 56)
        inventory.add(group_id)
        if group_id not in expected_groups or not chunks(raw[68:]).get("MOVI", [b""])[0]:
            continue
        if interior_only:
            root_flags, = struct.unpack_from("<I", group_info, number * 32)
            group_flags, = struct.unpack_from("<I", raw, 8)
            if (root_flags ^ group_flags) & INTERIOR_GROUP:
                raise ValueError(f"Inconsistent interior flag on group {group_id}")
            if not group_flags & INTERIOR_GROUP:
                exterior_groups.append(group_id)
                continue
        bounds = struct.unpack_from("<6f", raw, 12)
        tile_rows = [r for r in texture_rows if int(r["GroupNum"]) == number]
        if reviewed_tiles is not None and (not tile_rows or {int(r["FileDataID"]) for r in tile_rows} - reviewed_tiles):
            raise ValueError(f"Native group {group_id} has textures outside its reviewed floor")
        image = group_texture(tile_rows, read)
        groups.append((group_id, bounds, raw, image))
    return groups, inventory, exterior_groups, omitted_lod_levels


def cave_room_completion(root, groups, cutaway, materials, read, evidence):
    group_id, expected_materials = cutaway
    room, = (raw for identity, _, raw, tile in groups if identity == group_id and tile is None)

    def read_texture(file_id):
        if file_id not in expected_materials:
            raise ValueError(f"Unexpected cave material {file_id}")
        if file_id not in CAVE_ROOM_MATERIAL_HASHES:
            return read(file_id)
        data = (materials / f"{file_id}.blp").read_bytes()
        if digest(data) != CAVE_ROOM_MATERIAL_HASHES[file_id]:
            raise ValueError(f"Unverified Forever cave texture {file_id}")
        return data

    def complete(canvas, _model, left, top):
        def project(x, y):
            return 2 * (x - left), 2 * (top - y)

        picture, used = render_opaque_model_floor(root, [room], project, canvas.size, read_texture)
        footprint = INSTANCE_ART["silhouette"](room, canvas.size, left, top)
        covered = ImageChops.logical_and(footprint, INSTANCE_ART["opacity"](picture))
        pixels = covered.histogram()[255]
        expected_pixels = footprint.histogram()[255]
        if used != expected_materials or not expected_pixels or pixels < .97 * expected_pixels:
            raise ValueError(f"Incomplete native material floor for cave group {group_id}")
        uncovered = ImageChops.invert(INSTANCE_ART["opacity"](canvas))
        added_pixels = ImageChops.logical_and(covered, uncovered).histogram()[255]
        if not added_pixels:
            raise ValueError(f"Native material floor adds no visible surface for cave group {group_id}")
        picture.putalpha(ImageChops.multiply(picture.getchannel("A"), footprint.convert("L")))
        evidence.update({"groupId": group_id, "footprintPixels": expected_pixels, "renderedPixels": pixels,
                         "addedPixels": added_pixels, "sourceUrlTemplate": f"https://wago.tools/api/casc/{{fileId}}?version={BUILD}",
                         "publishedTextures": {file_id: CAVE_ROOM_MATERIAL_HASHES[file_id]
                                                for file_id in sorted(used & CAVE_ROOM_MATERIAL_HASHES.keys())}})
        return Image.alpha_composite(picture, canvas)

    return complete


def prepare_cave(tables, target, read, *, interior_only=False, fragment=False, battleground=False,
                 openmap_rows=None, building_layouts=None, render_cutaway=False, cave_room_materials=None):
    area_id, parent_ui, adt_id, (column, row), placement_id, file_id, nameset = target
    area, = (r for r in tables["AreaTable"] if int(r["ID"]) == area_id)
    instance_type, ui_type = ("3", "6") if battleground else ("0", "3")
    world, = (r for r in tables["Map"] if r["ID"] == area["ContinentID"] and r["InstanceType"] == instance_type)
    parent, = (r for r in tables["UiMap"] if int(r["ID"]) == parent_ui and r["Type"] == ui_type)
    assignment, = (r for r in tables["UiMapAssignment"] if r["UiMapID"] == parent["ID"] and r["OrderIndex"] == "0"
                   and r["MapID"] == world["ID"] and r["AreaID"] == area["ParentAreaID"])
    wdt_id = int(world["WdtFileDataID"])
    grid, = chunks(read(wdt_id))["MAID"]
    if adt_id not in struct.unpack_from("<3I", grid, (row * 64 + column) * 32)[1:]:
        raise ValueError("Cave placement is absent from the source world grid")
    placement, = (p for block in chunks(read(adt_id))["MODF"] for p in struct.iter_unpack("<II12f4H", block)
                  if p[:2] == (file_id, placement_id))
    world_x = 32 * (1600 / 3) - placement[4]
    world_y = 32 * (1600 / 3) - placement[2]
    if (placement[5] != 0 or placement[7] != 0 or placement[-2:] != (nameset, 1024)
            or not float(assignment["Region_0"]) <= world_x <= float(assignment["Region_3"])
            or not float(assignment["Region_1"]) <= world_y <= float(assignment["Region_4"])):
        raise ValueError("Unexpected cave placement or parent bounds")
    root = chunks(read(file_id))
    model_id, = struct.unpack_from("<I", root["MOHD"][0], 32)
    model_areas = [r for r in tables["WMOAreaTable"] if int(r["WMOID"]) == model_id and int(r["NameSetID"]) == nameset]
    named, = (r for r in model_areas if r["WMOGroupID"] == "-1")
    if int(named["AreaTableID"]) != area_id or named["AreaName_lang"] != area["AreaName_lang"]:
        raise ValueError("Unexpected named cave model")
    expected_groups = {int(r["WMOGroupID"]) for r in model_areas if r is not named}
    building = building_layouts.get(placement_id) if building_layouts is not None else None
    openmap_name = OPENMAP_EXISTING_CAVE_POSES.get(placement_id) if openmap_rows is not None else None
    if building is not None or openmap_name is not None:
        name = named["AreaName_lang"]
        world_id = int(world["ID"])
        if building is not None:
            picture, receipt = positioned_cloudemap_interior(tables, file_id, model_id, name, root, expected_groups,
                                                             placement, world_id, building, read)
        else:
            target = (openmap_name, name, parent_ui, wdt_id, adt_id, (column, row), placement_id, file_id, model_id)
            picture, receipt = positioned_openmap_interior(tables, target, root, expected_groups, placement,
                                                           world_id, openmap_rows,
                                                           OPENMAP_SUPPLEMENTAL_ROOMS.get(placement_id, ()), read)
            receipt["sourceReference"] = ADDON_REFERENCE
        return picture, receipt | {"areaId": area_id, "parentMapId": parent_ui, "name": name, "mapId": world_id,
                                   "placement": list(placement), "adtFileId": adt_id, "wdtFileId": wdt_id,
                                   "fragment": any("tile" in group for group in receipt["groups"])}

    groups, inventory, exterior_groups, omitted_lod_levels = model_groups(
        root, tables, model_id, expected_groups, read, interior_only=interior_only)
    if not groups:
        raise ValueError("No verified cave model groups")
    if render_cutaway:
        if area_id != 2098 or model_id != 3353 or placement_id != 464691:
            raise ValueError("Unexpected Dawning Wood Catacombs identity")
        groups = [dawning_wood_cutaway(root, group, read) if group[0] == 17616 else group for group in groups]
    rendered_faces_only = render_cutaway or area_id in RENDERED_FACE_MAPS
    room_evidence, complete_artwork = {}, None
    if cave_room_materials is not None and (cutaway := CAVE_ROOM_CUTAWAYS.get((file_id, placement_id))):
        complete_artwork = cave_room_completion(root, groups, cutaway, cave_room_materials, read, room_evidence)
    picture, reviewed_groups, coverage = INSTANCE_ART["render"](
        groups, placement[6], omit_misaligned=True, rendered_faces_only=rendered_faces_only,
        minimum_coverage=.94 if render_cutaway else .60 if fragment else .8,
        register_legacy_tiles=LEGACY_CAVE_TILE_REGISTRATION.get(placement_id) == file_id,
        complete_artwork=complete_artwork)
    receipt = {"areaId": area_id, "parentMapId": parent_ui, "name": named["AreaName_lang"],
               "sha256": digest(picture), "mapId": int(world["ID"]), "placement": list(placement),
               "adtFileId": adt_id, "wdtFileId": wdt_id, "wmoId": model_id,
               "groupCoverage": coverage, "groups": reviewed_groups,
               "groupsWithoutModelFile": sorted(expected_groups - inventory)}
    if render_cutaway:
        receipt["materialCutaway"] = {"groupId": 17616, "upperCapMaterial": 28, "portalIds": [5, 6]}
    if room_evidence:
        receipt["materialFill"] = room_evidence
    if fragment:
        if coverage >= .8:
            raise ValueError(f"Reviewed fragment now reaches standard interior coverage for {area_id}")
        receipt["fragment"] = True
    if rendered_faces_only:
        receipt["coverageGeometry"] = "MOPY rendered faces"
    if interior_only:
        receipt["coverageGeometry"] = ("MOPY rendered faces in MOGI and MOGP interior groups"
                                       if rendered_faces_only else "MOGI and MOGP interior groups")
        receipt["exteriorGroupsOmitted"] = exterior_groups
    if omitted_lod_levels:
        receipt["omittedLodLevels"] = omitted_lod_levels
    return picture, receipt


def micromap_filenames(source):
    data = source.read_bytes()
    if digest(data) != COMMUNITY_LISTFILE_HASH:
        raise ValueError("Unexpected community micromap file inventory")
    paths = {}
    for line in io.BytesIO(data):
        file_id, _, name = line.rstrip().partition(b";")
        if file_id.isdigit() and name.startswith(b"interface/worldmap/microdungeon/"):
            paths[int(file_id)] = name.decode("utf-8")
    return paths


def original_micromap_grid(tile_ids, filenames):
    files = [re.fullmatch(r"(interface/worldmap/microdungeon/.+)_([0-9]+)\.blp", filenames.get(file_id, ""))
             for file_id in tile_ids]
    if (not all(files) or len({match[1] for match in files}) != 1
            or [int(match[2]) for match in files] != list(range(1, 13))):
        return {}
    return {(index % 4, index // 4): file_id for index, file_id in enumerate(tile_ids)}


def inside(bounds, assignment):
    left, bottom, right, top = bounds
    return (float(assignment["Region_0"]) <= left < right <= float(assignment["Region_3"])
            and float(assignment["Region_1"]) <= bottom < top <= float(assignment["Region_4"]))


def cave_illustration_parent(tables, zone_assignments, source_map, name, continent, bounds):
    enclosing = [row for row in zone_assignments if row["MapID"] == continent and inside(bounds, row)]
    named = [(area, assignment)
             for area in tables["AreaTable"] if area["AreaName_lang"] == name and area["ContinentID"] == continent
             for assignment in enclosing if assignment["AreaID"] == area["ParentAreaID"]]
    if len(named) == 1:
        (area, assignment), = named
        return area, assignment, {}

    if source_map in CAVE_APPROACHES:
        dungeon_id, area_id, parent_id = (str(value) for value in CAVE_APPROACHES[source_map])
        dungeon, = [row for row in tables["Map"] if row["ID"] == dungeon_id and row["InstanceType"] == "1"
                    and row["CorpseMapID"] == continent]
        area, = [row for row in tables["AreaTable"] if row["ID"] == area_id and row["ContinentID"] == dungeon_id
                 and row["ParentAreaID"] == "0"
                 and row["AreaName_lang"] == name.removesuffix(" Entrance").removesuffix(" Approach")]
        assignment, = [row for row in enclosing if row["UiMapID"] == parent_id]
        left, bottom, right, top = bounds
        x, y = float(dungeon["Corpse_0"]), float(dungeon["Corpse_1"])
        if not (left <= x <= right and bottom <= y <= top):
            raise ValueError(f"Cave approach lies outside the original frame for {name}")
        return area, assignment, {"entranceMapId": int(dungeon_id)}

    if source_map == 428 and name == "Frostmane Hovel":
        area, = [row for row in tables["AreaTable"] if row["ID"] == "132" and row["AreaName_lang"] == "Coldridge Valley"
                 and row["ContinentID"] == continent]
        assignment, = [row for row in enclosing if row["AreaID"] == area["ParentAreaID"]]
        return area, assignment, {"areaName": area["AreaName_lang"], "source": FROSTMANE_HOVEL_SOURCE}

    return None


def maps_forever_gnomeregan(path):
    source = path.read_bytes()
    if digest(source) != MAPS_FOREVER_HASH:
        raise ValueError("Unexpected Maps Forever cave inventory")
    with zipfile.ZipFile(io.BytesIO(source)) as archive:
        data = "\n".join(archive.read("MapsForever/CaveData.lua").decode("utf-8-sig").splitlines())
    block, = re.findall(r'(?m)^  \{\n    id = "gnomeregan_ext",\n(.*?)^  \},?$', data, re.S)
    if not re.search(r'(?m)^    worldMap = 0,\n    parentMapID = 1426,$', block):
        raise ValueError("Unexpected Maps Forever Gnomeregan parent")
    floor = re.search(
        r'uid = 30,\s+name = "Gnomeregan Approach",\s+minX = ([\d.-]+), maxX = ([\d.-]+),\s+'
        r'minY = ([\d.-]+), maxY = ([\d.-]+),\s+tiles = \{ ([\d, ]+) \}', block)
    if floor is None:
        raise ValueError("Missing Gnomeregan approach illustration")
    min_x, max_x, min_y, max_y = (float(value) for value in floor.groups()[:4])
    return 30, "Gnomeregan Approach", "0", (min_x, min_y, max_x, max_y), floor[5]


def illustrated_caves(tables, art_tables, openmap_file, read, filenames, maps_forever=None):
    source = openmap_file.read_bytes()
    if digest(source) != OPENMAP_CAVES_HASH:
        raise ValueError("Unexpected OpenMap painted cave inventory")

    art_tiles = defaultdict(list)
    for tile in art_tables["UiMapArtTile"]:
        if tile["LayerIndex"] == "0":
            art_tiles[tile["UiMapArtID"]].append(tile)
    art_by_tiles = defaultdict(list)
    for art_id, tiles in art_tiles.items():
        art_by_tiles[frozenset(int(tile["FileDataID"]) for tile in tiles)].append(art_id)
    styles = {row["ID"]: row["UiMapArtStyleID"] for row in art_tables["UiMapArt"]}
    layers = {row["UiMapArtStyleID"]: row for row in art_tables["UiMapArtStyleLayer"] if row["LayerIndex"] == "0"}
    linked_art = {row["UiMapArtID"] for row in art_tables["UiMapXMapArt"]}
    zone_ids = {row["ID"] for row in tables["UiMap"] if row["Type"] == "3" and row["System"] == "0"}
    zone_assignments = [row for row in tables["UiMapAssignment"]
                        if row["UiMapID"] in zone_ids and row["OrderIndex"] == "0"]
    cave_row = re.compile(r'^\s*\[(\d+)\] = \{ "([^"]+)", (\d+), (.*?)\{ ([\d, ]+) \} \},?$', re.MULTILINE)
    candidates_from_sources = []
    for entry in cave_row.finditer(source.decode("utf-8-sig")):
        old_map, name, continent, region, ids = entry.groups()
        bounds = tuple(float(value) for value in region.rstrip(", ").split(",")[:4])
        candidates_from_sources.append((int(old_map), name, continent, bounds, ids))
    if maps_forever is not None:
        candidates_from_sources.append(maps_forever_gnomeregan(maps_forever))
    for old_map, name, continent, bounds, ids in candidates_from_sources:
        tile_ids = tuple(int(file_id) for file_id in ids.split(","))
        if len(tile_ids) != 12 or len(set(tile_ids)) != 12:
            raise ValueError(f"Unexpected cave illustration tile grid for {old_map}")
        candidates = art_by_tiles.get(frozenset(tile_ids), [])
        if candidates:
            art_id, = candidates
            if art_id in linked_art:
                continue
        else:
            art_id = None
            if not filenames:
                continue
        if old_map == 30 and art_id != "1217":
            raise ValueError("Unexpected original Gnomeregan approach artwork")
        parent = cave_illustration_parent(tables, zone_assignments, old_map, name, continent, bounds)
        if parent is None:
            continue
        area, assignment, parent_evidence = parent
        if art_id is None:
            grid = original_micromap_grid(tile_ids, filenames)
            if not grid:
                continue
        else:
            layer = layers[styles[art_id]]
            dimensions = tuple(int(layer[key]) for key in ("LayerWidth", "LayerHeight", "TileWidth", "TileHeight"))
            if dimensions != (1002, 668, 256, 256):
                raise ValueError(f"Unexpected original frame for cave illustration {art_id}")
            grid = {(int(tile["ColIndex"]), int(tile["RowIndex"])): int(tile["FileDataID"]) for tile in art_tiles[art_id]}
            if len(art_tiles[art_id]) != 12 or set(grid) != {(x, y) for y in range(3) for x in range(4)}:
                raise ValueError(f"Invalid tile coordinates for cave illustration {art_id}")
        frame = Image.new("RGBA", (1002, 668), (22, 20, 16, 255))
        sources = []
        for (x, y), file_id in sorted(grid.items()):
            raw = read(file_id)
            with Image.open(io.BytesIO(raw)) as tile:
                if tile.format != "BLP" or tile.size != (256, 256):
                    raise ValueError(f"Unexpected original cave illustration tile {file_id}")
                frame.alpha_composite(tile.convert("RGBA"), (256 * x, 256 * y))
            tile_source = {"column": x, "row": y, "fileId": file_id, "sha256": digest(raw)}
            if art_id is None:
                tile_source["originalPath"] = filenames[file_id]
            sources.append(tile_source)
        output = io.BytesIO()
        frame.convert("RGB").save(output, "JPEG", quality=94)
        picture = output.getvalue()
        receipt = {"areaId": int(area["ID"]), "parentMapId": int(assignment["UiMapID"])}
        if art_id is not None:
            receipt["artId"] = int(art_id)
        receipt.update({"name": name, "sha256": digest(picture), "mapId": int(continent),
                        "sourceMapId": old_map, "parentAssignmentId": int(assignment["ID"]),
                        "sourceBounds": bounds, "tiles": sources})
        receipt.update(parent_evidence)
        if old_map == 30:
            receipt["sourceReference"] = MAPS_FOREVER
        yield picture, receipt


def dungeon_map_tiles(source):
    raw = source.read_bytes()
    if digest(raw) != FOREVER_DUNGEON_MAP_HASH:
        raise ValueError("Unexpected ForeverDungeonMap source")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        text = archive.read("ForeverDungeonMap/Data/Forever.lua").decode("utf-8")
    result = {}
    for match in re.finditer(r"^        \[(\d+)\] = \{[^\n]*\n(.*?)^        \},", text, re.M | re.S):
        world_id = int(match[1])
        layout = match[2].split("bosses =", 1)[0]
        ids = [int(value) for value in re.findall(r"\{ (\d{6,})\s*,", layout)]
        if ids:
            if len(set(ids)) != len(ids):
                raise ValueError(f"Unexpected duplicate ForeverDungeonMap textures for {world_id}")
            result[world_id] = set(ids)
    return result


def dungeon_identity(tables, catalogue, world_id, parent_id):
    world, = (r for r in tables["Map"] if int(r["ID"]) == world_id and r["InstanceType"] == "1")
    known_worlds = {entry["instance"]["parentMapId"] for entry in catalogue
                    if entry["instance"]["gameMapId"] == world_id and entry["instance"]["kind"] == "Dungeon"}
    if known_worlds != {parent_id}:
        raise ValueError(f"Unexpected dungeon artwork identity for {world_id}")
    return world


def dungeon_terrain(tables, target, catalogue, published_tiles, read):
    world_id, parent_id, bounds, expected_areas = target
    world = dungeon_identity(tables, catalogue, world_id, parent_id)
    area_names = {int(r["ID"]): r["AreaName_lang"] for r in tables["AreaTable"] if int(r["ContinentID"]) == world_id}
    if not expected_areas.keys() <= area_names.keys():
        raise ValueError(f"Unexpected dungeon terrain identity for {world_id}")
    wdt = int(world["WdtFileDataID"])
    canvas, tiles, cells = terrain_window(wdt, bounds, read)
    coverage = Counter(area for _, _, area in cells if area in expected_areas)
    if coverage != expected_areas or (published_tiles is not None and
                                      {tile["fileId"] for tile in tiles} != published_tiles):
        raise ValueError(f"Unexpected native dungeon terrain coverage for {world_id}")
    picture = terrain_jpeg(canvas, optimize=True)
    return picture, {"areaId": next(iter(expected_areas)), "parentMapId": parent_id, "instanceGameMapId": world_id,
                     "name": world["MapName_lang"], "terrainMinimap": True, "sha256": digest(picture),
                     "wdtFileId": wdt, "boundsInChunks": bounds, "sourceAreaChunks": expected_areas,
                     "tiles": tiles, "sourceReference": FOREVER_DUNGEON_MAP if published_tiles else None}


# World, parent UI map, area, model file and ID, exact name sets, root and display labels.
DUNGEON_MODEL_INTERIORS = (
    (2970, 1434, 17046, 7748971, 20740, (1,), "Atal'Byzal", "Atal'Byzal"),
    (2970, 1434, 17037, 111137, 714, (17,), "The Drowned City", "Sunken Hollow"),
    (2974, 1447, 17311, 111137, 714, (18, 19), "The Cave", "Blackmaw Grove cave"),
)


def room_coverage(groups, actual, project, *, rendered_faces_only=False):
    visible = Image.new("1", actual.size)
    rooms = {}
    for group_id, _, group, _ in groups:
        footprint = INSTANCE_ART["silhouette"](group, actual.size, 0, 0, project=project,
                                               rendered_faces_only=rendered_faces_only)
        visible = ImageChops.logical_or(visible, footprint)
        covered = ImageChops.logical_and(footprint, actual).histogram()[255]
        rooms[group_id] = covered / max(1, footprint.histogram()[255])
    return visible, rooms


def visible_footprint_review(visible_coverage, rooms, expected, exterior):
    weakest = min(rooms.values())
    return {"coverage": round(visible_coverage, 3), "minimumRoomCoverage": round(weakest, 3),
            "roomGroupIds": sorted(rooms),
            "complete": set(rooms) == expected - set(exterior) and visible_coverage >= .98 and weakest >= .95}


def dungeon_model_receipt(tables, root, file_id, model_id, nameset, expected, read, yaw, *, interior_only,
                          reviewed_tiles=None, minimum_coverage=.8, tile_offsets=None, partial_tile_groups=(),
                          complete_artwork=None, register_legacy_tiles=False, audit_named_section=False):
    known_id, = struct.unpack_from("<I", root["MOHD"][0], 32)
    if known_id != model_id:
        raise ValueError(f"Unexpected dungeon root model {file_id}")
    groups, inventory, exterior, lod_count = model_groups(root, tables, model_id, expected, read,
                                                          interior_only=interior_only, reviewed_tiles=reviewed_tiles)
    if not expected <= inventory or not groups:
        raise ValueError(f"Incomplete dungeon model group inventory for {file_id}")
    for group_id, offset in (tile_offsets or {}).items():
        index, = (i for i, group in enumerate(groups) if group[0] == group_id)
        _, bounds, raw, original = groups[index]
        adjusted = Image.new("RGBA", original.size)
        adjusted.paste(original, offset)
        opacity = INSTANCE_ART["opacity"]
        if opacity(original).histogram()[255] != opacity(adjusted).histogram()[255]:
            raise ValueError(f"Native tile offset clipped group {group_id}")
        groups[index] = (group_id, bounds, raw, adjusted)

    evidence = {}

    def audit_artwork(canvas, model, left, top):
        if complete_artwork is not None:
            canvas = complete_artwork(canvas, model, left, top)

        def project(x, y):
            return 2 * (x - left), 2 * (top - y)

        actual = INSTANCE_ART["opacity"](canvas)
        visible, rooms = room_coverage(groups, actual, project, rendered_faces_only=True)
        overlap = ImageChops.logical_and(visible, actual).histogram()[255] / max(1, visible.histogram()[255])
        evidence["visibleFootprintReview"] = visible_footprint_review(overlap, rooms, expected, exterior)
        return canvas

    picture, reviewed, coverage = INSTANCE_ART["render"](groups, yaw, omit_misaligned=True,
                                                        minimum_coverage=minimum_coverage,
                                                        partial_tile_groups=partial_tile_groups,
                                                        complete_artwork=audit_artwork if audit_named_section else complete_artwork,
                                                        register_legacy_tiles=register_legacy_tiles)
    return picture, {"wmoFileId": file_id, "wmoId": model_id, "nameSet": nameset, "sha256": digest(picture),
                     "groupCoverage": coverage, "groups": reviewed, "exteriorGroupsOmitted": exterior,
                     "omittedLodLevels": lod_count, **evidence}


def terrace_material_pass(root, group, texture, original, model, left, top):
    def project(x, y):
        return 2 * (x - left), 2 * (top - y)

    restored, materials = render_opaque_model_floor(root, [group], project, original.size, texture)
    footprint = INSTANCE_ART["silhouette"](group, original.size, left, top)
    restored.putalpha(ImageChops.multiply(restored.getchannel("A"), footprint.convert("L")))
    completed = Image.alpha_composite(restored, original)
    before = ImageChops.logical_and(model, INSTANCE_ART["opacity"](original)).histogram()[255]
    after = ImageChops.logical_and(model, INSTANCE_ART["opacity"](completed)).histogram()[255]
    return completed, materials, (before, after, model.histogram()[255])


def regrowth_vestibule(tables, catalogue, source):
    world = dungeon_identity(tables, catalogue, 3001, 1449)
    floor, = (entry["instance"] for entry in catalogue if entry["instance"]["gameMapId"] == 3001
              and entry["instance"]["floor"] == 1)
    wdt, adt, cell, file_id, model_id = 7278158, 7352880, (34, 42), 7675287, 20606
    name = "Regrowth Vestibule"

    def checked(file_id, extension, checksums):
        data = (source / f"{file_id}.{extension}").read_bytes()
        if digest(data) != checksums[file_id]:
            raise ValueError(f"Unverified Regrowth Vestibule source {file_id}")
        return data

    def read(file_id):
        return checked(file_id, "bin", REGROWTH_MODEL_HASHES)

    placement = placed_world_model(world, wdt, adt, cell, 67543055, file_id, read)
    name_row, = (row for row in tables["WMOAreaTable"] if row["WMOID"] == str(model_id)
                 and row["NameSetID"] == str(placement[16]) and row["WMOGroupID"] == "-1"
                 and row["AreaName_lang"] == name)
    root = chunks(read(file_id))
    group, = chunks(read(7678005))["MOGP"]
    if struct.unpack_from("<I", group, 56) != (81914,):
        raise ValueError("Unexpected Regrowth Vestibule material group")
    tiles = {8112610, 8112612}
    offsets = {81914: (0, -1), 81916: (0, -1)}

    def complete(original, model, left, top):
        def texture(file_id):
            return checked(file_id, "blp", REGROWTH_MATERIAL_HASHES)

        completed, materials, coverage = terrace_material_pass(root, group, texture, original, model, left, top)
        if materials != REGROWTH_MATERIAL_HASHES.keys() or coverage != (11178, 11408, 13619):
            raise ValueError("Unexpected Regrowth Vestibule coverage")
        return completed

    picture, receipt = dungeon_model_receipt(tables, root, file_id, model_id, placement[16], {81914, 81915, 81916},
                                             read, placement[6], interior_only=True, reviewed_tiles=tiles,
                                             tile_offsets=offsets, partial_tile_groups=(81914,),
                                             complete_artwork=complete)
    return picture, receipt | {
        "name": name, "areaId": 16985, "parentMapId": floor["parentMapId"], "instanceGameMapId": 3001,
        "instanceFloor": floor["floor"], "fragment": True, "nativeWmoNameRecordId": int(name_row["ID"]),
        "wdtFileId": wdt, "objectSourceId": adt, "objectTile": cell, "nativePlacement": placement,
        "sourceTileIds": sorted(tiles), "tileOffsets": offsets, "sourceReference": REGROWTH_REFERENCE,
        "sourceFiles": REGROWTH_MODEL_HASHES, "materialGroupId": 81914, "materialPixelsAdded": 230,
    }


def terrace_rooms(tables, catalogue, source, materials_source, openmap_rows):
    world = dungeon_identity(tables, catalogue, 3001, 1449)
    manifest = json.loads(Path(__file__).with_name("ForeverTerraceRoomSources.json").read_bytes())
    if manifest["build"] != BUILD:
        raise ValueError("Unexpected Shaper's Terrace source build")

    def read(file_id):
        data = (source / f"{file_id}.bin").read_bytes()
        checksum = digest(data)
        if checksum != manifest["sourceFiles"][str(file_id)]:
            raise ValueError(f"Unverified Shaper's Terrace room source {file_id}")
        file_hashes[file_id] = checksum
        return data

    @lru_cache(maxsize=24)
    def texture(file_id):
        data = (materials_source / f"{file_id}.blp").read_bytes()
        if digest(data) != manifest["materialFiles"][str(file_id)]:
            raise ValueError(f"Unverified Shaper's Terrace room material {file_id}")
        return data

    for room in manifest["rooms"]:
        file_hashes = {}
        placement_id, file_id, model_id = room["placementId"], room["wmoFileId"], room["wmoId"]
        adt, cell, name = room["objectSourceId"], room["objectTile"], room["name"]
        placement = placed_world_model(world, 7278158, adt, cell, placement_id, file_id, read)
        model_areas = [row for row in tables["WMOAreaTable"] if row["WMOID"] == str(model_id)
                       and row["NameSetID"] == str(placement[16])]
        names = {int(row["ID"]) for row in model_areas if row["AreaName_lang"]}
        if names != set(room["nameRecordIds"]) or placement[16] != room["nameSet"]:
            raise ValueError(f"Unexpected native room identity for {name}")
        root = chunks(read(file_id))
        tiles = set(room["sourceTileIds"])
        line = room.get("sourceLine")
        if line is not None:
            inventory = floor_tile_groups(root, tables, model_id, read)
            groups = {id for id, group_tiles, inside in inventory if inside and group_tiles <= tiles}
            row = openmap_rows[line - 1]
            label = row.partition("--")[2].strip()
            (west, south, east, north), payload = next(placed_openmap_rows([row], label, 1, placement))
            tile_names = {str(tile) for tile in tiles}
            if OPAQUE_BLOCK_TILE in tiles:
                tile_names.add(f'M .. "{OPAQUE_BLOCK_TILE}"')
            poses = [pose for pose in tile_pose_rows(payload) if pose[0] in tile_names]
            x, y = ([float(pose[axis]) for pose in poses] for axis in (1, 2))
            bounds = floor(min(west, *x)), floor(min(south, *y)), ceil(max(east, *x)), ceil(max(north, *y))
            layout = bounds, ", ".join(value for pose in poses for value in pose)
            picture, receipt = positioned_interior(tables, file_id, model_id, name, root, groups, placement,
                                                    layout, (), read)
        else:
            groups = {int(row["WMOGroupID"]) for row in model_areas if int(row["WMOGroupID"]) > 0}
            material_group = room["materialGroupId"]
            native_groups, _, _, _ = model_groups(root, tables, model_id, {material_group}, read, interior_only=True)
            _, _, group, _ = next(item for item in native_groups if item[0] == material_group)

            def complete(original, model, left, top):
                completed, materials, coverage = terrace_material_pass(root, group, texture, original, model, left, top)
                if materials != set(room["materialFileIds"]) or coverage != tuple(room["footprintPixels"]):
                    raise ValueError(f"Unexpected native material coverage for {name}")
                return completed

            offsets = {int(group): tuple(offset) for group, offset in room["tileOffsets"].items()}
            picture, receipt = dungeon_model_receipt(tables, root, file_id, model_id, placement[16], groups, read,
                                                     placement[6], interior_only=True, reviewed_tiles=tiles,
                                                     minimum_coverage=.5, tile_offsets=offsets,
                                                     partial_tile_groups=(material_group,), complete_artwork=complete)
        if receipt["sha256"] != room["sha256"] or receipt["groupCoverage"] != room["groupCoverage"]:
            raise ValueError(f"Recreated Shaper's Terrace room differs from the verified artwork for {name}")
        yield picture, receipt | {
            "name": name, "areaId": 16985, "parentMapId": 1449, "instanceGameMapId": 3001,
            "instanceFloor": 1, "placementId": placement_id, "fragment": line is None,
            "nativePlacement": placement, "objectSourceId": adt, "objectTile": cell,
            "nativeWmoNameRecordIds": sorted(names), "sourceReference": TERRACE_ROOMS_REFERENCE,
            "sourceFiles": file_hashes,
        } | {key: room[key] for key in ("sourceTileIds", "sourceLine", "tileOffsets", "materialGroupId",
                                       "materialFileIds", "footprintPixels") if key in room}


def dungeon_model_interior(tables, target, catalogue, read):
    world_id, parent_id, area_id, file_id, model_id, namesets, root_label, label = target
    dungeon_identity(tables, catalogue, world_id, parent_id)
    area, = (r for r in tables["AreaTable"] if int(r["ID"]) == area_id and int(r["ContinentID"]) == world_id)
    expected = None
    for nameset in namesets:
        areas = [r for r in tables["WMOAreaTable"] if int(r["WMOID"]) == model_id and int(r["NameSetID"]) == nameset]
        named, = (r for r in areas if r["WMOGroupID"] == "-1" and r["AreaName_lang"] == root_label)
        groups = {int(r["WMOGroupID"]) for r in areas if r is not named}
        if {r["AreaTableID"] for r in areas} != {area["ID"]} or (expected is not None and groups != expected):
            raise ValueError(f"Unexpected WMO area or group assignments for {label}")
        expected = groups
    picture, receipt = dungeon_model_receipt(tables, chunks(read(file_id)), file_id, model_id, namesets[0],
                                             expected, read, 90, interior_only=True)
    if len(namesets) > 1:
        del receipt["nameSet"]
        receipt["equivalentNameSets"] = namesets
    return picture, receipt | {"areaId": area_id, "parentMapId": parent_id, "instanceGameMapId": world_id,
                               "name": label, "modelLocal": True, "sourceAreaName": area["AreaName_lang"]}


FOREVER_WORLD_MAP = "https://www.curseforge.com/wow/addons/forever-simple-world-map/files/10649678"
FOREVER_WORLD_MAP_HASH = "0f98741a99e136cb1d4fbb5e52e95770e1466045fb50bf6c3cebc28eda23aa00"
FOREVER_WORLD_MAP_DUNGEONS = "ForeverWorldMap/Data/Dungeons.lua"

# Reviewed sections and their previous model coverage. Each replacement must improve it.
POSITIONED_DUNGEON_SECTIONS = {
    33: {1: .889, 2: .903, 3: .835, 4: .955},
    48: {1: .818, 2: .901},
    90: {3: .988},
    109: {1: .947, 2: .983},
    189: {1: .887, 3: .96, 4: .9},
    230: {1: .983, 2: .978},
    349: {1: .991, 2: .996},
    429: {3: .989, 4: .97, 6: .982},
}
# Older room tiles in these published sections use a one-pixel vertical offset.
LEGACY_DUNGEON_TILE_SECTIONS = {(289, 1), (429, 2), (429, 5), (3065, 1)}
PARTIAL_DUNGEON_ROOMS = {1356: .58, 84443: .62, 78539: 0}


def forever_world_map_positions(source):
    raw = source.read_bytes()
    if digest(raw) != FOREVER_WORLD_MAP_HASH:
        raise ValueError("Unexpected Forever Simple World Map release")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        data = archive.read(FOREVER_WORLD_MAP_DUNGEONS)
    parts = iter(re.split(r"^    \[(\d+)\] = ", data.decode("utf-8"), flags=re.M)[1:])
    wanted = POSITIONED_DUNGEON_SECTIONS.keys() | {2959}
    worlds = {}
    for key, block in zip(parts, parts, strict=True):
        world = int(key)
        if world not in wanted:
            continue
        header, marker, payload = block.partition("tiles = ")
        if "instanceType = 1," not in header or not marker:
            raise ValueError(f"Unexpected published dungeon record {world}")
        tile_rows = re.match(r"\{((?:\s*\{[^{}]+\},?)+)\s*\}", payload)
        if tile_rows is None or world in worlds:
            raise ValueError(f"Unexpected published dungeon tile list {world}")
        # A quoted w-prefixed entry identifies a converted texture in the addon.
        # Only the corresponding original file in the exact client is decoded here.
        poses = []
        for tile in re.findall(r"\{ ([^{}]+) \}", tile_rows[1]):
            identifier, *fields = tile.split(", ")
            if re.fullmatch(r'\d+|"w\d+"', identifier):
                u, v, width, height, rotation, _ = map(float, fields)
                poses.append((int(identifier.strip('"w')), u, v, width, height, rotation))
        worlds[world] = tuple(dict.fromkeys(poses))
    if worlds.keys() != wanted:
        raise ValueError("Missing published Forever dungeon position records")
    return worlds, {"positionSource": FOREVER_WORLD_MAP, "positionSourceEntry": FOREVER_WORLD_MAP_DUNGEONS,
                    "positionSourceEntrySha256": digest(data)}


def positioned_dungeon_receipt(tables, root, file_id, model_id, nameset, expected, placement, poses,
                               previous_coverage, read, *, global_model=False, clip_to_footprint=False, display_yaw=90,
                               partial_groups=(), floor_tiles=None, complete_artwork=None):
    model, inventory, exterior, lod = model_groups(root, tables, model_id, expected, read,
                                                   interior_only=not clip_to_footprint)
    if struct.unpack_from("<I", root["MOHD"][0], 32)[0] != model_id or not expected <= inventory or not model:
        raise ValueError(f"Unexpected positioned dungeon model {file_id}")
    tiles_by_group = {gid: tiles for gid, tiles, inside in floor_tile_groups(root, tables, model_id, read)
                      if gid in expected and (inside or clip_to_footprint)}
    if floor_tiles is not None:
        tiles_by_group = {gid: tiles & floor_tiles for gid, tiles in tiles_by_group.items()}
    group_ids_by_tile = defaultdict(list)
    for group_id, tiles in tiles_by_group.items():
        for tile in tiles:
            group_ids_by_tile[tile].append(group_id)
    origin_u, origin_v = placement[2], placement[4]
    if global_model:
        if origin_u != 0 or origin_v != 0:
            raise ValueError("Unexpected origin in a global dungeon model")
        origin_u = origin_v = 51200 / 3
    angle = radians(placement[6] + 180)
    sine, cosine = sin(angle), cos(angle)

    def world_point(x, y):
        return origin_u - sine * x - cosine * y, origin_v - cosine * x + sine * y

    us, vs = zip(*(world_point(x, y) for _, bounds, _, _ in model
                   for x in (bounds[0], bounds[3]) for y in (bounds[1], bounds[4])))
    left, top = min(us) - 48, min(vs) - 48
    width, height = max(us) - left + 48, max(vs) - top + 48
    scale = min(4, 1800 / max(width, height))
    size = round(width * scale), round(height * scale)

    def pixel(u, v):
        return (u - left) * scale, (v - top) * scale

    def project(x, y):
        return pixel(*world_point(x, y))

    def area(mask):
        return mask.histogram()[255]

    silhouettes = {gid: INSTANCE_ART["silhouette"](group, size, 0, 0, project=project) for gid, _, group, _ in model}
    if not set(partial_groups) <= silhouettes.keys():
        raise ValueError(f"Missing native footprint for a split room in model {file_id}")
    footprint = Image.new("1", size)
    original_footprint = Image.new("1", size) if partial_groups else None
    for group_id, silhouette in silhouettes.items():
        footprint = ImageChops.logical_or(footprint, silhouette)
        if original_footprint is not None and group_id not in partial_groups:
            original_footprint = ImageChops.logical_or(original_footprint, silhouette)
    canvas = Image.new("RGBA", size)
    used, painted_groups = set(), set()
    for tile, u, v, tile_width, tile_height, turn in poses:
        if tile not in group_ids_by_tile or not (left - 128 <= u <= left + width + 128
                                                and top - 128 <= v <= top + height + 128):
            continue
        art = cave_texture(tile, read)
        if art.size != (round(tile_width * 2), round(tile_height * 2)):
            raise ValueError(f"Unexpected published dungeon tile dimensions for {tile}")
        art = art.resize((round(tile_width * scale), round(tile_height * scale)), Image.Resampling.LANCZOS)
        art = art.rotate(degrees(turn), resample=Image.Resampling.BICUBIC, expand=True)
        px, py = pixel(u, v)
        position = round(px - art.width / 2), round(py - art.height / 2)
        isolated = Image.new("RGBA", size)
        isolated.paste(art, position)
        visible = INSTANCE_ART["opacity"](isolated)
        # Shared file IDs can also occur in another placement of the model.
        minimum_overlap = area(visible) * .18
        matches = {gid for gid in group_ids_by_tile[tile] if gid in silhouettes
                   and area(ImageChops.logical_and(silhouettes[gid], visible)) > minimum_overlap}
        if not matches:
            continue
        canvas.alpha_composite(art, position)
        used.add(tile)
        painted_groups.update(matches)
    if not set(partial_groups) <= painted_groups:
        raise ValueError(f"No published tile positions match a split room in model {file_id}")

    visible = INSTANCE_ART["opacity"](canvas)
    common = area(ImageChops.logical_and(footprint, visible))
    coverage = common / max(1, area(footprint))
    precision = common / max(1, area(visible))
    if precision < (.65 if clip_to_footprint else .97):
        raise ValueError(f"Published dungeon positions do not match model {file_id}")
    retention = {}
    if original_footprint is not None:
        retained = area(ImageChops.logical_and(original_footprint, visible)) / max(1, area(original_footprint))
        if retained < previous_coverage - .006:
            raise ValueError(f"Published dungeon positions lose reviewed geometry for model {file_id}")
        retention = {"retainedFootprintCoverage": round(retained, 3)}
    elif coverage <= previous_coverage:
        raise ValueError(f"Published dungeon positions do not improve the reviewed model {file_id}")
    observations = []
    for group_id, silhouette in silhouettes.items():
        fraction = area(ImageChops.logical_and(silhouette, visible)) / max(1, area(silhouette))
        if fraction < (.4 if group_id in partial_groups else PARTIAL_DUNGEON_ROOMS.get(group_id, .75)):
            raise ValueError(f"Published dungeon positions do not cover the expected room {group_id}")
        observation = {"groupId": group_id, "footprintCoverage": round(fraction, 3)}
        if fraction < .85:
            observation["tile"] = ("partial room footprint" if fraction >= .5 or group_id in partial_groups
                                   else "not published")
        observations.append(observation)
    if clip_to_footprint:
        # The original Underbelly tiles include bright opaque fill beyond their actual rooms.
        canvas.putalpha(ImageChops.multiply(canvas.getchannel("A"), footprint.convert("L")))
    artwork_evidence = {}
    if complete_artwork is not None:
        canvas, artwork_evidence = complete_artwork(root, model, project, canvas, footprint)
    canvas = canvas.rotate(display_yaw - placement[6], Image.Resampling.BICUBIC, expand=True)
    picture = INSTANCE_ART["encode_diagram"](canvas)
    return picture, {"wmoFileId": file_id, "wmoId": model_id, "nameSet": nameset, "sha256": digest(picture),
                     "groupCoverage": round(coverage, 3), "texturePrecision": round(precision, 3),
                     "groups": observations, "exteriorGroupsOmitted": exterior, "omittedLodLevels": lod,
                     "positionTileIds": sorted(used), "clippedToFootprint": clip_to_footprint} | retention | artwork_evidence


def dalaran_underbelly(tables, catalogue, read, positions=None, complete_artwork=None):
    world_id, parent_id, area_id, model_id, file_id = 2959, 1416, 16560, 18950, 7116370
    world = dungeon_identity(tables, catalogue, world_id, parent_id)
    wdt, adt, cell, placement_id = int(world["WdtFileDataID"]), 6983026, (30, 30), 69298959
    grid, = chunks(read(wdt))["MAID"]
    if adt not in struct.unpack_from("<3I", grid, (cell[1] * 64 + cell[0]) * 32)[1:]:
        raise ValueError("The Underbelly source tile is absent from the dungeon grid")
    placement, = (p for block in chunks(read(adt))["MODF"] for p in struct.iter_unpack("<II12f4H", block)
                  if p[:2] == (file_id, placement_id))
    if placement[5] != 0 or placement[7] != 0 or placement[-2:] != (0, 1024):
        raise ValueError("Unexpected City of Dalaran model placement")
    area, = (r for r in tables["AreaTable"] if int(r["ID"]) == area_id and int(r["ContinentID"]) == world_id)
    group_names = {"The Underbelly", "Cantrips & Crows", "Sewer"}
    named = [r for r in tables["WMOAreaTable"] if int(r["WMOID"]) == model_id and r["AreaName_lang"] in group_names]
    source_groups = {(int(r["WMOGroupID"]), r["AreaName_lang"]) for r in named if r["NameSetID"] == "0"}
    dungeon_groups = {(int(r["WMOGroupID"]), r["AreaName_lang"]) for r in named
                      if r["NameSetID"] == "1" and r["AreaTableID"] == area["ID"]}
    if not source_groups or source_groups != dungeon_groups:
        raise ValueError("The Underbelly groups do not match the paired City of Dalaran name sets")
    root = chunks(read(file_id))
    expected = {group for group, _ in source_groups}
    if positions:
        worlds, provenance = positions
        picture, receipt = positioned_dungeon_receipt(tables, root, file_id, model_id, 0, expected,
                                                       placement, worlds[world_id], .825, read, clip_to_footprint=True,
                                                       display_yaw=placement[6], complete_artwork=complete_artwork)
        receipt.update(provenance)
    else:
        picture, receipt = dungeon_model_receipt(tables, root, file_id, model_id, 0, expected, read,
                                                 placement[6], interior_only=False)
    return picture, receipt | {"areaId": area_id, "parentMapId": parent_id, "instanceGameMapId": world_id,
                               "name": "The Underbelly", "fragment": True, "wdtFileId": wdt,
                               "adtFileId": adt, "placement": list(placement)}


DUNGEON_MAP_FLOORS = "https://www.curseforge.com/wow/addons/dungeon-map/files/10601667"
DUNGEON_MAP_FLOORS_HASH = "f74cef096c9a6f298ecca67594334d3b5c7f127dd6b8ef1a13fd81f1260cfc5a"
# Floor, source label, client area, root model file and ID, and complete groups reviewed against the source tile list.
BLACKMAW_FLOORS = (
    (2, "Festering Grotto", 17310, 7216078, 19121, {78829, 78831, 78832, 78834, 78835, 79112, 83790}),
    (3, "Great Cave entrance", 16554, 7212893, 19081, {79030, 79033, 79037, 79039, 79550, 79551, 80284}),
    (4, "Great Cave lower paths", 16554, 7212893, 19081, {79034, 79035, 79554, 79556, 79557, 80306}),
    (5, "Great Cave central chamber", 16554, 7212893, 19081, {79030, 79555, 80304}),
    (6, "Below the pool", 16554, 7212893, 19081, {80305, 80982}),
)


def dungeon_floor_source(source):
    raw = source.read_bytes()
    if digest(raw) != DUNGEON_MAP_FLOORS_HASH:
        raise ValueError("Unexpected Dungeon Map floor source")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        layout, roster = (archive.read(f"DungeonMap/{name}.lua").decode("utf-8-sig")
                          for name in ("DungeonLayouts", "Roster"))
    return layout, roster


def published_floor_tiles(source, world_id):
    pattern = rf"^    \[{world_id}\] = \{{\n(.*?)^    \}},"
    layout, roster = (re.search(pattern, text, re.M | re.S)[1] for text in source)
    native_tiles = [int(value) for value in re.findall(r"^\s+\{ (\d+),", layout.split("        tiles = {\n", 1)[1], re.M)]
    sections = re.findall(r'\{ name = "([^"]+)"[^\n]*tiles = \{([^}]+)}', roster)
    return {floor: (name, {native_tiles[int(index) - 1] for index in re.findall(r"\d+", indices)})
            for floor, (name, indices) in enumerate(sections, 1)}


def blackmaw_interiors(tables, catalogue, source, read):
    world_id, parent_id = 2974, 1447
    world = dungeon_identity(tables, catalogue, world_id, parent_id)
    published = published_floor_tiles(source, world_id)
    known_floors = {entry["instance"]["floor"] for entry in catalogue if entry["instance"]["gameMapId"] == world_id}
    if known_floors != published.keys() or published[1][0] != "Surface":
        raise ValueError("The reviewed Blackmaw Hold floors no longer match the atlas")
    for floor, name, area_id, file_id, model_id, groups in BLACKMAW_FLOORS:
        source_name, tiles = published[floor]
        if source_name != name or not any(int(area["ID"]) == area_id and area["ContinentID"] == world["ID"]
                                          for area in tables["AreaTable"]):
            raise ValueError(f"Unexpected Blackmaw Hold floor identity for {name}")
        picture, receipt = dungeon_model_receipt(tables, chunks(read(file_id)), file_id, model_id, 0, groups,
                                                 read, 90, interior_only=True, reviewed_tiles=tiles)
        # Festering Grotto's published cut splits two native groups. Only complete groups are rendered.
        yield picture, receipt | {"areaId": area_id, "parentMapId": parent_id, "instanceGameMapId": world_id,
                                  "instanceFloor": floor, "name": name, "modelLocal": True, "fragment": floor == 2,
                                  "sourceFloorTiles": sorted(tiles), "sourceReference": DUNGEON_MAP_FLOORS}


# Physical map, parent UI map, area, WDT, object tile and grid cell, native placement, root file and model.
PLACED_DUNGEON_MODELS = (
    (3065, 1455, 16919, 7713294, 7726088, (31, 30), 69464566, 7732775, 20708),
    (289, 1422, 2057, 790713, 790745, (31, 31), 455528, 111490, 3293),
    (230, 1427, 17803, 780172, 780172, None, 4294967295, 8446058, 21773),
    (429, 1444, 2557, 780814, 780814, None, 4294967295, 109280, 3634),
)

# Match each published section name to its own independently catalogued wing and floor.
DUNGEON_SECTIONS = {
    3065: (("Main hall and upper walkways", "hall-of-thanes", 1), ("Lower chambers", "hall-of-thanes", 1)),
    289: (("The Reliquary", "scholomance", 1), ("Chamber of Summoning", "scholomance", 2),
          ("The Upper Study", "scholomance", 3), ("Headmaster's Study", "scholomance", 4)),
    230: (("Detention Block", "blackrock-depths", 1), ("Shadowforge City", "blackrock-depths", 2)),
    429: (("North · Gordok Commons", "dire-maul-north", 1), ("West · Capital Gardens", "dire-maul-west", 1),
          ("West · Court of the Highborne", "dire-maul-west", 2), ("West · Prison of Immol'Thar", "dire-maul-west", 3),
          ("East · Warpwood Quarter", "dire-maul-east", 1), ("East · Shrine of Eldretharr", "dire-maul-east", 2)),
}


EXTRA_DUNGEON_MODELS = (
    (33, 1421, 209, 790796, 790858, (27, 32), 218202, 109971, 689),
    (48, 1440, 719, 780169, 780169, None, 4294967295, 109197, 1204),
    (70, 1418, 1337, 791372, 791372, None, 4294967295, 109782, 1219),
    (90, 1426, 721, 782773, 782773, None, 4294967295, 109621, 1249),
    (109, 1435, 1417, 791166, 791166, None, 4294967295, 5742583, 16451),
    (189, 1420, 796, 788662, 788699, (29, 28), 353171, 7958652, 21127),
    (189, 1420, 796, 788662, 788789, (32, 28), 353170, 7958654, 21129),
    (189, 1420, 796, 788662, 788704, (29, 29), 353172, 7958650, 21122),
    (349, 1443, 2100, 788656, 788656, None, 4294967295, 109415, 3233),
)
EXTRA_DUNGEON_SECTIONS = {
    33: (("Courtyard and cells", "shadowfang-keep", 1), ("Dining Hall and kitchen", "shadowfang-keep", 1),
         ("The Wall Walk", "shadowfang-keep", 7), ("Lower Observatory", "shadowfang-keep", 4),
         ("Upper Observatory and Arugal's Chamber", "shadowfang-keep", 5)),
    48: (("Pools and Drowned Sacellum", "blackfathom-deeps", 1),
         ("Moonshrine Sanctum and Aku'mai", "blackfathom-deeps", 2)),
    70: (("Hall of the Keepers", "uldaman", 1), ("Khaz'Goroth's Seat", "uldaman", 2)),
    90: (None, None, ("Launch Bay and Engineering Labs", "gnomeregan", 3), ("Tinkers' Court", "gnomeregan", 4)),
    109: (("Entrance and upper ring", "sunken-temple", 1), ("Temple halls and balconies", "sunken-temple", 1),
          ("Lower ring and Pool of Tears", "sunken-temple", 1)),
    189: (("Graveyard", "scarlet-monastery-graveyard", 1), None,
          ("Armory", "scarlet-monastery-armory", 1), ("Cathedral", "scarlet-monastery-cathedral", 1)),
    349: (("Caverns of Maraudon", "maraudon", 1), ("Zaetar's Grave", "maraudon", 2)),
}
SCARLET_MODEL_SECTIONS = {21127: (1,), 21129: (3,), 21122: (4,)}
# The lower lab is listed on the following source floor, underneath the upper lab's native group 1161.
GNOMEREGAN_LOWER_LABS = {1141: {213297}, 1142: {213298}, 1153: {213307}}


def placed_world_model(world, wdt_id, source_id, cell, placement_id, file_id, read):
    if int(world["WdtFileDataID"]) != wdt_id:
        raise ValueError(f"Unexpected WDT source for world {world['ID']}")
    wdt = chunks(read(wdt_id))
    if cell is None:
        if source_id != wdt_id:
            raise ValueError("Unexpected global world model placement")
        records = wdt
    else:
        grid, = wdt["MAID"]
        indexed, = struct.unpack_from("<I", grid, (cell[1] * 64 + cell[0]) * 32 + 4)
        if indexed != source_id:
            raise ValueError(f"Object ADT {source_id} is absent from world {world['ID']}")
        records = chunks(read(source_id))
    placement, = (record for block in records["MODF"] for record in struct.iter_unpack("<II12f4H", block)
                  if record[:2] == (file_id, placement_id) and record[14] & 8)
    return placement


def floor_tile_groups(root, tables, model_id, read):
    tiles = defaultdict(set)
    for row in tables["WmoMinimapTexture"]:
        if int(row["WMOID"]) == model_id:
            tiles[int(row["GroupNum"])].add(int(row["FileDataID"]))
    file_ids, _, _ = base_group_layout(root)
    groups = []
    for number, (file_id,) in enumerate(struct.iter_unpack("<I", file_ids)):
        if not file_id or not tiles[number]:
            continue
        raw, = chunks(read(file_id))["MOGP"]
        group, = struct.unpack_from("<I", raw, 56)
        flags, = struct.unpack_from("<I", raw, 8)
        groups.append((group, tiles[number], bool(flags & INTERIOR_GROUP)))
    return groups


def placed_dungeon_interiors(tables, catalogue, source, read, models, section_catalog, positions=None):
    for world_id, parent_id, area_id, wdt, adt, cell, placement_id, file_id, model_id in models:
        world = dungeon_identity(tables, catalogue, world_id, parent_id)
        published = published_floor_tiles(source, world_id)
        sections = section_catalog[world_id]
        if len(published) != len(sections) or not any(int(area["ID"]) == area_id and area["ContinentID"] == world["ID"]
                                                     for area in tables["AreaTable"]):
            raise ValueError(f"Unexpected reviewed sections for dungeon {world_id}")
        selection = SCARLET_MODEL_SECTIONS.get(model_id, range(1, len(sections) + 1))
        for source_floor in selection:
            section = sections[source_floor - 1]
            if section is None:
                continue
            name, slug, floor = section
            source_name, tiles = published[source_floor]
            if source_name != name:
                raise ValueError(f"Unexpected section {source_floor} for dungeon {world_id}")
            atlas, = (entry for entry in catalogue if entry["instance"]["slug"] == slug
                      and entry["instance"]["gameMapId"] == world_id and entry["instance"]["floor"] == floor)
            placement = placed_world_model(world, wdt, adt, cell, placement_id, file_id, read)
            root = chunks(read(file_id))
            groups = floor_tile_groups(root, tables, model_id, read)
            complete = {group for group, files, _ in groups if files <= tiles}
            partial = sorted(group for group, files, inside in groups if inside and files & tiles and not files <= tiles)
            prior = POSITIONED_DUNGEON_SECTIONS.get(world_id, {}).get(source_floor) if positions else None
            if prior is not None:
                worlds, provenance = positions
                # Both the room and each of its tiles must belong to this published floor.
                included_parts = set(partial)
                picture, receipt = positioned_dungeon_receipt(tables, root, file_id, model_id, placement[15],
                                                               complete | included_parts, placement,
                                                               worlds[world_id], prior, read, global_model=cell is None,
                                                               partial_groups=included_parts, floor_tiles=tiles)
                if included_parts:
                    receipt["includedPartialGroups"] = partial
                    partial = []
                receipt.update(provenance)
            else:
                register_legacy_tiles = (world_id, source_floor) in LEGACY_DUNGEON_TILE_SECTIONS
                picture, receipt = dungeon_model_receipt(tables, root, file_id, model_id, placement[15], complete,
                                                         read, 90, interior_only=True, reviewed_tiles=tiles,
                                                         register_legacy_tiles=register_legacy_tiles)
            fragment = bool(partial) or (prior is not None and (receipt["groupCoverage"] < .93 or
                                                any("tile" in group for group in receipt["groups"])))
            yield picture, receipt | {"areaId": area_id, "parentMapId": parent_id, "instanceGameMapId": world_id,
                                      "instanceFloor": floor, "instanceMapId": atlas["id"], "sourceFloor": source_floor,
                                      "name": name, "modelLocal": True, "fragment": fragment,
                                      "sourceFloorTiles": sorted(tiles), "omittedPartialGroups": partial,
                                      "wdtFileId": wdt, "objectSourceId": adt, "objectTile": cell,
                                      "nativePlacement": list(placement), "sourceReference": DUNGEON_MAP_FLOORS}
            if positions and (world_id, source_floor) == (90, 4):
                worlds, provenance = positions
                lower_tiles = {group: files for group, files, inside in groups
                               if inside and group in GNOMEREGAN_LOWER_LABS}
                if lower_tiles != GNOMEREGAN_LOWER_LABS or not lower_tiles.keys() <= complete:
                    raise ValueError("The lower Engineering Labs tiles do not match the reviewed floor")
                upper_atlas, = (entry for entry in catalogue if entry["instance"]["slug"] == slug
                                and entry["instance"]["gameMapId"] == world_id and entry["instance"]["floor"] == 3)
                # Each published preview keeps its own verified placement and source hashes.
                placement = placed_world_model(world, wdt, adt, cell, placement_id, file_id, read)
                root = chunks(read(file_id))
                selected_tiles = set().union(*lower_tiles.values())
                picture, lower = positioned_dungeon_receipt(tables, root, file_id, model_id, placement[15],
                                                             lower_tiles.keys(), placement, worlds[world_id], .98, read,
                                                             global_model=cell is None, floor_tiles=selected_tiles)
                yield picture, lower | provenance | {
                    "areaId": area_id, "parentMapId": parent_id, "instanceGameMapId": world_id,
                    "instanceFloor": 3, "instanceMapId": upper_atlas["id"], "sourceFloor": source_floor,
                    "name": "Engineering Labs · Lower level", "modelLocal": True, "fragment": False,
                    "sourceFloorTiles": sorted(selected_tiles), "wdtFileId": wdt, "objectSourceId": adt,
                    "objectTile": cell, "nativePlacement": list(placement), "sourceReference": DUNGEON_MAP_FLOORS,
                }


def dungeon_interiors(tables, catalogue, read, positions=None):
    for target in DUNGEON_MODEL_INTERIORS:
        yield dungeon_model_interior(tables, target, catalogue, read)
    yield dalaran_underbelly(tables, catalogue, read, positions)


def outdoor_approach(tables, target, read, *, reviewed_tiles=None, expected_area_id=None, verify_terrain_area=False,
                     named_section=False, verify_model_name=False, openmap_rows=None, supplemental_groups=(), building=None,
                     cloudemap_sections=None, minimum_coverage=.8, tile_offsets=None, partial_tile_groups=(),
                     register_legacy_tiles=False, model_local=False):
    _, name, parent_id, wdt, adt, cell, placement_id, file_id, model_id = target
    world, = (r for r in tables["Map"] if r["InstanceType"] == "0" and int(r["WdtFileDataID"]) == wdt)
    zone, = (r for r in tables["UiMap"] if int(r["ID"]) == parent_id and r["System"] == "0" and r["Type"] == "3")
    assignment, = (r for r in tables["UiMapAssignment"] if r["UiMapID"] == zone["ID"]
                   and r["MapID"] == world["ID"] and r["OrderIndex"] == "0" and int(r["AreaID"]) > 0)
    placement = placed_world_model(world, wdt, adt, cell, placement_id, file_id, read)
    half = 51200 / 3
    west, east = half - placement[13], half - placement[10]
    south, north = half - placement[11], half - placement[8]
    if ((openmap_rows is None and not model_local and max(abs(placement[5]), abs(placement[7])) > 1)
            or placement[-1] != 1024
            or west >= float(assignment["Region_3"]) or east <= float(assignment["Region_0"])
            or south >= float(assignment["Region_4"]) or north <= float(assignment["Region_1"])):
        raise ValueError(f"Unexpected placement or parent bounds for {name}")
    # The MODF name set follows the doodad set in the placement record.
    nameset = placement[16]
    model_areas = [r for r in tables["WMOAreaTable"] if int(r["WMOID"]) == model_id and int(r["NameSetID"]) == nameset]
    area_id = int(assignment["AreaID"])
    terrain_evidence = {}
    if expected_area_id is not None:
        area, = (r for r in tables["AreaTable"] if int(r["ID"]) == expected_area_id
                 and r["ParentAreaID"] == assignment["AreaID"] and r["ContinentID"] == world["ID"])
        if verify_terrain_area:
            chunk = tuple(floor(placement[i] * 16 / (1600 / 3)) for i in (2, 4))
            terrain_adt, actual_area = terrain_area_at(wdt, *chunk, read)
            if actual_area != expected_area_id:
                raise ValueError(f"Unverified outdoor terrain area for {name}")
            terrain_evidence = {"anchorTerrainAdtId": terrain_adt, "anchorTerrainChunk": chunk}
        elif not any(r["AreaTableID"] == area["ID"] for r in model_areas):
            raise ValueError(f"Unverified named outdoor area for {name}")
        area_id = expected_area_id
    root = chunks(read(file_id))
    expected = {int(r["WMOGroupID"]) for r in model_areas if int(r["WMOGroupID"]) > 0}
    section_evidence = {}
    if verify_model_name:
        named, = (r for r in model_areas if r["WMOGroupID"] == "-1" and int(r["AreaTableID"]) == area_id
                  and r["AreaName_lang"] == name)
        section_evidence["nativeModelNameRecordId"] = int(named["ID"])
    if named_section:
        expected = {int(r["WMOGroupID"]) for r in model_areas
                    if r["AreaName_lang"] == name and int(r["AreaTableID"]) == area_id and int(r["WMOGroupID"]) > 0}
        if not expected:
            raise ValueError(f"No named city model section for {name}")
        section_evidence = {"placementSectionGroupId": min(expected)}
    elif reviewed_tiles is not None:
        selected = [(group, tiles) for group, tiles, inside in floor_tile_groups(root, tables, model_id, read)
                    if inside and tiles <= reviewed_tiles]
        if {tile for _, tiles in selected for tile in tiles} != reviewed_tiles:
            raise ValueError(f"Unexpected minimap tile inventory for {name}")
        expected = {group for group, _ in selected}
    section = None
    if named_section and cloudemap_sections:
        section = cloudemap_sections.get((placement_id, section_evidence["placementSectionGroupId"]))
    if section is not None:
        picture, receipt = positioned_cloudemap_section(tables, file_id, model_id, name, root, expected, placement,
                                                        int(world["ID"]), section, read)
    elif building is not None:
        picture, receipt = positioned_cloudemap_interior(tables, file_id, model_id, name, root, expected, placement,
                                                         int(world["ID"]), building, read)
    elif openmap_rows is None:
        picture, receipt = dungeon_model_receipt(tables, root, file_id, model_id, nameset, expected, read,
                                                 90 if model_local else placement[6], interior_only=True,
                                                 reviewed_tiles=reviewed_tiles,
                                                 minimum_coverage=minimum_coverage, tile_offsets=tile_offsets,
                                                 partial_tile_groups=partial_tile_groups,
                                                 register_legacy_tiles=register_legacy_tiles, audit_named_section=named_section)
    else:
        picture, receipt = positioned_openmap_interior(tables, target, root, expected, placement, int(world["ID"]),
                                                       openmap_rows, supplemental_groups, read)
    location = {"areaId": area_id, "parentMapId": parent_id, "name": name,
                "mapId": int(world["ID"]), "parentAssignmentId": int(assignment["ID"]),
                "placementId": placement_id, "nativePlacement": placement,
                "wdtFileId": wdt, "objectSourceId": adt, "objectTile": cell,
                "nativeModelAreaIds": sorted({int(r["AreaTableID"]) for r in model_areas}),
                "fragment": any("tile" in group for group in receipt["groups"])}
    orientation = {"modelLocal": True} if model_local else {}
    return picture, receipt | location | terrain_evidence | section_evidence | orientation


def native_map_point(assignment, coordinates):
    west, north, east, south = (float(assignment[f"Region_{index}"]) for index in (4, 3, 1, 0))
    origin = 51200 / 3
    return origin - west + coordinates[0] * (west - east), origin - north + coordinates[1] * (north - south)


def model_local_point(placement, x, y):
    angle = radians(placement[6])
    dx, dy = x - placement[2], y - placement[4]
    return sin(angle) * dx + cos(angle) * dy, cos(angle) * dx - sin(angle) * dy


def model_contains_point(room, placement, x, y):
    local_x, local_y = model_local_point(placement, x, y)
    footprint = INSTANCE_ART["silhouette"](room, (3, 3), 0, 0,
        project=lambda px, py: (1 + 2 * (px - local_x), 1 - 2 * (py - local_y)))
    return bool(footprint.getpixel((1, 1)))


def wiserunner_cave(tables, read):
    target = (None, "Seer Wiserunner's cave", 1412, 782779, 784651, (31, 34), 175997, 110497, 605)
    picture, receipt = outdoor_approach(tables, target, read, reviewed_tiles={214406}, minimum_coverage=.93)
    assignment, = (row for row in tables["UiMapAssignment"] if row["ID"] == "46722" and row["UiMapID"] == "1412"
                    and row["MapID"] == "1" and row["AreaID"] == "215")
    group, = chunks(read(110498))["MOGP"]
    point = (.343, .433)
    if (receipt["parentAssignmentId"] != int(assignment["ID"]) or receipt["nameSet"] != 24 or receipt["fragment"]
            or [entry["groupId"] for entry in receipt["groups"]] != [1650]
            or struct.unpack_from("<I", group, 56) != (1650,)
            or not model_contains_point(group, receipt["nativePlacement"], *native_map_point(assignment, point))):
        raise ValueError("The Forever quest location does not match the reviewed Mulgore cave")
    return "placement-175997.jpg", picture, receipt | {
        "sourceReference": WISERUNNER_LOCATION, "questReference": WISERUNNER_QUEST, "questId": 772,
        "npcId": 2984, "referenceMapPosition": point, "sourceTileIds": [214406],
    }


def reviewed_quest_caves(tables, read, openmap_rows):
    hive = ("mini-hive_c_albino, mini-hive_e_albino, mini-hive_f_albino", "Hive'Zora · Southeastern tunnels",
            1451, 782779, 784226, (29, 46), 24646128, 110906, 3193)
    tiles = set(range(214745, 214757))
    picture, receipt = outdoor_approach(tables, hive, read, expected_area_id=2743, verify_terrain_area=True,
                                         openmap_rows=openmap_rows, reviewed_tiles=tiles)
    if (receipt["fragment"] or receipt["groupCoverage"] < .98 or receipt["texturePrecision"] < .99
            or set(receipt["sourceTileIds"]) != tiles
            or {group["groupId"] for group in receipt["groups"]}
            != {16872, 16873, 16875, 16876, 16877, 16878, 16879, 16880, 16881}):
        raise ValueError("Incomplete original tiles for the southeastern Hive'Zora tunnels")
    yield "placement-24646128.jpg", picture, receipt | {
        "sourceReference": ADDON_REFERENCE, "questReference": "https://zephras.com/forever/enUS/quest/8309/",
    }

    world_map_pro = {
        "sourceReference": "https://www.curseforge.com/wow/addons/world-map-pro/files/10641035",
        "sourceArchiveSha256": "cd30d822e263d33c047f1f161af2c2b80c3c1119bcb7616435983162d7a348a9",
    }
    questie_trace = {
        "positionSource": "https://github.com/Questie/QuestieDB/blob/v1.1.19/src/corrections/Forever/traces/foreverNpcTraces.lua",
        "positionSourceSha256": "db2c818438a0306c41f6be5c497ea0372737dc7af016b57a44ee970e62e495a8",
    }
    # The published position must lie in the cited group's footprint on the given surface assignment.
    # Tilted placements retain their native model axes so the preview does not suggest a world orientation.
    interiors = (
        ((None, "Bristle Hills · Snargl's cave", 2548, 775971, 779023, (37, 48), 66786223, 110512, 720),
         69323, 16591, None, 1775, {1775}, (214411,), (.161, .733), False,
         {"questReference": "https://questing.wiki/wow-forever/zones/16591/", "questId": 94533}),
        ((None, "Sootfur's den", 2548, 775971, 779583, (40, 49), 67833067, 110497, 605),
         69323, 16591, None, 1650, {1650}, (214406,), (.5392, .8614), False,
         {"locationReference": "https://www.wowhead.com/forever/npc=258522/sootfur", "npcId": 258522} | questie_trace),
        ((None, "Dae'gun · Bunker", 2482, 782779, 785721, (36, 21), 65735051, 113183, 677),
         69032, 616, 16866, 43, {43}, (217002,), (.493, .327), False,
         {"locationReference": "https://www.youtube.com/watch?v=uaU_Ex5Wx3I", "npcId": 267121}),
        ((None, "Executor Asharell's cave", 1428, 775971, 778828, (36, 47), 69515311, 797198, 7267),
         46738, 46, None, 35993, {35993}, (839925,), (.7266, .6878), False,
         {"locationReference": "https://www.wowhead.com/forever/npc=270451/executor-asharell",
          "npcId": 270451} | questie_trace),
        ((None, "Saegrund waterfall cave", 1437, 775971, 778978, (37, 39), 67736841, 110494, 719),
         46747, 11, None, 1627, {1627}, (214405,), (.6576, .7652), True,
         {"locationReference": "https://www.wowhead.com/forever/de/npc=258203/hervdana-saegrund",
          "npcId": 258203} | questie_trace),
        ((None, "Gordunni Outpost · Ohk'zi's cave", 1444, 782779, 784671, (31, 38), 291496, 111378, 722),
         46754, 357, 1103, 1665, {1663, 1664, 1665, 1667}, (215274, 215275, 215276, 215277), (.7486, .2573), True,
         {"questReference": "https://zephras.com/forever/enUS/quest/92858/", "questId": 92858,
          "npcId": 222233} | questie_trace),
        ((None, "Forlorn Ridge · Kajind's cave", 1447, 782779, 786626, (40, 26), 568081, 110497, 605),
         46757, 16, 1233, 1650, {1650}, (214406,), (.2546, .6622), True,
         {"locationReference": "https://www.wowhead.com/forever/npc=221400/kajind",
          "questReference": "https://legacyofwarcraft.com/db/forever/quest/81682.html", "questId": 81682,
          "npcId": 221400} | questie_trace),
        ((None, "Twilight's Shroud · Eastern burrow", 2548, 775971, 779198, (38, 46), 68581178, 7579002, 20522),
         69323, 16591, 16685, 81739, {81739}, (8113168,), (.3221, .4216), False,
         {"locationReference": "https://wowhelm.com/forever/npc/256799/twilight-champion",
          "npcId": 256799} | questie_trace),
        ((None, "Rog'mar · Neza's burrow", 2548, 775971, 779748, (41, 47), 67228622, 113192, 453),
         69323, 16591, 16743, 3041, {3041, 31106}, (217005, 466619), (.6046, .4786), False,
         {"locationReference": "https://azeroth.wiki/forever/creatures/neza-bloodsnout",
          "npcId": 258031} | questie_trace),
    )
    for interior in interiors:
        (target, assignment_id, parent_area, terrain_area, group_id, expected_groups,
         tiles, point, model_local, provenance) = interior
        picture, receipt = outdoor_approach(tables, target, read, reviewed_tiles=set(tiles), minimum_coverage=.95,
                                             expected_area_id=terrain_area, verify_terrain_area=terrain_area is not None,
                                             model_local=model_local)
        assignment, = (row for row in tables["UiMapAssignment"] if row["ID"] == str(assignment_id)
                        and row["UiMapID"] == str(target[2]) and row["MapID"] == str(receipt["mapId"])
                        and row["AreaID"] == str(parent_area))
        groups, *_ = model_groups(chunks(read(target[7])), tables, target[8], {group_id}, read, interior_only=True)
        (native_group_id, _, group, _), = groups
        if (receipt["parentAssignmentId"] != assignment_id or receipt["areaId"] != (terrain_area or parent_area)
                or receipt["fragment"] or native_group_id != group_id
                or {entry["groupId"] for entry in receipt["groups"]} != expected_groups
                or not model_contains_point(group, receipt["nativePlacement"], *native_map_point(assignment, point))):
            raise ValueError(f"The Forever quest location does not match the reviewed interior for {target[1]}")
        yield f"placement-{target[6]}.jpg", picture, receipt | world_map_pro | provenance | {
            "referenceMapPosition": point, "sourceTileIds": list(tiles),
        }


def mage_quarter_artwork(tables, target, read):
    # Mixed tile grids also list textures that sit entirely outside these eight room footprints.
    reviewed = {84671: 8115204, 84685: 8115238, 84686: 8115246, 84687: 8115248,
                84690: 8115254, 84691: 8115256, 84705: 8115290, 84848: 8115576}
    root = chunks(read(target[7]))
    model_id = target[8]
    native_tiles = {group: tiles for group, tiles, inside in floor_tile_groups(root, tables, model_id, read)
                    if inside and group in reviewed}
    if native_tiles.keys() != reviewed.keys() or any(tile not in native_tiles[group] for group, tile in reviewed.items()):
        raise ValueError("Unexpected Stormwind Mage Quarter texture assignments")
    excluded = set().union(*(native_tiles[group] - {tile} for group, tile in reviewed.items()))
    if len(excluded) != 17:
        raise ValueError("Unexpected Stormwind Mage Quarter outer tile inventory")
    filtered = tables | {"WmoMinimapTexture": [row for row in tables["WmoMinimapTexture"]
                         if int(row["WMOID"]) != model_id or int(row["FileDataID"]) not in excluded]}
    offsets = dict.fromkeys(reviewed, (0, -1))
    partial_groups = {84686, 84687, 84690}
    picture, receipt = outdoor_approach(filtered, target, read, named_section=True, minimum_coverage=.97,
                                         tile_offsets=offsets, partial_tile_groups=partial_groups)
    if {group["groupId"] for group in receipt["groups"] if "tile" in group} != partial_groups:
        raise ValueError("Unexpected Stormwind Mage Quarter partial room inventory")
    return picture, receipt | {"registeredSourceTileIds": reviewed, "excludedSourceTileIds": sorted(excluded),
                               "tileOffsets": offsets}


def shendralas_temple(tables, read):
    target = (None, "Shen'dralas temple", 2652, 782779, 784181, (29, 37), 65878977, 446610, 5829)
    tiles = {453823, 453824}
    picture, receipt = outdoor_approach(tables, target, read, reviewed_tiles=tiles, minimum_coverage=.98)
    assignment, = (row for row in tables["UiMapAssignment"] if int(row["ID"]) == receipt["parentAssignmentId"])
    if (receipt["parentAssignmentId"], receipt["areaId"], receipt["mapId"], receipt["fragment"]) != (69778, 16651, 1, False):
        raise ValueError("Unexpected Shen'dralas temple map identity")

    # The published position of the quest turn-in identifies this particular temple placement.
    coordinates = (.474, .763)
    x, y = native_map_point(assignment, coordinates)
    tile_yards = 1600 / 3
    terrain_adt, area = terrain_area_at(target[3], floor(x * 16 / tile_yards), floor(y * 16 / tile_yards), read)
    placement = receipt["nativePlacement"]
    root = chunks(read(target[7]))
    group_ids, _, _ = base_group_layout(root)
    if terrain_adt != 784430 or area != receipt["areaId"] or struct.unpack_from("<I", group_ids, 8)[0] != 446613:
        raise ValueError("Unexpected Magister Kirandis terrain or temple placement")
    room, = chunks(read(446613))["MOGP"]
    group, = struct.unpack_from("<I", room, 56)
    if group != 28117 or not model_contains_point(room, placement, x, y):
        raise ValueError("Magister Kirandis is outside the verified temple room")
    return "placement-65878977.jpg", picture, receipt | {
        "sourceReference": "https://warcraftforever.wiki/wiki/Magister_Kirandis",
        "questNpcId": 254656, "questId": 93394, "questTurnInMapPosition": coordinates,
        "questTurnInModelGroupId": group, "anchorTerrainAdtId": terrain_adt, "sourceTileIds": sorted(tiles)}


def shendralas_temple_floors(tables, read, source):
    parent, area, wdt, obj, cell = 2652, 16651, 782779, 784181, (29, 37)
    placement_id, root_id, group_id, room_file = 65878977, 446610, 28117, 446613
    assignment, = (row for row in tables["UiMapAssignment"] if
                   (row["ID"], row["UiMapID"], row["MapID"], row["AreaID"]) == ("69778", str(parent), "1", str(area)))
    world, = (row for row in tables["Map"] if row["ID"] == "1")
    placement = placed_world_model(world, wdt, obj, cell, placement_id, root_id, read)
    root = chunks(read(root_id))
    group_files, _, _ = base_group_layout(root)
    group, = chunks(read(room_file))["MOGP"]
    if (struct.unpack_from("<I", group_files, 8) != (room_file,) or
            struct.unpack_from("<I", root["MOHD"][0], 32) != (5829,) or
            struct.unpack_from("<I", group, 56) != (group_id,)):
        raise ValueError("Unexpected placed Shen'dralas temple interior")

    inventory = (source / "temple-floor-textures.json").read_bytes()
    if digest(inventory) != "891ce77c45c1258a0578e25bccd87203a2142788645f9bf32d2b8f0c9dfec461":
        raise ValueError("Unexpected Forever temple material inventory")
    textures = json.loads(inventory)

    def read_texture(file_id):
        data = (source / f"{file_id}.blp").read_bytes()
        if digest(data) != textures.get(str(file_id)):
            raise ValueError(f"Unverified Forever temple texture {file_id}")
        return data

    west, south, _, east, north, _ = struct.unpack_from("<6f", group, 12)
    scale = 5
    size = (ceil(scale * (east - west)) + 2, ceil(scale * (north - south)) + 2)

    def project(x, y):
        return 1 + scale * (x - west), 1 + scale * (north - y)

    floors = ((1, "Ground floor", (-9, 12), (.474, .777), 253358),
              (2, "Upper floor", (12, 23), (.462, .780), 156771))
    for number, name, elevation, coordinates, expected_pixels in floors:
        x, y = native_map_point(assignment, coordinates)
        terrain_adt, terrain_area = terrain_area_at(wdt, floor(x * 16 / (1600 / 3)), floor(y * 16 / (1600 / 3)), read)
        canvas, materials = render_opaque_model_floor(root, [group], project, size, read_texture, elevation=elevation)
        alpha = canvas.getchannel("A")
        pixels = alpha.histogram()[255]
        px, py = map(round, project(*model_local_point(placement, x, y)))
        if (terrain_area != area or pixels != expected_pixels or
                not (0 <= px < size[0] and 0 <= py < size[1] and alpha.getpixel((px, py)) == 255)):
            raise ValueError(f"The published location does not match the {name.lower()} of the temple")
        picture = INSTANCE_ART["encode_diagram"](canvas)
        receipt = {"name": f"Shen'dralas temple · {name}", "parentMapId": parent, "parentAssignmentId": 69778,
                   "areaId": area, "mapId": 1, "wdtFileId": wdt, "objectSourceId": obj, "objectTile": cell,
                   "anchorTerrainAdtId": terrain_adt, "placementId": placement_id, "nativePlacement": placement,
                   "wmoFileId": root_id, "wmoId": 5829, "nativeModelGroupId": group_id, "modelLocal": True,
                   "placedModelFloor": number, "nativeElevation": elevation, "nativeSurfacePixels": pixels,
                   "sourceReference": "https://wow.gg/guides/wow-forever-spectral-magisters-commission",
                   "referenceMapPosition": coordinates, "sha256": digest(picture),
                   "materialSources": [{"fileDataId": file_id, "sha256": textures[str(file_id)],
                                        "url": f"https://wago.tools/api/casc/{file_id}?version={BUILD}"}
                                       for file_id in sorted(materials)]}
        yield f"placement-{placement_id}-floor-{number}.jpg", picture, receipt


def falaath_village_floors(tables, read, source):
    buildings = (
        ("Falaath Village", (16636, 7200000, (29, 26)), (65475317, 7704156, 20737, ((7749032, 82637),), ()), 6, (.488, .539),
         "https://utils.im/en/wowforever/quests/92528",
         "https://wowhandbook.com/news/among-the-faithful-quest-guide/",
         (("Northern inn · Ground floor", (0, 11.3), 48346,
           "21ed482b31466c6538530de4aa8552c9436e8af8953482c8dea8b6327ba01d1f"),
          ("Northern inn · Upper floor", (9, 17.4), 26192,
           "bebd5bf94a73a570647f7bb7a53c34f4837c343f6121ec71a4b3e84f4c6c8168"))),
        ("Falaath Village", (16636, 7200000, (29, 26)), (65638215, 7749471, 20741, ((7749486, 82654),), ()), 6, (.504, .569),
         "https://www.playermanual.com/games/world-of-warcraft/forever/leveling-quests/havoc-in-the-highlands/",
         "https://www.magicgameworld.com/wow-forever-havoc-in-the-highlands-guide-to-commander-cyclas-and-stolen-supplies/",
         (("Riverside hall · Main floor", (-6.1, 11.4), 98497,
           "6b713d9959b436dd7d7c7c738e2ce6b7f82c42b5186e63147801ff1bddd39a16"),)),
    )
    return zephras_building_floors(tables, read, source, "ForeverFalaathFloorMaterials.json", buildings)


def zephras_watch_floors(tables, read, source):
    buildings = (
        ("West Pylon Watchtower", (17674, 7200040, (28, 27)), (65794198, 7704164, 20659, ((7704312, 82233),), ()), 8, (.411, .641),
         "https://www.wowhead.com/forever/quest=93927/a-last-request",
         "https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/a-last-request-watchtower/",
         (("Ground floor", (-.7, 8), 43798,
           "ee7a890b1a0ef40530a30f4d6b4a4c2e2561a8778aa7beebed5e078c9964a9ee"),
          ("Spiral stairs", (9, 39.6), 20450,
           "878c9ecd5ea34e86f5e3472cadfcfd39b278c28380c565537e178a0064a174a2"),
          ("Upper platform", (36, 43.5), 23930,
           "8cce4dcbf4ba8e8419329899a100bda5b3a0cfb504f0ca191b4e03c26034e29f"))),
        ("East Pylon Watchtower", (17675, 7200055, (31, 27)), (65794208, 7704164, 20659, ((7704312, 82233),), ()), 8, (.696, .671),
         "https://bindonforever.com/quest/93320",
         "https://playermanual.com/games/world-of-warcraft/forever/npcs/yorana-windyreed/",
         (("Ground floor", (-.7, 8), 43798,
           "ee7a890b1a0ef40530a30f4d6b4a4c2e2561a8778aa7beebed5e078c9964a9ee"),)),
        ("Gustberry Lowlands villa", (16626, 7200050, (30, 27)), (65794201, 7704155, 20690, ((7726627, 82241),), ()), 6, (.655, .656),
         "https://www.playermanual.com/games/world-of-warcraft/forever/leveling-quests/breaking-the-breaker/",
         "https://gitm.gg/guides/wow-forever-gustberry-lowlands-quests/",
         (("Main floor", (0, 11.3), 47600,
           "05b7e971e780f76a095a7c171f8ee39d6494ec7bff4c40803e2f0578afe39cd9"),)),
    )
    return chain(zephras_building_floors(tables, read, source, "ForeverZephrasWatchMaterials.json", buildings),
                 valanaar_council_floors(tables, read))


def valanaar_council_floors(tables, read):
    placement, parent, area = 66141812, 2521, 16638
    assignment, = (row for row in tables["UiMapAssignment"] if
                   (row["ID"], row["UiMapID"], row["MapID"]) == ("69208", str(parent), "2991"))
    coordinates = (.661, .767)
    floors = (("Lower rooms", 82243, 7726516, 8113187, .963,
               "861e855a1872ebdc3a414a4b7c5fb581583128198f7b7c2c2d4a24ba5d7c35f4"),
              ("Upper chamber", 82244, 7726519, 8113195, .959,
               "ff579a869b36e5cb8b333a1f9ec7719d123b18c727f5701733f24f07209950c6"))
    for number, (label, group_id, group_file, tile, coverage, sha256) in enumerate(floors, 1):
        target = (None, f"Valanaar · Council tree · {label}", parent, 7198644, 7200050, (30, 27), placement, 7704157, 20691)
        picture, receipt = verified_outdoor_tile_floor(tables, read, target, area, assignment, coordinates,
                                                        group_id, group_file, tile, coverage, sha256)
        yield f"placement-{placement}-floor-{number}.jpg", picture, receipt | {
            "placedModelFloor": number, "modelLocal": True, "referenceMapPosition": coordinates,
            "sourceTileIds": [tile], "nativeModelGroupId": group_id,
            "sourceReference": "https://bindonforever.com/quest/92880",
            "floorReference": "https://bindonforever.com/quest/93320",
        }


def verified_outdoor_tile_floor(tables, read, target, area, assignment, coordinates, group_id, group_file, tile, coverage, sha256):
    picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area, verify_terrain_area=True,
                                         reviewed_tiles={tile}, minimum_coverage=.94)
    group, = chunks(read(group_file))["MOGP"]
    if ([row["groupId"] for row in receipt["groups"]] != [group_id] or receipt["groupCoverage"] != coverage or
            receipt["sha256"] != sha256 or receipt["fragment"] or
            struct.unpack_from("<I", group, 56) != (group_id,) or
            not model_contains_point(group, receipt["nativePlacement"], *native_map_point(assignment, coordinates))):
        raise ValueError(f"Unexpected outdoor floor artwork for {target[1]}")
    return picture, receipt


def riverglades_quest_floors(tables, read, source):
    parent, wdt = 2548, 775971
    assignment, = (row for row in tables["UiMapAssignment"] if
                   (row["ID"], row["UiMapID"], row["MapID"]) == ("69323", str(parent), "0"))
    floors = (
        ("Farholde Keep · Chapel", 1, (16724, 779758, (41, 49)), (67711075, 7575423, 20428), (.618, .831),
         81419, 7576925, 8112604, .964, "5f9d2359588e12a9e5f023ff711d7d4b3198c15a3698984f802a94d6415fc5a9",
         "https://questing.wiki/wow-forever/quests/96083/", "https://azeroth.wiki/forever/creatures/sister-rowland"),
        ("Farholde Keep · Infirmary", 1, (16724, 779753, (41, 48)), (67711047, 7575427, 20516), (.655, .790),
         81714, 7577962, 8112608, .949, "f46df00846df275a9a9063469a02d6110aed8d03c66bdb45f35cf40cd7ae2fa4",
         "https://zephras.com/forever/enUS/quest/96081/", "https://foreverdb.net/quest/96083-clerical-quarantine"),
        ("Powderfuse Port · Mining trainer's workshop", 1, (16727, 779908, (42, 47)), (69547476, 429613, 6253), (.778, .509),
         30174, 429614, 435389, .969, "bf30834f7d63da70b14e50883ba1b1c2a31c8730f736c95081a85ea445b850de",
         "https://www.magicgameworld.com/wow-forever-where-to-train-mining-before-an-iron-run-in-riverglades/", None),
        ("Farholde Keep · Command rooms · Lower hall", 1, (16724, 779578, (40, 48)),
         (70145046, 7873184, 20959), (.667, .811), 83537, 7875180, 8112833, .951,
         "524d5cd5effba43077a4b6b1f49d7020ff2b2500e52732f03b0bcecdf39cebf0",
         "https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/frazzlesparks-crate/", None),
        ("Farholde Keep · Command rooms · Upper hall", 2, (16724, 779578, (40, 48)),
         (70145046, 7873184, 20959), (.667, .811), 83548, 7875162, 8112789, .964,
         "571a0d1c32f1948dee4a7d5d8bb0037bbd99b683ccab5d19e1d66c35045f1df3",
         "https://www.wowforeveraddon.com/guides/quests/riverglades/news-to-farholde/",
         "https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/overlord-kilgar-head-farholde-tabard/"),
        ("Twilight's Shroud · Overlord Kilgar's hall", 1, (16685, 779013, (37, 46)),
         (68528002, 7652286, 20557), (.260, .440), 81811, 7670367, 8111192, .966,
         "982c55f384b17266eb50054b51ffede522f19117a843695823f0fce9454c12cc",
         "https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/overlord-kilgar-head-farholde-tabard/", None),
    )
    for name, number, location, model, coordinates, group_id, group_file, tile, coverage, sha256, source_url, floor_reference in floors:
        area, obj, cell = location
        placement, root, model_id = model
        target = (None, name, parent, wdt, obj, cell, placement, root, model_id)
        picture, receipt = verified_outdoor_tile_floor(tables, read, target, area, assignment, coordinates,
                                                        group_id, group_file, tile, coverage, sha256)
        evidence = {"floorReference": floor_reference} if floor_reference else {}
        yield f"placement-{placement}-floor-{number}.jpg", picture, receipt | evidence | {
            "placedModelFloor": number, "modelLocal": True, "referenceMapPosition": coordinates,
            "sourceTileIds": [tile], "nativeModelGroupId": group_id, "sourceReference": source_url,
        }
    yield eastwind_ship_deck(tables, read, source, assignment)


def eastwind_ship_deck(tables, read, source, assignment):
    parent, area, wdt, obj, cell = 2548, 16728, 775971, 5314371, (43, 46)
    placement_id, root_id, model_id, group_id, group_file = 66894552, 111424, 3214, 16995, 111425
    world, = (row for row in tables["Map"] if row["ID"] == "0" and row["InstanceType"] == "0")
    placement = placed_world_model(world, wdt, obj, cell, placement_id, root_id, read)
    terrain_adt, terrain_area = terrain_area_at(
        wdt, floor(placement[2] * 16 / (1600 / 3)), floor(placement[4] * 16 / (1600 / 3)), read)
    root = chunks(read(root_id))
    base_files, _, _ = base_group_layout(root)
    group, = chunks(read(group_file))["MOGP"]
    if (terrain_area != area or struct.unpack_from("<I", root["MOHD"][0], 32) != (model_id,) or
            struct.unpack_from("<I", base_files) != (group_file,) or struct.unpack_from("<I", group, 56) != (group_id,) or
            any(int(row["WMOID"]) == model_id and int(row["GroupNum"]) == 0 for row in tables["WmoMinimapTexture"])):
        raise ValueError("Unexpected Eastwind Shore ship deck")

    textures = json.loads(Path(__file__).with_name("ForeverEastwindDeckMaterials.json").read_bytes())

    def read_texture(file_id):
        data = (source / f"{file_id}.blp").read_bytes()
        if digest(data) != textures.get(str(file_id)):
            raise ValueError(f"Unverified Eastwind Shore deck texture {file_id}")
        return data

    west, south, _, east, north, _ = struct.unpack_from("<6f", group, 12)
    scale = 6
    size = (ceil(scale * (east - west)) + 2, ceil(scale * (north - south)) + 2)

    def project(x, y):
        return 1 + scale * (x - west), 1 + scale * (north - y)

    elevation = (.5, 14)
    canvas, materials = render_opaque_model_floor(root, [group], project, size, read_texture, elevation=elevation)
    picture = INSTANCE_ART["encode_diagram"](canvas)
    sha256 = "a50be008f7b492767e9dc6c2fe8e2127538df49d834d6464dc4919f766d9f0e4"
    positions = ((.913, .397), (.912, .398))
    alpha = canvas.getchannel("A")
    if digest(picture) != sha256 or alpha.histogram()[255] != 68912:
        raise ValueError("Eastwind Shore ship deck artwork changed")
    for position in positions:
        x, y = native_map_point(assignment, position)
        pixel = tuple(map(round, project(*model_local_point(placement, x, y))))
        if alpha.getpixel(pixel) != 255:
            raise ValueError("Eastwind Shore quest positions do not match the ship deck")
    receipt = {"name": "Eastwind Shore · Eastsea ship deck", "parentMapId": parent, "parentAssignmentId": 69323,
               "areaId": area, "mapId": 0, "wdtFileId": wdt, "objectSourceId": obj, "objectTile": cell,
               "anchorTerrainAdtId": terrain_adt, "placementId": placement_id, "nativePlacement": placement,
               "wmoFileId": root_id, "wmoId": model_id, "nativeModelGroupId": group_id, "modelLocal": True,
               "placedModelFloor": 1, "nativeElevation": elevation, "nativeSurfacePixels": 68912, "sha256": sha256,
               "referenceMapPositions": positions,
               "sourceReference": "https://www.wowhead.com/forever/quest=95293/smugglers-special",
               "floorReference": "https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/smugglers-special-and-bargain/",
               "materialSources": [{"fileDataId": file_id, "sha256": textures[str(file_id)],
                                    "url": f"https://wago.tools/api/casc/{file_id}?version={BUILD}"}
                                   for file_id in sorted(materials)]}
    return f"placement-{placement_id}-floor-1.jpg", picture, receipt


def shendar_quest_floors(tables, read, source):
    buildings = (
        ("Shen'dar Village quest hall", (16624, 7199950, (28, 25)),
         (65861728, 7704163, 20695, ((7726647, 82252), (7726652, 82253)), ()), 6, (.4488, .4553),
         "https://www.x1x.tw/wow/en/quest/93036/",
         "https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/infiltrating-the-cult/",
         (("Main floor", (-2, 8), 123999,
           "5c81f9967ddb399ccbad79a3f2e154502f6560c3dc7020a1f5484efb9020f0c9"),)),
        ("Shen'dar Highlands secluded house", (16623, 7200000, (29, 26)),
         (66629247, 7704158, 20692, ((7726562, 82245), (7726566, 82246), (7726569, 82247)), (8111228, 8111230)),
         9, (.5604, .5877), "https://www.x1x.tw/wow/en/quest/92643/",
         "https://www.playermanual.com/games/world-of-warcraft/forever/leveling-quests/the-turncoat-secluded-house/",
         (("Ground floor", (-2.1, 5.3), 36475,
           "81b07e126f97029b0683802041b0a91d89921865cb09a344719c4455f144dff5"),)),
    )
    return zephras_building_floors(tables, read, source, "ForeverShendarFloorMaterials.json", buildings)


def zephras_building_floors(tables, read, source, material_inventory, buildings):
    world_id, parent, wdt = 2991, 2521, 7198644
    world, = (row for row in tables["Map"] if row["ID"] == str(world_id) and row["InstanceType"] == "0")
    assignment, = (row for row in tables["UiMapAssignment"] if
                   (row["ID"], row["UiMapID"], row["MapID"]) == ("69208", str(parent), str(world_id)))
    textures = json.loads(Path(__file__).with_name(material_inventory).read_bytes())

    def read_texture(file_id):
        data = (source / f"{file_id}.blp").read_bytes()
        if digest(data) != textures.get(str(file_id)):
            raise ValueError(f"Unverified Zephras Isle material {file_id}")
        return data

    for building, location, model, scale, coordinates, source_url, floor_reference, floors in buildings:
        area, obj, cell = location
        placement_id, root_id, model_id, reviewed_groups, reviewed_tiles = model
        placement = placed_world_model(world, wdt, obj, cell, placement_id, root_id, read)
        terrain_adt, terrain_area = terrain_area_at(
            wdt, floor(placement[2] * 16 / (1600 / 3)), floor(placement[4] * 16 / (1600 / 3)), read)
        root = chunks(read(root_id))
        group_files, _, _ = base_group_layout(root)
        file_ids = tuple(file_id for file_id, _ in reviewed_groups)
        group_ids = tuple(group_id for _, group_id in reviewed_groups)
        groups = [chunks(read(file_id))["MOGP"][0] for file_id in file_ids]
        tile_ids = tuple(sorted(int(row["FileDataID"]) for row in tables["WmoMinimapTexture"]
                                if int(row["WMOID"]) == model_id))
        if (terrain_area != area or struct.unpack_from("<I", root["MOHD"][0], 32) != (model_id,) or
                group_files != struct.pack(f"<{len(file_ids)}I", *file_ids) or
                tuple(struct.unpack_from("<I", group, 56)[0] for group in groups) != group_ids or tile_ids != reviewed_tiles):
            raise ValueError(f"Unexpected native Zephras Isle building {placement_id}")

        bounds = [struct.unpack_from("<6f", group, 12) for group in groups]
        west, south = (min(bound[axis] for bound in bounds) for axis in (0, 1))
        east, north = (max(bound[axis] for bound in bounds) for axis in (3, 4))
        group_evidence = ({"nativeModelGroupId": group_ids[0]} if len(group_ids) == 1
                          else {"nativeModelGroupIds": group_ids, "nativeMinimapInventory": tile_ids})
        size = (ceil(scale * (east - west)) + 2, ceil(scale * (north - south)) + 2)

        def project(x, y):
            return 1 + scale * (x - west), 1 + scale * (north - y)

        reference_pixel = tuple(map(round, project(*model_local_point(placement, *native_map_point(assignment, coordinates)))))
        for number, (name, elevation, expected_pixels, expected_sha) in enumerate(floors, 1):
            canvas, materials = render_opaque_model_floor(root, groups, project, size, read_texture, elevation=elevation)
            image = INSTANCE_ART["encode_diagram"](canvas)
            alpha = canvas.getchannel("A")
            # The reported map point identifies the building. A guide establishes which level the player visits.
            if (alpha.histogram()[255] != expected_pixels or digest(image) != expected_sha or
                    number == 1 and alpha.getpixel(reference_pixel) != 255):
                raise ValueError(f"Unexpected rendered Zephras Isle floor {building} · {name}")
            receipt = {"name": f"{building} · {name}", "parentMapId": parent, "parentAssignmentId": 69208,
                       "areaId": area, "mapId": world_id, "wdtFileId": wdt, "objectSourceId": obj, "objectTile": cell,
                       "anchorTerrainAdtId": terrain_adt, "placementId": placement_id, "nativePlacement": placement,
                       "wmoFileId": root_id, "wmoId": model_id, **group_evidence, "modelLocal": True,
                       "placedModelFloor": number, "nativeElevation": elevation, "nativeSurfacePixels": expected_pixels,
                       "sourceReference": source_url, "floorReference": floor_reference, "referenceMapPosition": coordinates,
                       "sha256": expected_sha,
                       "materialSources": [{"fileDataId": file_id, "sha256": textures[str(file_id)],
                                            "url": f"https://wago.tools/api/casc/{file_id}?version={BUILD}"}
                                           for file_id in sorted(materials)]}
            yield f"placement-{placement_id}-floor-{number}.jpg", image, receipt


def smooth_map_interiors(tables, read, source=None):
    rows = None
    if source is not None:
        data = source.read_bytes()
        if digest(data) != SMOOTH_MAP_PLACES_HASH:
            raise ValueError("Unexpected Smooth Map interior inventory")
        rows = data.decode("utf-8-sig").splitlines()
    for line, published_name, area, tiles, groups, target, reference, expected_sha in SMOOTH_MAP_INTERIORS:
        placement_id, model_id = target[6], target[8]
        if rows is not None and (f'id = "{placement_id}"' not in rows[line - 1] or
                                 f'name = "{published_name}"' not in rows[line - 1]):
            raise ValueError(f"Unexpected Smooth Map placement {placement_id}")
        # Mountain Den has native model names but uses the parent terrain area.
        use_subarea = area != 1
        partial_groups = SMOOTH_MAP_PARTIAL_GROUPS.get(placement_id, ())
        local_anchor = SMOOTH_MAP_MODEL_LOCAL_ANCHORS.get(placement_id)
        picture, receipt = outdoor_approach(tables, target, read, reviewed_tiles=set(tiles),
                                             expected_area_id=area if use_subarea else None,
                                             verify_terrain_area=use_subarea,
                                             register_legacy_tiles=bool(partial_groups),
                                             minimum_coverage=.94 if partial_groups else .95,
                                             model_local=local_anchor is not None)
        if not use_subarea:
            placement = receipt["nativePlacement"]
            chunk = tuple(floor(placement[i] * 16 / (1600 / 3)) for i in (2, 4))
            terrain_adt, actual_area = terrain_area_at(target[3], *chunk, read)
            if actual_area != area:
                raise ValueError(f"Unexpected terrain at placement {placement_id}")
            receipt.update(anchorTerrainAdtId=terrain_adt, anchorTerrainChunk=chunk)
        rendered_groups = receipt["groups"]
        if (receipt["areaId"] != area or receipt["fragment"] != bool(partial_groups) or
                tuple(group["groupId"] for group in rendered_groups if "tile" in group) != partial_groups or
                any(group.get("tile") != "verified partial original texture" for group in rendered_groups if "tile" in group) or
                tuple(group["groupId"] for group in rendered_groups) != groups or receipt["sha256"] != expected_sha):
            raise ValueError(f"Unexpected original floor artwork for placement {placement_id}")
        if model_id in (501, 693, 1041, 1182, 2938) and not any(
                (r["WMOID"], r["NameSetID"], r["AreaName_lang"]) == (str(model_id), str(receipt["nameSet"]), published_name)
                for r in tables["WMOAreaTable"]):
            raise ValueError(f"Unexpected native interior name for placement {placement_id}")
        if local_anchor is not None:
            coordinates, expected_group = local_anchor
            placement = receipt["nativePlacement"]
            assignment, = (r for r in tables["UiMapAssignment"] if int(r["ID"]) == receipt["parentAssignmentId"])
            model_groups_found, *_ = model_groups(chunks(read(placement[0])), tables, model_id,
                                                   {expected_group}, read, interior_only=True)
            room, = (mesh for group_id, _, mesh, _ in model_groups_found if group_id == expected_group)
            if not model_contains_point(room, placement, *native_map_point(assignment, coordinates)):
                raise ValueError(f"Published map location misses the model for placement {placement_id}")
            receipt.update(referenceMapPosition=coordinates, nativeModelGroupId=expected_group)
        yield f"placement-{placement_id}.jpg", picture, receipt | {
            "sourceReference": SMOOTH_MAP_ASSETS, "sourceEntry": "SmoothMapAssets/Places.lua",
            "sourceEntrySha256": SMOOTH_MAP_PLACES_HASH, "sourceLine": line, "sourceTileIds": sorted(tiles),
            "locationReference": reference,
        }


def dalaran_interiors(tables, read, addon):
    source = addon.read_bytes()
    if digest(source) != BETTERMAPS_DALARAN_HASH:
        raise ValueError("Unexpected BetterMaps Forever release")
    with zipfile.ZipFile(io.BytesIO(source)) as archive:
        data = archive.read(BETTERMAPS_DALARAN_ENTRY)
    if digest(data) != BETTERMAPS_DALARAN_ENTRY_HASH:
        raise ValueError("Unexpected BetterMaps cave inventory")
    pattern = (r'(?m)^  \{ i = 0, area = 279, name = "Dalaran", en = "Dalaran", '
               r'x = ([\d.]+), y = ([\d.]+), rot = ([\d.]+), [^\n]+\n    tiles = ([^\n]+)')
    (north, west, turn, published_tiles), = re.findall(pattern, data.decode("utf-8-sig"))
    published = {int(tile) for tile in re.findall(r'\bid = (\d+)', published_tiles)}
    north, west, turn = map(float, (north, west, turn))

    parent, area, wdt, obj, cell = 1416, 279, 775971, 777743, (31, 31)
    placement_id, file_id, model_id = 65105198, 7116370, 18950
    model_tiles = {int(row["FileDataID"]) for row in tables["WmoMinimapTexture"] if row["WMOID"] == str(model_id)}
    if len(published) != 95 or not published <= model_tiles:
        raise ValueError("BetterMaps Dalaran tiles do not identify the current Forever city model")

    anchor = 51200 / 3
    for name in DALARAN_INTERIORS:
        target = (None, name, parent, wdt, obj, cell, placement_id, file_id, model_id)
        picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area, verify_terrain_area=True,
                                            named_section=True, minimum_coverage=.93)
        native = receipt["nativePlacement"]
        if (hypot(north - (anchor - native[4]), west - (anchor - native[2])) > .08 or
                abs(turn - radians(native[6] + 180)) > .001 or
                receipt["fragment"] != (name in DALARAN_INTERIOR_FRAGMENTS)):
            raise ValueError(f"Unexpected Forever Dalaran placement or coverage for {name}")

        label = name if name.startswith("Dalaran ") else f"Dalaran · {name}"
        entry = f"placement-{placement_id}-section-{receipt['placementSectionGroupId']}.jpg"
        yield entry, picture, receipt | {"name": label, "sourceReference": BETTERMAPS_DALARAN_REFERENCE,
                                         "sourceArchiveSha256": BETTERMAPS_DALARAN_HASH,
                                         "sourceEntry": BETTERMAPS_DALARAN_ENTRY,
                                         "sourceEntrySha256": BETTERMAPS_DALARAN_ENTRY_HASH,
                                         "sourceEntryBuild": "1.60.1.70338",
                                         "sourcePosition": [north, west, turn]}


CAVEGRINDER_ROOMS = (
    ("cg-wmo-199",
     (None, 'Red Rocks · Cave', 1412, 782779, 785116, (33, 33), 310631, 111137, 714), None),
    ("cg-wmo-76",
     (None, 'Kargath · Cave', 1418, 775971, 778813, (36, 44), 351431, 110512, 720), None),
    ("cg-wmo-14",
     (None, "Tyr's Hand · Cave", 1423, 775971, 779658, (41, 29), 67556218, 111137, 714), None),
    ("cg-wmo-2",
     (None, 'Plaguewood · Tunnel', 1423, 775971, 778908, (37, 25), 463649, 110589, 1081), 2277),
    ("cg-wmo-91",
     (None, "Draco'dar · North cave", 1428, 775971, 778423, (34, 47), 66253, 110497, 605), None),
    ("cg-wmo-93",
     (None, "Draco'dar · South cave", 1428, 775971, 778428, (34, 48), 213961, 110497, 605), None),
    ("cg-wmo-109",
     (None, "Beggar's Haunt · Cave", 1431, 775971, 778443, (34, 51), 91786, 110497, 605), None),
    ("cg-wmo-115",
     (None, 'The Rotting Orchard · Cave', 1431, 775971, 778248, (33, 52), 91296, 110497, 605), None),
    ("cg-wmo-61",
     (None, 'Algaz Station · Cave', 1432, 775971, 778988, (37, 41), 113392, 110497, 605), None),
    ("cg-wmo-67",
     (None, 'The Farstrider Lodge · Cave', 1432, 775971, 779363, (39, 42), 83004, 110497, 605), None),
    ("cg-wmo-73",
     (None, "Ironband's Excavation Site · Cave", 1432, 775971, 779178, (38, 42), 71472, 110497, 605), None),
    ("cg-wmo-51",
     (None, 'Stonewrought Dam · West cave', 1437, 775971, 778978, (37, 39), 126835, 110497, 605), None),
    ("cg-wmo-132",
     (None, 'Ruins of Mathystra · Cave', 1439, 782779, 785481, (35, 17), 574421, 110494, 719), None),
    ("cg-wmo-178",
     (None, 'Stonetalon Peak · West cave', 1442, 782779, 783656, (27, 26), 309846, 110512, 720), None),
    ("cg-wmo-183",
     (None, 'Mirkfallon Lake · Mine', 1442, 782779, 784381, (30, 27), 70612836, 110808, 2594), None),
    ("cg-wmo-184",
     (None, 'Stonetalon Peak · South cave', 1442, 782779, 784136, (29, 28), 345879, 110512, 720), None),
    ("cg-wmo-188",
     (None, 'Mirkfallon Lake · Cave', 1442, 782779, 784141, (29, 29), 205790, 110512, 720), None),
    ("cg-wmo-181",
     (None, 'Ravencrest Monument · Cave', 1447, 782779, 787466, (44, 27), 310678, 110497, 605), None),
    ("cg-wmo-140",
     (None, 'Moonkin Caves · Northeast', 1439, 782779, 784816, (32, 20), 462308, 110497, 605), None),
    ("cg-wmo-141",
     (None, 'Moonkin Caves · Northwest', 1439, 782779, 784581, (31, 20), 462303, 110497, 605), None),
    ("cg-wmo-143",
     (None, 'Moonkin Caves · West', 1439, 782779, 784581, (31, 20), 462319, 110497, 605), None),
    ("cg-wmo-144",
     (None, 'Moonkin Caves · East', 1439, 782779, 784816, (32, 20), 462335, 110497, 605), None),
    ("cg-wmo-145",
     (None, 'Moonkin Caves · Centre', 1439, 782779, 784581, (31, 20), 462339, 110497, 605), None),
    ("cg-wmo-146",
     (None, 'Moonkin Caves · Southwest', 1439, 782779, 784581, (31, 20), 462367, 110497, 605), None),
    ("cg-wmo-147",
     (None, 'Moonkin Caves · Southeast', 1439, 782779, 784581, (31, 20), 462414, 110497, 605), None),
)


CAVEGRINDER_REFERENCE = "https://www.curseforge.com/wow/addons/cavegrinder/files/10589287"
CAVEGRINDER_HASH = "97e156f12c5f6607b3f0a354da3825033fcd29da2d96f62b90b9404ed3cea4e7"
CAVEGRINDER_ENTRANCES = "Cavegrinder/Entrances.lua"
CAVEGRINDER_ENTRANCE_PATTERN = re.compile(
    r'^    \["([^"]+)"\] = \{map=(\d+), x=([-\d.]+), y=([-\d.]+)\},', re.MULTILINE)


def cavegrinder_entrance(root, position):
    vertices = list(struct.iter_unpack("<3f", root["MOPV"][0]))
    portals = list(struct.iter_unpack("<2H4f", root["MOPT"][0]))
    relations = list(struct.iter_unpack("<4h", root["MOPR"][0]))
    _, group_info, _ = base_group_layout(root)
    flags = [struct.unpack_from("<I", group_info, offset)[0] for offset in range(0, len(group_info), 32)]
    matches = []
    for portal, (first, count, *_) in enumerate(portals):
        adjacent = {group for index, group, _, _ in relations if index == portal}
        if count < 3 or {bool(flags[group] & INTERIOR_GROUP) for group in adjacent} != {False, True}:
            continue
        points = vertices[first:first + count]
        x, y = (sum(point[axis] for point in points) / count for axis in (0, 1))
        distance = hypot(position[0] - x, position[1] - y)
        if distance <= .25:
            matches.append((portal, distance))
    match, = matches
    return match


def cavegrinder_rooms(tables, read, addon):
    if digest(addon.read_bytes()) != CAVEGRINDER_HASH:
        raise ValueError("Unexpected Cavegrinder release")
    with zipfile.ZipFile(addon) as archive:
        entrance_file = archive.read(CAVEGRINDER_ENTRANCES)
    entrances = {key: (int(parent), float(x), float(y))
                 for key, parent, x, y in CAVEGRINDER_ENTRANCE_PATTERN.findall(entrance_file.decode("utf-8-sig"))}
    for key, target, named_area in CAVEGRINDER_ROOMS:
        _, name, parent, wdt, adt, cell, placement_id, file_id, model_id = target
        source_parent, x, y = entrances[key]
        if source_parent != parent:
            raise ValueError(f"Unexpected Cavegrinder zone for {name}")
        world, = (row for row in tables["Map"] if row["WdtFileDataID"] == str(wdt) and row["InstanceType"] == "0")
        assignment, = (row for row in tables["UiMapAssignment"] if row["UiMapID"] == str(parent)
                       and row["MapID"] == world["ID"] and row["OrderIndex"] == "0")
        placement = placed_world_model(world, wdt, adt, cell, placement_id, file_id, read)
        root = chunks(read(file_id))
        position = model_local_point(placement, *native_map_point(assignment, (x / 100, y / 100)))
        portal, distance = cavegrinder_entrance(root, position)
        tiles = {tile for _, tile_ids, inside in floor_tile_groups(root, tables, model_id, read)
                 if inside for tile in tile_ids}
        picture, receipt = outdoor_approach(tables, target, read, expected_area_id=named_area,
                                            minimum_coverage=.93, reviewed_tiles=tiles,
                                            model_local=max(abs(placement[5]), abs(placement[7])) > 1)
        if receipt["fragment"]:
            raise ValueError(f"Incomplete cave coverage for {name}")
        yield f"placement-{placement_id}.jpg", picture, receipt | {
            "sourceReference": CAVEGRINDER_REFERENCE, "sourceArchiveSha256": CAVEGRINDER_HASH,
            "sourceEntry": CAVEGRINDER_ENTRANCES, "sourceEntrySha256": digest(entrance_file),
            "sourceEntryBuild": "1.60.1.71542", "sourceEntranceKey": key, "sourceEntrance": [x, y],
            "nativePortalIndex": portal, "nativePortalDistance": round(distance, 6),
        }


def warsong_entrances(tables, read, _):
    reference = "https://www.icy-veins.com/wow-forever/warsong-gulch-pvp-reputations"
    entrances = (
        ("Mor'shan Base Camp · Warsong Gulch entrance", 1413, 785546, (35, 30), 593278, 116264, 4294,
         1599, (.467, .085), {218465, 218466, 218467, 218468}, .93, False,
         "https://visit-azeroth.com/en/atlas/kalimdor/the-barrens/mor-shan-rampart/"),
        ("Silverwing Grove · Warsong Gulch entrance", 1440, 785541, (35, 29), 592624, 116261, 4277,
         3319, (.615, .839), {218464}, .88, True, reference),
    )
    for name, parent, adt, cell, placement, wmo, model, area, point, tiles, coverage, model_local, point_source in entrances:
        target = (None, name, parent, 782779, adt, cell, placement, wmo, model)
        picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area, verify_terrain_area=True,
                                            reviewed_tiles=tiles, minimum_coverage=coverage, model_local=model_local)
        assignment, = (row for row in tables["UiMapAssignment"]
                       if row["UiMapID"] == str(parent) and row["OrderIndex"] == "0")
        local = model_local_point(receipt["nativePlacement"], *native_map_point(assignment, point))
        root = chunks(read(wmo))
        vertices = tuple(struct.iter_unpack("<3f", root["MOPV"][0]))
        portals = struct.iter_unpack("<2H4f", root["MOPT"][0])
        distance = min(hypot(*(local[i] - sum(v[i] for v in vertices[start:start + size]) / size for i in (0, 1)))
                       for start, size, *_ in portals if size)
        if distance > 30 or receipt["fragment"]:
            raise ValueError(f"{name} no longer matches the reviewed Forever entrance artwork")
        yield f"placement-{placement}.jpg", picture, receipt | {
            "sourceReference": reference, "referenceMapPosition": point, "referenceMapPositionSource": point_source,
            "nativePortalDistance": round(distance, 6), "sourceTileIds": sorted(tiles),
        }


def vile_reef_tablet_artwork(tables, read):
    parent, area, wdt = 1434, 104, 775971
    bounds = (487, 874, 496, 880)
    source = "https://wowforever.gg/en/atlas/knowledge/quests/the-vile-reef-q629/"
    world, = (row for row in tables["Map"] if row["ID"] == "0" and row["InstanceType"] == "0")
    assignment, = (row for row in tables["UiMapAssignment"]
                   if row["UiMapID"] == str(parent) and row["MapID"] == world["ID"] and row["OrderIndex"] == "0")
    named_area, = (row for row in tables["AreaTable"] if row["ID"] == str(area)
                   and row["ContinentID"] == world["ID"] and row["ParentAreaID"] == assignment["AreaID"])
    placements = (
        placed_world_model(world, wdt, 777658, (30, 54), 463326, 107961, read),
        placed_world_model(world, wdt, 777658, (30, 54), 242284, 108173, read),
    )
    coordinates = (.2477, .2288), (.2482, .2303)
    yards_per_chunk = (1600 / 3) / 16
    left, top, right, bottom = bounds
    for point in coordinates:
        x, y = native_map_point(assignment, point)
        cx, cy = x / yards_per_chunk, y / yards_per_chunk
        if not (left <= cx < right and top <= cy < bottom and
                terrain_area_at(wdt, floor(cx), floor(cy), read) == (777657, area) and
                any(placement[3] < 0 and hypot(x - placement[2], y - placement[4]) <= 35 for placement in placements)):
            raise ValueError("The published Vile Reef tablet locations no longer match the reviewed submerged ruins")
    canvas, tiles, cells = terrain_window(wdt, bounds, read)
    if [tile["fileId"] for tile in tiles] != [204419]:
        raise ValueError("Unexpected Forever minimap tile for The Vile Reef")
    gamma = .5
    picture = terrain_jpeg(lift_terrain_shadows(canvas, gamma))
    return f"terrain-{area}.jpg", picture, {
        "areaId": area, "parentMapId": parent, "name": f"{named_area['AreaName_lang']} · Tablet ruins",
        "sha256": digest(picture), "mapId": int(world["ID"]), "wdtFileId": wdt,
        "parentAssignmentId": int(assignment["ID"]), "terrainMinimap": True,
        "boundsInChunks": bounds, "areaChunks": sum(value == area and left <= x < right and top <= y < bottom
                                                   for x, y, value in cells),
        "tiles": tiles, "sourceReference": source, "referenceMapPositions": coordinates,
        "nativeObjectSourceId": 777658, "nativeRuinsPlacementIds": [placement[1] for placement in placements],
        "toneGamma": gamma,
    }


def drowned_reef_artwork(tables, read):
    target = (328, 1417, (544, 567, 574, 587), 211)
    assignment, = (row for row in tables["UiMapAssignment"]
                   if row["UiMapID"] == "1417" and row["MapID"] == "0" and row["OrderIndex"] == "0")
    references = (.205, .856), (.230, .844)
    for point in references:
        x, y = native_map_point(assignment, point)
        if terrain_area_at(775971, floor(x / (100 / 3)), floor(y / (100 / 3)), read) != (778577, 328):
            raise ValueError("The published Drowned Reef wreck locations no longer match their Forever terrain")
    picture, receipt = terrain_detail(tables, target, read, shadow_gamma=.6)
    return "terrain-328.jpg", picture, receipt | {
        "sourceReference": "https://visit-azeroth.com/en/atlas/eastern-kingdoms/arathi-highlands/the-drowned-reef/",
        "referenceMapPositions": references,
    }


def regional_terrain_artwork(tables, read, details):
    yield from named_terrain_artwork(tables, read, details)
    yield vile_reef_tablet_artwork(tables, read)
    yield drowned_reef_artwork(tables, read)


TIGHT_REGION_TERRAIN_CROPS = {(996, 1433), (2420, 1428)}


def named_terrain_artwork(tables, read, details):
    for source, name, target in details:
        expected_outside_parent = LANDMARK_CHUNKS_OUTSIDE_PARENT.get(target[:2], 0)
        picture, receipt = terrain_detail(tables, target, read, expected_outside_parent=expected_outside_parent,
                                          fit_native_crop=target[:2] in TIGHT_REGION_TERRAIN_CROPS)
        yield f"terrain-{receipt['areaId']}.jpg", picture, receipt | {"name": name, "sourceReference": source}


def update_placed_artwork(library, game, tables_folder, destination, source, prepare, anchor_name=None,
                          *, per_view_sources=False, allow_new=False):
    tables = read_tables(tables_folder)
    storage = MapArchiveStorage(library, game, "wowf", "_forever_", BUILD)
    hashes = {}

    def read(file_id):
        data = storage.read(file_id)
        hashes[file_id] = digest(data)
        return data

    views = []
    try:
        for entry, picture, receipt in prepare(tables, read, source):
            if per_view_sources:
                receipt = receipt | {"sourceFiles": dict(hashes)}
                hashes.clear()
            views.append((entry, picture, receipt))
    finally:
        storage.close()
    pictures = {entry: picture for entry, picture, _ in views}

    def key(chart):
        if chart.get("terrainMinimap"):
            return ("terrain", chart["areaId"], chart["parentMapId"])
        return chart.get("placementId"), chart.get("placedModelFloor"), chart.get("placementSectionGroupId")

    keys = {key(chart) for _, _, chart in views}
    output = io.BytesIO()
    existing = zipfile.ZipFile(destination) if destination.exists() or not allow_new else nullcontext()
    with existing as previous, zipfile.ZipFile(output, "w") as archive:
        manifest = (json.loads(previous.read("manifest.json")) if previous else
                    {"clientKey": CLIENT, "build": BUILD, "charts": []})
        if (manifest["clientKey"], manifest["build"]) != (CLIENT, BUILD):
            raise ValueError("Expected the verified Forever approach archive")
        charts = manifest["charts"]
        entries = [entry for entry in previous.infolist() if entry.filename != "manifest.json"] if previous else []

        first_chart = next((i for i, chart in enumerate(charts) if key(chart) in keys), len(charts))
        first_entry = next((i for i, entry in enumerate(entries) if entry.filename in pictures), len(entries))
        charts = [chart for chart in charts if key(chart) not in keys]
        entries = [entry for entry in entries if entry.filename not in pictures]
        if anchor_name is not None:
            placement = views[0][2]["placementId"]
            base = f"placement-{placement}.jpg"
            anchor_chart, = (i for i, chart in enumerate(charts)
                             if chart.get("placementId") == placement and chart["name"] == anchor_name)
            anchor_entry, = (i for i, entry in enumerate(entries) if entry.filename == base)
            first_chart, first_entry = anchor_chart + 1, anchor_entry + 1
        charts[first_chart:first_chart] = [
            chart if per_view_sources else chart | {"sourceFiles": hashes} for _, _, chart in views
        ]
        manifest["charts"] = charts
        entries[first_entry:first_entry] = [zipfile.ZipInfo(name) for name in pictures]
        for entry in entries:
            picture = pictures.get(entry.filename)
            archive.writestr(entry, previous.read(entry) if picture is None else picture)
        archive.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")),
                         zipfile.ZIP_DEFLATED)
    destination.write_bytes(output.getvalue())
    print(f"Prepared {len(views)} verified Forever artwork views.")


def thendal_tree_floors(tables, read, addon):
    source_url = "https://www.curseforge.com/wow/addons/maputils/files/10708285"
    archive_hash = "feabd9e887ffa4bc38d19cbc778aa9953687fe40d095dc46b29406cd4e6dce12"
    entry = "MapUtils/data/forever/minimapbuildings.lua"
    entry_hash = "3d0306f058696b66951213e49488df68ef197a5180d02cc4d57455ab45d2ffa1"
    payload = addon.read_bytes()
    if digest(payload) != archive_hash:
        raise ValueError("Unexpected MapUtils Forever release")
    with zipfile.ZipFile(io.BytesIO(payload)) as archive:
        data = archive.read(entry)
    if digest(data) != entry_hash:
        raise ValueError("Unexpected MapUtils building inventory")
    world, = re.findall(r'AddMinimapBuildings\("forever", 2991, "([^"]+)"\)', data.decode())
    published, = (row for row in world.split(";") if row.startswith("20691:4093.8:1915.3:"))
    model, source_x, source_y, yaw, *_ = published.split(":")
    assignment, = (row for row in tables["UiMapAssignment"] if row["ID"] == "69208")
    ground = {
        "questReference": "https://azeroth.wiki/forever/quests/a-student-of-nature",
        "positionReference": "https://www.x1x.tw/wow/en/quest/92485/",
        "questId": 92485, "questNpcId": 251373}
    upper = {
        "objectReference": "https://azeroth.wiki/forever/map/zephras-isle/ancient-heirloom",
        "floorReference": "https://warcraft-secrets.com/guides/eluvitor-the-dawn-waker",
        "objectId": 676051}
    floors = (("Ground floor", 82243, 7726516, 8113187, (.4166, .2333), ground),
              ("Upper floor", 82244, 7726519, 8113195, (.417, .234), upper))
    for label, group, file, tile, coordinates, evidence in floors:
        target = (None, f"Thendal Village · Greatfather tree · {label}", 2521, 7198644, 7199905, (28, 24),
                  65890274, 7704157, 20691)
        picture, receipt = outdoor_approach(tables, target, read, expected_area_id=16635,
                                             verify_terrain_area=True, reviewed_tiles={tile}, minimum_coverage=.95)
        placement = receipt["nativePlacement"]
        if (receipt["parentAssignmentId"], receipt["mapId"], receipt["anchorTerrainAdtId"], receipt["fragment"]) != (
                69208, 2991, 7199904, False) or (model, round(51200 / 3 - placement[4], 1),
                round(51200 / 3 - placement[2], 1), round(placement[6], 1)) != (
                str(target[8]), float(source_x), float(source_y), float(yaw)):
            raise ValueError("Unexpected Thendal greatfather tree placement")
        room, = chunks(read(file))["MOGP"]
        if ([row["groupId"] for row in receipt["groups"]] != [group] or
                struct.unpack_from("<I", room, 56) != (group,) or
                not model_contains_point(room, placement, *native_map_point(assignment, coordinates))):
            raise ValueError(f"Reference position is outside the verified Thendal tree {label}")
        yield f"placement-65890274-section-{group}.jpg", picture, receipt | evidence | {
            "placementSectionGroupId": group, "referenceMapPosition": coordinates, "sourceReference": source_url,
            "sourceArchiveSha256": archive_hash, "sourceEntry": entry, "sourceEntrySha256": entry_hash,
            "sourcePlacement": published, "sourceTileIds": [tile]}


def zephras_inn_floors(tables, read, material):
    parent, world_id, wdt = 2521, 2991, 7198644
    model_id, root_id, group_id, group_file = 20690, 7704155, 82241, 7726627
    assignment, = (row for row in tables["UiMapAssignment"] if row["ID"] == "69208" and
                   int(row["UiMapID"]) == parent and int(row["MapID"]) == world_id)
    world, = (row for row in tables["Map"] if int(row["ID"]) == world_id)
    texture_file = 128616
    texture_hash = "00c95ff3c2ade1154ed0ae064cac3e7734d3f1c2080a463cef70d480d90bc235"
    content = material.read_bytes()
    if digest(content) != texture_hash:
        raise ValueError("Unverified Forever inn texture")

    def read_texture(file_id):
        return content if file_id == texture_file else read(file_id)

    sites = (
        ("Valanaar · Inn", 16638, 7200050, (30, 27), 65746009, (.622, .727), 255940,
         "https://everlookdb.com/npc/255940/donaal-downbreeze",
         "https://warcraft.wiki.gg/wiki/The_Rebellion_In_Eldre%27Thalas%2C_Part_3"),
        ("Shen'dar Village · Calmbreeze Inn", 16624, 7199950, (28, 25), 65861710, (.431, .433), 254089,
         "https://foreverdb.net/npc/254089-coriella-calmbreeze",
         "https://warcraft.wiki.gg/wiki/Calmbreeze_Inn"),
    )
    floors = ((1, "Ground floor", (-.1, 11.5), 85723), (2, "Upper floor", (11.5, 18.5), 50965))
    for name, area, adt, cell, placement_id, coordinates, npc, position_url, upper_url in sites:
        for number, label, elevation, expected_pixels in floors:
            placement = placed_world_model(world, wdt, adt, cell, placement_id, root_id, read)
            x, y = native_map_point(assignment, coordinates)
            tile_yards = 1600 / 3
            anchor_adt, anchor_area = terrain_area_at(wdt, floor(x * 16 / tile_yards), floor(y * 16 / tile_yards), read)
            if anchor_area != area:
                raise ValueError(f"Unexpected terrain area for {name}")
            root = chunks(read(root_id))
            group_files, _, _ = base_group_layout(root)
            group, = chunks(read(group_file))["MOGP"]
            if group_files != struct.pack("<I", group_file) or struct.unpack_from("<I", group, 56) != (group_id,):
                raise ValueError(f"Unexpected native floor model for {name}")
            west, south, _, east, north, _ = struct.unpack_from("<6f", group, 12)
            size = (ceil(8 * (east - west)) + 2, ceil(8 * (north - south)) + 2)

            def project(local_x, local_y):
                return 1 + 8 * (local_x - west), 1 + 8 * (north - local_y)

            canvas, materials = render_opaque_model_floor(root, [group], project, size, read_texture, elevation=elevation)
            alpha = canvas.getchannel("A")
            pixels = alpha.histogram()[255]
            if pixels != expected_pixels:
                raise ValueError(f"Unexpected original floor surface for {name} {label}")
            if number == 1:
                px, py = map(round, project(*model_local_point(placement, x, y)))
                if not (0 <= px < size[0] and 0 <= py < size[1] and alpha.getpixel((px, py)) == 255):
                    raise ValueError(f"Published innkeeper is outside the verified floor of {name}")

            picture = INSTANCE_ART["encode_diagram"](canvas)
            evidence = {"sourceReference": position_url, "referenceMapPosition": coordinates, "referenceNpcId": npc}
            if number == 2:
                evidence = {"sourceReference": upper_url, "placementReference": position_url,
                            "placementReferenceMapPosition": coordinates, "placementReferenceNpcId": npc}
            receipt = {"name": f"{name} · {label}", "parentMapId": parent, "parentAssignmentId": 69208, "areaId": area,
                       "mapId": world_id, "wdtFileId": wdt, "objectSourceId": adt, "objectTile": cell,
                       "anchorTerrainAdtId": anchor_adt, "placementId": placement_id, "nativePlacement": placement,
                       "wmoFileId": root_id, "wmoId": model_id, "nativeModelGroupId": group_id, "modelLocal": True,
                       "placedModelFloor": number, "nativeElevation": elevation, "nativeSurfacePixels": pixels,
                       "materialFileIds": sorted(materials), "sha256": digest(picture)} | evidence
            if texture_file in materials:
                receipt["materialSource"] = {"url": f"https://wago.tools/api/casc/{texture_file}?version={BUILD}",
                                             "fileDataId": texture_file, "sha256": texture_hash,
                                             "clientContentKey": "bd4cea98ef08adea2ed275b290d60065"}
            yield f"placement-{placement_id}-floor-{number}.jpg", picture, receipt


def barrow_deeps_entrance_location(tables, receipt, read, coordinates, expected_anchor):
    # Verify the published waypoint against the exact placed model and the zone's terrain.
    assignment, = (row for row in tables["UiMapAssignment"] if int(row["ID"]) == receipt["parentAssignmentId"])
    x, y = native_map_point(assignment, coordinates)
    tile_yards = 1600 / 3
    terrain_adt, area = terrain_area_at(receipt["wdtFileId"], floor(x * 16 / tile_yards), floor(y * 16 / tile_yards), read)
    placement = receipt["nativePlacement"]
    if ((receipt["parentAssignmentId"], area, terrain_adt) != expected_anchor or
            not (placement[8] <= x <= placement[11] and placement[10] <= y <= placement[13])):
        raise ValueError(f"Unexpected Barrow Deeps entrance on map {receipt['parentMapId']}")
    return {"name": "The Barrow Deeps entrance",
            "entranceReference": "https://wowcampfire.com/articles/barrow-deeps-hyjal-summit-onyxias-lair-entrance-waypoints",
            "entranceMapPosition": coordinates, "anchorAreaId": area, "anchorTerrainAdtId": terrain_adt}


def hyjal_barrow_deeps_entrance(tables, poses, read):
    target = ("corruptbarrowdens", "The Barrow Deeps entrance", 2482, 782779, 786166, (38, 22), 68223216, 110429, 1289)
    tiles = set(range(214350, 214382))
    picture, receipt = outdoor_approach(tables, target, read, reviewed_tiles=tiles, openmap_rows=poses,
                                         supplemental_groups=(4558,))
    if set(receipt["sourceTileIds"]) != tiles - {214376} or receipt["groupCoverage"] < .98 or receipt["fragment"]:
        raise ValueError("Unexpected Barrow Deeps entrance artwork on Mount Hyjal")
    location = barrow_deeps_entrance_location(tables, receipt, read, (.701, .620), (69032, 616, 786165))
    return "placement-68223216.jpg", picture, receipt | location | {
        "sourceReference": ADDON_REFERENCE, "supplementalTileId": 214376}


def restore_winterspring_barrow_deeps(tables, receipt, read, material):
    # The source tiles predate the two passages added to this entrance model.
    root = chunks(read(receipt["wmoFileId"]))
    passages = {87667: 8547028, 87668: 8547029}
    groups = {group_id: chunks(read(file_id))["MOGP"][0] for group_id, file_id in passages.items()}
    if any(struct.unpack_from("<I", group, 56) != (group_id,) for group_id, group in groups.items()):
        raise ValueError("Unexpected Winterspring entrance passage IDs")
    material_hash = "14e1eb97ac2245e7a71a5f409391077de5fd3734e92da81a56c664e18dc24f69"
    content = material.read_bytes()
    if digest(content) != material_hash:
        raise ValueError("Unverified Forever texture for the Winterspring entrance")

    def read_texture(file_id):
        return content if file_id == 127031 else read(file_id)

    coverage = {}

    def complete(original, model, left, top):
        def project(x, y):
            return 2 * (x - left), 2 * (top - y)

        restored, materials = render_opaque_model_floor(root, groups.values(), project, original.size, read_texture)
        if materials != {127031, 6182153, 6182154, 6182155, 6182156}:
            raise ValueError("Unexpected Winterspring entrance texture inventory")
        clip = Image.new("1", original.size)
        opacity = INSTANCE_ART["opacity"](restored)
        for group_id, group in groups.items():
            footprint = INSTANCE_ART["silhouette"](group, original.size, left, top)
            painted = ImageChops.logical_and(footprint, opacity).histogram()[255]
            ratio = painted / max(1, footprint.histogram()[255])
            if ratio < .85:
                raise ValueError(f"Incomplete Forever material artwork in Winterspring passage {group_id}")
            coverage[group_id] = round(ratio, 3)
            clip = ImageChops.logical_or(clip, footprint)
        restored.putalpha(ImageChops.multiply(restored.getchannel("A"), clip.convert("L")))
        return Image.alpha_composite(restored, original)

    expected = {group["groupId"] for group in receipt["groups"]} | set(receipt["exteriorGroupsOmitted"])
    restored_picture, restored_receipt = dungeon_model_receipt(
        tables, root, receipt["wmoFileId"], receipt["wmoId"], receipt["nameSet"], expected, read,
        receipt["nativePlacement"][6], interior_only=True, minimum_coverage=.98, complete_artwork=complete)
    restored_receipt["groups"] = [
        {"groupId": group["groupId"], "materialFootprintCoverage": coverage[group["groupId"]]}
        if group["groupId"] in coverage else group for group in restored_receipt["groups"]]
    return restored_picture, receipt | restored_receipt | {
        "fragment": any("tile" in group for group in restored_receipt["groups"]),
        "materialSource": {"url": f"https://wago.tools/api/casc/127031?version={BUILD}", "sha256": material_hash,
                           "fileDataId": 127031, "clientContentKey": "cb6445850687d79a2b7c355d7f8fdce4"}}


def northshire_abbey(tables, read):
    # The original abbey model is also used elsewhere. These groups belong to the revised Elwynn building.
    expected_rooms = {81403: "Main Hall", 81406: "Library Wing", 81408: "Hall of Arms"}
    native_rooms = {int(row["WMOGroupID"]): row["AreaName_lang"] for row in tables["WMOAreaTable"]
                    if row["WMOID"] == "20425" and row["NameSetID"] == "0"
                    and int(row["WMOGroupID"]) in expected_rooms}
    if native_rooms != expected_rooms:
        raise ValueError("Unexpected Northshire Abbey room identities")
    for label, tiles, offsets, section in (
        ("Main hall and wings", {8111162, 8111166, 8111168, 8111172, 8111174, 8111176, 8111178, 8111182},
         {81410: (0, -1)}, None),
        ("Tower rooms", {8111164, 8111170, 8111180}, {81404: (0, -1)}, 81413),
    ):
        target = (None, f"Northshire Abbey · {label}", 1429, 775971, 778028, (32, 48), 10286, 7556033, 20425)
        picture, receipt = outdoor_approach(tables, target, read, expected_area_id=9, verify_terrain_area=True,
                                             reviewed_tiles=tiles, tile_offsets=offsets, minimum_coverage=.93,
                                             partial_tile_groups=(section,) if section else ())
        if receipt["fragment"] != (section is not None):
            raise ValueError(f"Unexpected Northshire Abbey coverage for {label}")
        entry = "placement-10286.jpg"
        if section:
            entry = f"placement-10286-section-{section}.jpg"
            receipt["placementSectionGroupId"] = section
        yield entry, picture, receipt | {"sourceReference": NORTHSHIRE_ABBEY_REFERENCE,
                                         "namedGroups": native_rooms, "sourceTileIds": sorted(tiles),
                                         "tileOffsets": offsets}


def settlement_interiors(tables, read, settlements=SETTLEMENT_INTERIORS):
    for target, area_id, group_id, room, tiles, offsets, partial_groups, section, source in settlements:
        picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id, verify_terrain_area=True,
                                             reviewed_tiles=tiles, tile_offsets=offsets, minimum_coverage=.93,
                                             partial_tile_groups=partial_groups)
        name_record, = (row for row in tables["WMOAreaTable"] if row["WMOID"] == str(receipt["wmoId"])
                        and row["NameSetID"] == str(receipt["nameSet"]) and row["WMOGroupID"] == str(group_id)
                        and row["AreaName_lang"] == room)
        if not room and (not any(row["ID"] == str(area_id) and
                                 row["AreaName_lang"] == receipt["name"].partition(" · ")[0]
                                 for row in tables["AreaTable"]) or
                         not any(group["groupId"] == group_id for group in receipt["groups"])):
            raise ValueError(f"Unexpected settlement area or room for {receipt['name']}")
        if receipt["fragment"] != bool(partial_groups):
            raise ValueError(f"Unexpected settlement coverage for {receipt['name']}")
        placement = receipt["placementId"]
        entry = f"placement-{placement}.jpg"
        if section:
            entry = f"placement-{placement}-section-{section}.jpg"
            receipt["placementSectionGroupId"] = section
        room_record_key = "nativeRoomNameRecordId" if room else "nativeRoomRecordId"
        yield entry, picture, receipt | {"sourceReference": source, room_record_key: int(name_record["ID"]),
                                         "sourceTileIds": sorted(tiles), "tileOffsets": offsets}


def update_farholde_materials(library, game, tables_folder, destination, source):
    placement, model_id, root_id = 67711142, 20805, 7578997
    entry_name = f"placement-{placement}.jpg"
    original_sha = "39ee9597feb136ddcb1d46bc675c070637c36045064b4e026ce1de73c9d1539e"
    restored_sha = "81171a98fc8b87ec11dd0ef2a2503bbb4a7e88512d298f82ea74934e4e70b761"
    material_hashes = json.loads(Path(__file__).with_name("ForeverFarholdeMaterials.json").read_bytes())
    output = io.BytesIO()
    with zipfile.ZipFile(destination) as previous, zipfile.ZipFile(output, "w") as archive:
        manifest = json.loads(previous.read("manifest.json"))
        if (manifest["clientKey"], manifest["build"]) != (CLIENT, BUILD):
            raise ValueError("Expected the exact Forever approach archive")
        chart, = (c for c in manifest["charts"] if c.get("placementId") == placement
                  and c["parentMapId"] == 2548 and c.get("wmoId") == model_id and c.get("wmoFileId") == root_id)
        if chart["sha256"] not in (original_sha, restored_sha) or digest(previous.read(entry_name)) != chart["sha256"]:
            raise ValueError("Expected the verified Farholde Keep interior")

        storage = MapArchiveStorage(library, game, "wowf", "_forever_", BUILD)

        def read(file_id):
            data = storage.read(file_id)
            if digest(data) != chart["sourceFiles"].get(str(file_id)):
                raise ValueError(f"Unverified Farholde Keep source {file_id}")
            return data

        def read_texture(file_id):
            data = (source / f"{file_id}.bin").read_bytes()
            if digest(data) != material_hashes.get(str(file_id)):
                raise ValueError(f"Unverified Farholde Keep texture {file_id}")
            return data

        try:
            tables = read_tables(tables_folder)
            root = chunks(read(root_id))
            groups = {group["groupId"] for group in chart["groups"]}
            rooms, _, _, _ = model_groups(root, tables, model_id, groups, read, interior_only=True)

            def complete(original, footprint, left, top):
                def project(x, y):
                    return 2 * (x - left), 2 * (top - y)

                native, textures = render_opaque_model_floor(root, [raw for _, _, raw, _ in rooms],
                                                              project, original.size, read_texture)
                native.putalpha(ImageChops.multiply(native.getchannel("A"), footprint.convert("L")))
                restored = Image.alpha_composite(native, original)
                counts = [ImageChops.logical_and(footprint, INSTANCE_ART["opacity"](image)).histogram()[255]
                          for image in (original, restored)]
                if (counts != [10115, 10257] or footprint.histogram()[255] != 10667 or
                        set(map(str, textures)) != material_hashes.keys()):
                    raise ValueError("Unexpected Farholde Keep material coverage")
                return restored

            offsets = {int(group): tuple(offset) for group, offset in chart["tileOffsets"].items()}
            picture, receipt = dungeon_model_receipt(
                tables, root, root_id, model_id, chart["nameSet"], groups, read, chart["nativePlacement"][6],
                interior_only=True, reviewed_tiles=set(chart["sourceTileIds"]), minimum_coverage=.93,
                tile_offsets=offsets, partial_tile_groups=(82809,), complete_artwork=complete)
        finally:
            storage.close()
        if receipt["sha256"] != restored_sha:
            raise ValueError("Farholde Keep image differs from the verified restoration")
        chart.update(receipt)
        # Some areas of the verified footprint still have no texture.
        chart["materialSourceFiles"] = material_hashes
        chart["materialFootprintPixels"] = [10115, 10257, 10667]
        for entry in previous.infolist():
            if entry.filename != "manifest.json":
                archive.writestr(entry, picture if entry.filename == entry_name else previous.read(entry))
        archive.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")),
                         zipfile.ZIP_DEFLATED)
    destination.write_bytes(output.getvalue())
    print("Restored native floor textures in Farholde Keep.")

def intersects_placement(bounds, placement):
    west, south, east, north = bounds
    half = 51200 / 3
    x0, x1, y0, y1 = (half - placement[i] for i in (13, 10, 11, 8))
    return x0 <= east and x1 >= west and y0 <= north and y1 >= south


def placed_openmap_rows(source_rows, source_name, world_id, placement):
    for row in source_rows:
        data, _, label = row.partition("--")
        if label.strip() != source_name:
            continue
        match = re.match(r"^\s*\{\s*([01]),\s*(-?\d+),\s*(-?\d+),\s*(-?\d+),\s*(-?\d+),\s*\{(.*?)\}", data)
        if match is None:
            continue
        world, west, south, east, north = map(int, match.groups()[:5])
        bounds = west, south, east, north
        if world == world_id and intersects_placement(bounds, placement):
            yield bounds, match[6]


def located_openmap_tiles(source_rows, tables, source_name, receipt):
    model_tiles = {int(row["FileDataID"]) for row in tables["WmoMinimapTexture"]
                   if int(row["WMOID"]) == receipt["wmoId"]}
    matches = set()
    for _, payload in placed_openmap_rows(source_rows, source_name, receipt["mapId"], receipt["nativePlacement"]):
        matches.update(map(int, re.findall(r"(?<![.\d])([1-9]\d{5,8})(?![.\d])", payload)))
    sources = matches & model_tiles
    if not sources:
        raise ValueError(f"No OpenMap tiles match the placed model for {receipt['name']}")
    return sorted(sources)


def positioned_openmap_interior(tables, target, root, expected, placement, world, source_rows, supplemental_groups, read):
    source_name, name, _, _, _, _, _, file_id, model_id = target
    layout, = placed_openmap_rows(source_rows, source_name, world, placement)
    picture, receipt = positioned_interior(tables, file_id, model_id, name, root, expected, placement,
                                          layout, supplemental_groups, read)
    return picture, receipt | {"sourceEntrySha256": OPENMAP_MINIMAP_HASH}


def tile_pose_rows(payload):
    fields = iter(part.strip() for part in payload.split(","))
    return zip(fields, fields, fields, fields, fields, fields, fields, strict=True)


def positioned_interior(tables, file_id, model_id, name, root, expected, placement, layout, supplemental_groups, read,
                        *, audit_named_section=False):
    nameset = placement[16]
    actual_model, = struct.unpack_from("<I", root["MOHD"][0], 32)
    groups, inventory, exterior, lod = model_groups(root, tables, model_id, expected, read, interior_only=True)
    if actual_model != model_id or not expected <= inventory or not groups:
        raise ValueError(f"Unexpected native interior groups for {name}")
    (west, south, east, north), payload = layout
    model_tiles = {int(row["FileDataID"]) for row in tables["WmoMinimapTexture"] if int(row["WMOID"]) == model_id}
    rows = list(tile_pose_rows(payload))
    # Read the one reviewed correction as a literal reference to its native file.
    corrected_reference = f'M .. "{OPAQUE_BLOCK_TILE}"'
    rows = [(str(OPAQUE_BLOCK_TILE), *row[1:]) if row[0] == corrected_reference else row for row in rows]
    # Other patched textures and neighbouring models have separate provenance.
    rows = [row for row in rows if row[0].isdigit() and int(row[0]) in model_tiles]
    span = max(east - west, north - south)
    if not rows or len(rows) > 64 or not 0 < min(east - west, north - south):
        raise ValueError(f"Unexpected published picture bounds for {name}")
    # Reserve space for transparent corners of rotated tiles.
    padded_span = span + 256
    pixels_per_yard = min(4, 2046 / padded_span)
    size = round(padded_span * pixels_per_yard)
    canvas = Image.new("RGBA", (size, size))
    half = 51200 / 3
    world_x, world_y = half - placement[4], half - placement[2]
    angle = radians(placement[6] + 180)
    sine, cosine = sin(angle), cos(angle)

    def pixel(x, y):
        return (size / 2 + ((south + north) / 2 - y) * pixels_per_yard,
                size / 2 + ((west + east) / 2 - x) * pixels_per_yard)

    def world_point(x, y):
        return world_x + cosine * x - sine * y, world_y + sine * x + cosine * y

    def draw(tile, x, y, side, turn):
        box_side = max(tile.size)
        image = Image.new("RGBA", (box_side, box_side))
        image.alpha_composite(tile, (0, box_side - tile.height))
        scaled = round(pixels_per_yard * side)
        image = image.resize((scaled, scaled), Image.Resampling.LANCZOS)
        image = image.rotate(turn, resample=Image.Resampling.BICUBIC, expand=True)
        px, py = pixel(x, y)
        left, top = round(px - image.width / 2), round(py - image.height / 2)
        if left < 0 or top < 0 or left + image.width > size or top + image.height > size:
            raise ValueError(f"Published tile exceeds the verified canvas for {name}")
        canvas.alpha_composite(image, (left, top))

    poses = set()
    for file, x, y, side, turn, u, v in rows:
        tile_id = int(file)
        pose = (tile_id, x, y, side, turn)
        if pose in poses:
            raise ValueError(f"Repeated published tile pose {tile_id} for {name}")
        poses.add(pose)
        tile = cave_texture(tile_id, read)
        x, y, side, turn, u, v = map(float, (x, y, side, turn, u, v))
        edge = max(tile.size)
        if (side, u, v) != (edge / 2, edge / tile.width, 1 - edge / tile.height):
            raise ValueError(f"Unexpected published tile frame for {tile_id}")
        draw(tile, x, y, side, degrees(turn))

    for group_id in supplemental_groups:
        _, bounds, _, tile = next(group for group in groups if group[0] == group_id)
        side = max(tile.size) / 2
        x, y = world_point(bounds[0] + side / 2, bounds[1] + side / 2)
        draw(tile, x, y, side, placement[6] - 90)

    actual = INSTANCE_ART["opacity"](canvas)
    def project(x, y):
        return pixel(*world_point(x, y))

    model, rooms = room_coverage(groups, actual, project)
    for group_id, coverage in rooms.items():
        if coverage < .7:
            raise ValueError(f"The tile layout does not cover the expected room {group_id} for {name}")
    common = ImageChops.logical_and(model, actual).histogram()[255]
    coverage = common / model.histogram()[255]
    precision = common / actual.histogram()[255]
    if coverage < .93 or precision < .97:
        raise ValueError(f"The tile layout does not match the placed model for {name}")
    coverage_evidence = {}
    has_partial_room = min(rooms.values()) < .85
    if audit_named_section or has_partial_room:
        visible, visible_rooms = room_coverage(groups, actual, project, rendered_faces_only=True)
        visible_pixels = visible.histogram()[255]
        visible_coverage = ImageChops.logical_and(visible, actual).histogram()[255] / max(1, visible_pixels)
        weakest_room = min(visible_rooms.values())
        if audit_named_section:
            # Named city sections can include unseen collision geometry above the painted rooms.
            coverage_evidence["visibleFootprintReview"] = visible_footprint_review(
                visible_coverage, visible_rooms, expected, exterior)
        if has_partial_room and weakest_room >= .96:
            coverage_evidence.update(coverageBasis="Rendered WMO faces", fullGeometryCoverage=round(coverage, 3))
            coverage = visible_coverage
            rooms = visible_rooms
    observations = [{"groupId": group_id, "footprintCoverage": round(value, 3),
                     **({"tile": "partial room footprint"} if value < .85 else {})}
                    for group_id, value in rooms.items()]
    picture = INSTANCE_ART["encode_diagram"](canvas)
    return picture, {"wmoFileId": file_id, "wmoId": model_id, "nameSet": nameset, "sha256": digest(picture),
                     "groupCoverage": round(coverage, 3), "texturePrecision": round(precision, 3), "groups": observations,
                     "exteriorGroupsOmitted": exterior, "omittedLodLevels": lod,
                     "supplementalGroups": supplemental_groups,
                     "sourceTileIds": sorted({pose[0] for pose in poses}), **coverage_evidence}


def read_cloudemap_data(source):
    raw = source.read_bytes()
    if digest(raw) != CLOUDE_MAP_HASH:
        raise ValueError("Unexpected CloudeMap release")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        return archive.read(CLOUDE_MAP_CAVES)


def cloudemap_inventory(cave_data):
    return cave_data.decode("utf-8").splitlines(), {
        "sourceReference": CLOUDE_MAP, "sourceEntry": CLOUDE_MAP_CAVES, "sourceEntrySha256": digest(cave_data),
    }


def cloudemap_row(rows, line):
    match = re.match(r'^\s*\{\s*([01]),\s*(-?\d+),\s*(-?\d+),\s*(-?\d+),\s*(-?\d+),\s*'
                     r'\{(.*?)\},\s*"(interior|basement)"\s*[,}]', rows[line - 1])
    if match is None:
        raise ValueError(f"Unexpected CloudeMap source row {line}")
    world, west, south, east, north = map(int, match.groups()[:5])
    return world, (west, south, east, north), match[6]


def cloudemap_building_layouts(cave_data):
    rows, entry = cloudemap_inventory(cave_data)
    return {placement: (*cloudemap_row(rows, line), entry, line)
            for placement, line in CLOUDE_BUILDING_ROWS.items()}


def cloudemap_city_sections(cave_data):
    rows, entry = cloudemap_inventory(cave_data)
    return {key: (bounds, {line: cloudemap_row(rows, line) for line in lines},
                  supplemental, excluded, entry)
            for key, (bounds, lines, supplemental, excluded) in CLOUDE_CITY_SECTIONS.items()}


def positioned_cloudemap_section(tables, file_id, model_id, name, root, expected, placement, world, section, read):
    bounds, source_rows, supplemental, excluded, entry = section
    native_tiles = {tile for group, tiles, inside in floor_tile_groups(root, tables, model_id, read)
                    if inside and group in expected for tile in tiles}
    poses = {}
    for layout_world, layout_bounds, payload in source_rows.values():
        if layout_world != world or not intersects_placement(layout_bounds, placement):
            raise ValueError(f"CloudeMap section is outside the placed model for {name}")
        for pose in tile_pose_rows(payload):
            if pose[0].isdigit() and int(pose[0]) in native_tiles:
                poses[pose] = None
    # Some shared textures are also drawn in adjoining sections at other world positions.
    if not set(excluded) <= {pose[:3] for pose in poses}:
        raise ValueError(f"Unexpected CloudeMap section exclusions for {name}")
    payload = ", ".join(field for pose in poses if pose[:3] not in excluded for field in pose)
    picture, receipt = positioned_interior(tables, file_id, model_id, name, root, expected, placement,
                                          (bounds, payload), supplemental, read, audit_named_section=True)
    return picture, receipt | entry | {"sourceLines": list(source_rows)}


def positioned_cloudemap_interior(tables, file_id, model_id, name, root, expected, placement, world, building, read):
    layout_world, bounds, payload, source_entry, source_line = building
    if layout_world != world or not intersects_placement(bounds, placement):
        raise ValueError(f"CloudeMap layout is outside the placed model for {name}")
    picture, receipt = positioned_interior(tables, file_id, model_id, name, root, expected, placement,
                                          (bounds, payload), (), read)
    return picture, receipt | source_entry | {"sourceLine": source_line}


CAPITAL_LOWER_SECTIONS = {
    # Old Ironforge's stairs and the lava chamber shown in the Hall of Thanes entrance guide.
    1455: ("Old Ironforge", (83346, 83347, 83348), "c7c7f96f6858db01ccce8adc873cabbef428b53365b99eceba39facd2c87d158",
           "https://www.warcrafttavern.com/forever/news/how-to-find-the-hall-of-thanes-dungeon-quests/"),
}


def capital_interiors(cave_data, tables, read):
    inventory = cave_data.decode("utf-8").split("ns.caveCities = {", 1)[1].split("\n}", 1)[0]
    for area_id, tile_count, target in CAPITAL_INTERIORS:
        _, name, parent_id, *_ = target
        row, = re.findall(rf"^\s*\[{parent_id}\] = \{{ 0, (?:-?\d+, ){{4}}\{{ ([^}}]+) \}} \}},"
                          rf"\s*-- {name.removesuffix(' interior')}$", inventory, re.M)
        fields = row.split(", ")
        tiles = {int(value) for value in fields[::7]}
        if len(tiles) != tile_count or len(fields) != tile_count * 7:
            raise ValueError(f"Unexpected CloudeMap city tile inventory for {name}")
        offsets = {83304: (0, -1)} if parent_id == 1455 else {}
        if offsets and 8113410 not in tiles:
            raise ValueError("Missing reviewed Ironforge room tile")
        picture, receipt = outdoor_approach(tables, target, read, reviewed_tiles=tiles, tile_offsets=offsets,
                                             partial_tile_groups=tuple(offsets), register_legacy_tiles=parent_id == 1458)
        if receipt["areaId"] != area_id or receipt["nativeModelAreaIds"] != [area_id]:
            raise ValueError(f"Unexpected native city area for {name}")
        receipt |= {"sourceReference": CLOUDE_MAP, "sourceEntry": CLOUDE_MAP_CAVES,
                    "sourceEntrySha256": digest(cave_data), "sourceTileIds": sorted(tiles)}
        yield picture, receipt | ({"tileOffsets": offsets} if offsets else {})
        if lower := CAPITAL_LOWER_SECTIONS.get(parent_id):
            label, members, checksum, play_reference = lower
            file_id, model_id, nameset = (receipt[key] for key in ("wmoFileId", "wmoId", "nameSet"))
            placement = receipt["nativePlacement"]
            section, native = dungeon_model_receipt(tables, chunks(read(file_id)), file_id, model_id, nameset,
                set(members), read, placement[6], interior_only=True, reviewed_tiles=tiles)
            if native["sha256"] != checksum or {group["groupId"] for group in native["groups"]} != set(members):
                raise ValueError(f"Unexpected lower city section artwork for {label}")
            yield section, receipt | native | {"name": label, "placementSectionGroupId": members[-1],
                                                "fragment": True, "playReference": play_reference}


def deeprun_tram(source, tables, read):
    raw = source.read_bytes()
    if digest(raw) != HIGH_FIDELITY_MAP_HASH:
        raise ValueError("Unexpected High Fidelity World Map release")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        cave_data = archive.read(HIGH_FIDELITY_CAVES)
    if not re.search(r'name\s+= "Deeprun Tram",\s*kind\s+= "dungeon",\s*mapID\s+= 369,\s*'
                     r'groupID\s+= 158,\s*areaIDs\s+= \{ 2257 \}', cave_data.decode("utf-8")):
        raise ValueError("Unexpected published Deeprun Tram identity")
    world, = (row for row in tables["Map"] if row["ID"] == "369" and row["InstanceType"] == "0")
    area, = (row for row in tables["AreaTable"] if row["ID"] == "2257" and row["ContinentID"] == world["ID"])
    if world["MapName_lang"] != "Deeprun Tram" or area["AreaName_lang"] != world["MapName_lang"]:
        raise ValueError("Unexpected native Deeprun Tram identity")
    cities = {row["Name_lang"]: int(row["ID"]) for row in tables["UiMap"]
              if row["System"] == "0" and row["Type"] == "3" and row["Name_lang"] in {"Ironforge", "Stormwind City"}}
    if cities != {"Ironforge": 1455, "Stormwind City": 1453}:
        raise ValueError("Unexpected Deeprun Tram city maps")
    wdt, model_file, model_id = 780788, 7952546, 21075
    placement = placed_world_model(world, wdt, wdt, None, 4294967295, model_file, read)
    nameset = placement[16]
    groups = {int(row["WMOGroupID"]) for row in tables["WMOAreaTable"]
              if int(row["WMOID"]) == model_id and int(row["NameSetID"]) == nameset and int(row["WMOGroupID"]) > 0}
    picture, receipt = dungeon_model_receipt(tables, chunks(read(model_file)), model_file, model_id, nameset,
                                             groups, read, placement[6], interior_only=True)
    if nameset != 0 or len(receipt["groups"]) != 20 or receipt["groupCoverage"] != .997:
        raise ValueError("Unexpected reviewed Deeprun Tram minimap coverage")
    return picture, receipt | {"name": world["MapName_lang"], "areaId": int(area["ID"]),
                               "nativeInteriorWorldId": int(world["ID"]), "parentMapId": cities["Ironforge"],
                               "secondaryParentMapId": cities["Stormwind City"], "wdtFileId": wdt,
                               "nativePlacement": placement, "sourceReference": HIGH_FIDELITY_MAP,
                               "sourceEntry": HIGH_FIDELITY_CAVES, "sourceEntrySha256": digest(cave_data)}


def leatrix_interiors(source, tables, read, openmap_rows):
    raw = source.read_bytes()
    if digest(raw) != LEATRIX_CAVE_MAP_HASH:
        raise ValueError("Unexpected Leatrix Maps release")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        cave_data = archive.read(LEATRIX_CAVE_DATA)
    text = cave_data.decode("utf-8-sig")
    room_data = text.split('Leatrix_Maps["CaveRooms"] = {', 1)[1].split('Leatrix_Maps["CaveMaps"]', 1)[0]
    room_tiles = [{int(room.partition(",")[0]) for room in entry.split(";")} - {0}
                  for entry in re.findall(r'^\s*"([^"]+)"', room_data, re.M)]
    map_data = text.split('Leatrix_Maps["CaveMaps"] = {', 1)[1].split('Leatrix_Maps["CaveExits"]', 1)[0]
    published = defaultdict(list)
    for world, locations in re.findall(r'\{(\d+), "([^"]+)"\}', map_data):
        for location in locations.split(";"):
            parent, x, y, _, _, rooms, name = location.split(",", 6)
            published[(int(world), int(parent), int(rooms), name)].append((float(x), float(y)))
    area_names = {int(row["ID"]): row["AreaName_lang"] for row in tables["AreaTable"]}
    native_tiles = defaultdict(set)
    for row in tables["WmoMinimapTexture"]:
        native_tiles[int(row["WMOID"])].add(int(row["FileDataID"]))
    source_hash = digest(cave_data)
    for rooms, area_id, tile_count, target in LEATRIX_CAVE_INTERIORS:
        placement_source = OPENMAP_EXISTING_APPROACH_POSES.get(target[6])
        if placement_source is not None:
            target = (placement_source, *target[1:])
        reviewed_tiles = LEATRIX_NATIVE_CAVE_TILES.get(target[6])
        picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id,
                                             verify_terrain_area=area_id not in LEATRIX_MODEL_BOUND_AREAS,
                                             openmap_rows=openmap_rows if placement_source is not None else None,
                                             reviewed_tiles=reviewed_tiles)
        if placement_source is not None:
            receipt["positionedTileSource"] = {"url": ADDON_REFERENCE,
                                              "sha256": receipt.pop("sourceEntrySha256"),
                                              "tileIds": receipt.pop("sourceTileIds")}
        source_name = LEATRIX_CAVE_NAMES.get(area_id, area_names[area_id])
        location = published[receipt["mapId"], receipt["parentMapId"], rooms, source_name]
        placement = receipt["nativePlacement"]
        x, y = (51200 / 3 - placement[index] for index in (4, 2))
        matches = [(px, py) for px, py in location if hypot(px - x, py - y) < 1]
        tiles = room_tiles[rooms - 1] & native_tiles[receipt["wmoId"]]
        if len(matches) != 1 or len(tiles) != tile_count:
            raise ValueError(f"Unexpected Leatrix Maps placement or textures for {receipt['name']}")
        if reviewed_tiles is not None:
            if not tiles < reviewed_tiles or receipt["fragment"] or receipt["groupCoverage"] < .97:
                raise ValueError(f"Incomplete native minimap for {receipt['name']}")
            receipt["nativeSourceTileIds"] = sorted(reviewed_tiles)
        yield picture, receipt | {"sourceReference": LEATRIX_CAVE_MAP, "sourceEntry": LEATRIX_CAVE_DATA,
                                  "sourceEntrySha256": source_hash, "sourceRoomList": rooms,
                                  "sourcePosition": matches[0], "sourceTileIds": sorted(tiles)}


def read_openmap_poses(source):
    raw = source.read_bytes()
    if digest(raw) != OPENMAP_MINIMAP_HASH:
        raise ValueError("Unexpected OpenMap minimap inventory")
    return raw.decode("utf-8").splitlines()


def published_place_artwork(tables, receipt, read, source, *, preserve_fragment=False, reviewed_origins=None):
    placement = receipt.get("nativePlacement", receipt.get("placement"))
    if source is None or placement is None:
        return None
    layouts, provenance = source
    if placement[1] not in layouts:
        return None
    world, bounds, frames = layouts[placement[1]]
    if world != receipt["mapId"] or not intersects_placement(bounds, placement):
        raise ValueError(f"Published bounds do not match {receipt['name']}")
    root = chunks(read(placement[0]))
    model_id, = struct.unpack_from("<I", root["MOHD"][0], 32)
    expected = {group["groupId"] for group in receipt["groups"]}
    groups, inventory, exterior, lod = model_groups(root, tables, model_id, expected, read, interior_only=True)
    if model_id != receipt["wmoId"] or not expected <= inventory or not groups:
        raise ValueError(f"Unexpected original room inventory for {receipt['name']}")
    _, _, x_max, y_max = bounds
    size = next(iter(frames.values())).size
    half = 51200 / 3
    x_origin, y_origin = half - placement[4], half - placement[2]
    angle = radians(placement[6] + 180)
    sine, cosine = sin(angle), cos(angle)

    def project(x, y):
        return ((y_max - y_origin - sine * x - cosine * y) * 2,
                (x_max - x_origin - cosine * x + sine * y) * 2)

    layers = {floor: Image.new("RGBA", size) for floor in frames}
    footprint = Image.new("1", size)
    observations = []
    for group, room_bounds, geometry, image in groups:
        if image is None:
            raise ValueError(f"No original texture for published room {group}")
        center = project(room_bounds[0] + image.width / 4, room_bounds[1] + image.height / 4)
        rotated = image.rotate(placement[6] - 90, Image.Resampling.BICUBIC, expand=True)
        nominal = round(center[0] - rotated.width / 2), round(center[1] - rotated.height / 2)
        reviewed_origin = reviewed_origins.get(group) if reviewed_origins else None
        floor, origin = verified_origin(rotated, frames, reviewed_origin or nominal, radius=0 if reviewed_origin else 5)
        layer = Image.new("RGBA", size)
        layer.alpha_composite(rotated, origin)
        silhouette = INSTANCE_ART["silhouette"](geometry, size, 0, 0, project=project)
        visible = INSTANCE_ART["opacity"](layer)
        common = ImageChops.logical_and(silhouette, visible).histogram()[255]
        precision = common / max(1, visible.histogram()[255])
        coverage = common / max(1, silhouette.histogram()[255])
        if precision < .89:
            raise ValueError(f"Published origin does not match the current room {group}")
        observations.append({"groupId": group, "footprintCoverage": round(coverage, 3),
                             "publishedFloor": floor, "originPixels": origin})
        footprint = ImageChops.logical_or(footprint, silhouette)
        layers[floor].alpha_composite(layer)
    canvas = Image.new("RGBA", size)
    for floor in sorted(layers, reverse=True):
        canvas.alpha_composite(layers[floor])
    visible = INSTANCE_ART["opacity"](canvas)
    common = ImageChops.logical_and(footprint, visible).histogram()[255]
    coverage = common / max(1, footprint.histogram()[255])
    precision = common / max(1, visible.histogram()[255])
    if coverage <= receipt["groupCoverage"] or precision < .97:
        raise ValueError(f"Published positions do not improve {receipt['name']}")
    fragment = preserve_fragment or coverage < .95 or any(room["footprintCoverage"] < .85 for room in observations)
    return canvas, layers, receipt | provenance | {"groups": observations,
                            "groupCoverage": round(coverage, 3), "texturePrecision": round(precision, 3),
                            "exteriorGroupsOmitted": exterior, "omittedLodLevels": lod,
                            "fragment": fragment, "positionBounds": bounds}

def darkwhisper_tunnel_overview(tables, read, addon):
    names = {uid: "md_cavetunnel01" for uid, _, _, _ in DARKWHISPER_TUNNELS}
    names[DARKWHISPER_DEN] = "md_volcanicden"
    layouts = published_layouts(addon, digest, names)
    surface, receipt = terrain_detail_source(tables, DARKWHISPER_TERRAIN, read)
    world, = (row for row in tables["Map"] if int(row["ID"]) == receipt["mapId"])
    wdt = receipt["wdtFileId"]

    yards_per_chunk = (1600 / 3) / 16
    observations, layers = [], []
    placements = [(uid, obj, cell, area, 110553, 693, {1470, 1471}, {214441, 214442})
                  for uid, obj, cell, area in DARKWHISPER_TUNNELS]
    placements.append((DARKWHISPER_DEN, 786606, (40, 22), 2256, 110506, 3054, {16597}, {214409}))
    for uid, obj, cell, area, file_id, model, groups, tiles in placements:
        placement = placed_world_model(world, wdt, obj, cell, uid, file_id, read)
        terrain_chunk = tuple(floor(placement[index] / yards_per_chunk) for index in (2, 4))
        terrain_adt, actual_area = terrain_area_at(wdt, *terrain_chunk, read)
        root = chunks(read(file_id))
        native_tiles = {tile for group, group_tiles, inside in floor_tile_groups(root, tables, model, read)
                        if inside and group in groups for tile in group_tiles}
        if placement[-1] != 1024 or actual_area != area or native_tiles != tiles:
            raise ValueError(f"Unexpected native Darkwhisper Gorge placement {uid}")
        source = {"nativePlacement": placement, "mapId": receipt["mapId"], "name": receipt["name"],
                  "wmoId": model, "groups": [{"groupId": group} for group in sorted(groups)], "groupCoverage": .94}
        interior, _, verified = published_place_artwork(tables, source, read, layouts)
        layers.append((uid, interior, verified["positionBounds"]))
        observations.append({"placement": placement, "objectAdtId": obj, "objectTile": cell, "areaId": area,
                             "terrainAdtId": terrain_adt, "terrainChunk": terrain_chunk, "sourceTileIds": sorted(tiles),
                             "bounds": verified["positionBounds"], "groupCoverage": verified["groupCoverage"],
                             "texturePrecision": verified["texturePrecision"], "groups": verified["groups"]})

    picture = terrain_with_interiors(surface, receipt["boundsInChunks"], layers, brightness=.70)
    yield f"terrain-{receipt['areaId']}.jpg", picture, receipt | layouts[1] | {
        "name": "Darkwhisper Gorge · Tunnel overview", "sha256": digest(picture),
        "sourceReference": DARKWHISPER_REFERENCE, "interiorPlacements": observations,
    }


def dire_maul_courtyard_overview(tables, read, addon):
    surface, receipt = terrain_detail_source(tables, DIRE_MAUL_COURTYARD_TERRAIN, read)
    _, name, _, _, obj, cell, uid, file_id, model = DIRE_MAUL_COURTYARD
    root = chunks(read(file_id))
    interior_groups = [(group, tiles) for group, tiles, inside in floor_tile_groups(root, tables, model, read)
                       if inside]
    tiles = {tile for _, original_tiles in interior_groups for tile in original_tiles}
    if len(interior_groups) != 31 or len(tiles) != 88:
        raise ValueError("Unexpected Dire Maul exterior interior tile inventory")
    _, placed = outdoor_approach(tables, DIRE_MAUL_COURTYARD, read, expected_area_id=receipt["areaId"],
                                 verify_terrain_area=True, reviewed_tiles=tiles)
    if not any((row["WMOID"], row["NameSetID"], row["AreaName_lang"]) ==
               (str(model), str(placed["nameSet"]), "Eldreth Row") for row in tables["WMOAreaTable"]):
        raise ValueError("Unexpected placed Dire Maul interior identity")
    layouts = published_layouts(addon, digest, {uid: str(model)})
    floor_picture, floors, verified = published_place_artwork(tables, placed | {"groupCoverage": .95}, read, layouts)
    if set(floors) != {1, 2} or verified["fragment"] or len(verified["groups"]) != 31:
        raise ValueError("Unexpected Dire Maul exterior passage coverage")
    bounds = verified["positionBounds"]
    picture = terrain_with_interiors(surface, receipt["boundsInChunks"], [(uid, floor_picture, bounds)], brightness=.76)
    yield f"terrain-{receipt['areaId']}.jpg", picture, receipt | layouts[1] | {
        "name": name, "sha256": digest(picture), "sourceReference": DIRE_MAUL_POSITION_SOURCE,
        "locationReference": "https://wowforever.be/guides/dungeons/dire-maul-east/guide/",
        "interiorPlacements": [{
            "placement": placed["nativePlacement"], "objectAdtId": obj, "objectTile": cell,
            "terrainAdtId": placed["anchorTerrainAdtId"], "terrainChunk": placed["anchorTerrainChunk"],
            "bounds": bounds, "sourceTileIds": sorted(tiles), "groups": verified["groups"],
            "groupCoverage": verified["groupCoverage"], "texturePrecision": verified["texturePrecision"],
        }],
    }


def restore_published_place(tables, receipt, read, source, *, preserve_fragment=False):
    restored = published_place_artwork(tables, receipt, read, source, preserve_fragment=preserve_fragment)
    if restored is None:
        return None
    canvas, _, verified = restored
    picture = INSTANCE_ART["encode_diagram"](canvas)
    return picture, verified | {"sha256": digest(picture)}


def published_building_floors(tables, receipt, read, source, *, reviewed_origins=None,
                              model_local=True, fragment_floors=()):
    placement = receipt.get("nativePlacement") or receipt["placement"]
    placement_id = placement[1]
    name, expected = PUBLISHED_BUILDING_FLOORS[placement_id]
    restored = published_place_artwork(tables, receipt, read, source, reviewed_origins=reviewed_origins)
    if restored is None:
        raise ValueError(f"No verified floor artwork for {name}")
    _, layers, verified = restored
    if layers.keys() != expected.keys():
        raise ValueError(f"Unexpected published floor inventory for {name}")

    identity_keys = ("areaId", "parentMapId", "mapId", "placement", "adtFileId", "wdtFileId", "wmoId",
                     "positionBounds", "positionSource", "positionSourceBuild", "positionSourceEntries",
                     "nativePlacement", "objectSourceId", "objectTile", "parentAssignmentId", "sourceReference",
                     "secondaryParentMapId", "secondaryAreaId", "secondaryAssignmentId")
    identity = {key: verified[key] for key in identity_keys if key in verified}
    covered = Image.new("1", next(iter(layers.values())).size)
    for floor_number, canvas in sorted(layers.items()):
        visible = INSTANCE_ART["opacity"](canvas)
        painted = visible.histogram()[255]
        obscured = ImageChops.logical_and(visible, covered).histogram()[255]
        if (painted, obscured) != expected[floor_number]:
            raise ValueError(f"Unexpected original floor coverage for {name} floor {floor_number}")
        covered = ImageChops.logical_or(covered, visible)
        picture = INSTANCE_ART["encode_diagram"](canvas)
        groups = [group for group in verified["groups"] if group["publishedFloor"] == floor_number]
        entry = f"placement-{placement_id}-floor-{floor_number}.jpg"
        yield entry, picture, identity | {
            "name": f"{name} · Floor {floor_number}", "placementId": placement_id, "modelLocal": model_local,
            "placedModelFloor": floor_number, "groups": groups, "visiblePixels": painted,
            "obscuredInOverviewPixels": obscured, "sha256": digest(picture),
        } | ({"fragment": True} if floor_number in fragment_floors else {})


def blackrock_mountain_floors(tables, read, addon):
    target, = (target for target in APPROACH_MODELS if target[6] == BLACKROCK_MOUNTAIN_PLACEMENT)
    overview, location = outdoor_approach(tables, target, read)
    if {group["groupId"] for group in location["groups"]} != set(range(84112, 84155)):
        raise ValueError("Unexpected Blackrock Mountain interior room inventory")
    other_overview, other_location = outdoor_approach(tables, (*target[:2], 1428, *target[3:]), read)
    if other_overview != overview:
        raise ValueError("Blackrock Mountain surface assignments resolve to different artwork")
    layouts = published_layouts(addon, digest, {BLACKROCK_MOUNTAIN_PLACEMENT: "21070"})
    # This is the minimum coverage for independently positioned floor artwork.
    # The original flattened overview retains its own separate receipt.
    receipt = location | {"groupCoverage": .98, "sourceReference": BLACKROCK_FLOOR_REFERENCE,
                          "secondaryParentMapId": other_location["parentMapId"],
                          "secondaryAreaId": other_location["areaId"],
                          "secondaryAssignmentId": other_location["parentAssignmentId"]}
    yield from published_building_floors(tables, receipt, read, layouts, reviewed_origins=BLACKROCK_ORIGINS,
                                         model_local=False, fragment_floors=(1, 2))


def improve_positioned_approach(tables, receipt, read, source_rows, source_name, supplemental_groups):
    placement = receipt["nativePlacement"]
    root = chunks(read(placement[0]))
    expected = {group["groupId"] for group in receipt["groups"]}
    layout, = placed_openmap_rows(source_rows, source_name, receipt["mapId"], placement)
    picture, positioned = positioned_interior(tables, placement[0], receipt["wmoId"], receipt["name"], root,
                                              expected, placement, layout, supplemental_groups, read)
    if ({room["groupId"] for room in positioned["groups"]} != expected
            or positioned["groupCoverage"] <= receipt["groupCoverage"]
            or any("tile" in room for room in positioned["groups"])):
        raise ValueError(f"OpenMap positions do not improve the reviewed interior {receipt['name']}")
    previous_position = {key: receipt[key] for key in
                         ("positionSource", "positionSourceBuild", "positionSourceEntries", "positionBounds")
                         if key in receipt}
    origin = {key: value for key, value in receipt.items() if key not in previous_position}
    if previous_position:
        origin["previousLayout"] = previous_position
    origin["previousGroupCoverage"] = receipt["groupCoverage"]
    origin["positionedTileSource"] = {"url": ADDON_REFERENCE, "sha256": OPENMAP_MINIMAP_HASH,
                                      "tileIds": positioned.pop("sourceTileIds")}
    # This preview only covers the entrance staircase, even with its restored tile.
    origin["fragment"] = receipt["placementId"] == SCHOLOMANCE_ENTRANCE[6]
    return picture, origin | positioned


def prepare_approaches(library, game, tables_folder, destination, source, frontier_source, openmap_minimap,
                       capital_source=None, tram_source=None, leatrix_source=None, palimpsest=None,
                       barrow_deeps_material=None, maputils_buildings=None, zephras_inn_material=None, dalaran_reference=None):
    tables = read_tables(tables_folder)
    published_places = published_layouts(palimpsest, digest) if palimpsest else None
    source_bytes = source.read_bytes()
    if digest(source_bytes) != HIDDEN_MAPS_HASH:
        raise ValueError("Unexpected HiddenMaps release")
    frontier_bytes = frontier_source.read_bytes()
    if digest(frontier_bytes) != SEAMLESS_WORLD_MAP_HASH:
        raise ValueError("Unexpected Seamless World Map release")
    source_rows = read_openmap_poses(openmap_minimap)
    storage = MapArchiveStorage(library, game, "wowf", "_forever_", BUILD)
    try:
        bundle = io.BytesIO()
        with (zipfile.ZipFile(bundle, "w") as archive, zipfile.ZipFile(io.BytesIO(source_bytes)) as reference,
              zipfile.ZipFile(io.BytesIO(frontier_bytes)) as frontier):
            charts, file_hashes = [], {}

            def read(file_id):
                data = storage.read(file_id)
                file_hashes[file_id] = digest(data)
                return data

            def store(entry, picture, receipt, *, require_published=False, source_files=None, restore_layout=True):
                restored = None if not restore_layout or receipt.get("placedModelFloor") else restore_published_place(
                    tables, receipt, read, published_places,
                    preserve_fragment=receipt.get("fragment", False) and not require_published)
                if restored:
                    picture, receipt = restored
                if require_published and (not restored or receipt["groupCoverage"] < .8):
                    raise ValueError(f"Missing verified published coverage for {receipt['name']}")
                if review := OPENMAP_REVIEWED_APPROACHES.get(receipt.get("placementId")):
                    picture, receipt = improve_positioned_approach(tables, receipt, read, source_rows, *review)
                receipt["sourceFiles"] = dict(file_hashes) if source_files is None else source_files
                file_hashes.clear()
                charts.append(receipt)
                archive.writestr(zipfile.ZipInfo(entry), picture)
                print(receipt["name"])

            def store_building_floors(receipt, location_sources=None):
                floors = list(published_building_floors(tables, receipt, read, published_places))
                floor_sources = (location_sources or {}) | file_hashes
                for entry, picture, floor_receipt in floors:
                    store(entry, picture, floor_receipt, source_files=floor_sources)

            def cited_entry(source, archive, path):
                return {"sourceReference": source, "sourceEntry": path,
                        "sourceEntrySha256": digest(archive.read(path))}

            for area_id, other_end, line, tiles, target in SMOOTH_MAP_APPROACHES:
                poses = source_rows if target[0] else None
                picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id,
                                                     verify_terrain_area=True, reviewed_tiles=set(tiles),
                                                     minimum_coverage=.93, openmap_rows=poses)
                if poses is not None:
                    if receipt["fragment"] or set(receipt["sourceTileIds"]) != set(tiles):
                        raise ValueError(f"Incomplete placed interior for {target[1]}")
                    receipt |= {"positionSource": ADDON_REFERENCE,
                                "positionSourceSha256": receipt["sourceEntrySha256"]}
                if other_end:
                    other_area, other_parent = other_end
                    other_target = (*target[:2], other_parent, *target[3:])
                    other_picture, other_receipt = outdoor_approach(
                        tables, other_target, read, expected_area_id=other_area,
                        reviewed_tiles=set(tiles), minimum_coverage=.95, openmap_rows=poses)
                    if other_picture != picture:
                        raise ValueError(f"{target[1]} entrances do not resolve to the same artwork")
                    receipt |= {"secondaryParentMapId": other_parent, "secondaryAreaId": other_area,
                                "secondaryAssignmentId": other_receipt["parentAssignmentId"]}
                store(f"placement-{target[6]}.jpg", picture, receipt | {
                    "sourceReference": SMOOTH_MAP_ASSETS, "sourceEntry": "SmoothMapAssets/Places.lua",
                    "sourceEntrySha256": SMOOTH_MAP_PLACES_HASH, "sourceLine": line,
                })
            for entry, picture, receipt in smooth_map_interiors(tables, read):
                store(entry, picture, receipt)
            if palimpsest is not None:
                for entry, picture, receipt in darkwhisper_tunnel_overview(tables, read, palimpsest):
                    store(entry, picture, receipt)
                for entry, picture, receipt in dire_maul_courtyard_overview(tables, read, palimpsest):
                    store(entry, picture, receipt)
            for target in APPROACH_MODELS:
                picture, receipt = outdoor_approach(tables, target, read,
                    partial_tile_groups=APPROACH_PARTIAL_TILE_GROUPS.get(target[6], ()))
                source_path = f"HiddenMaps/Maps/Map_{target[0]}.lua"
                store(f"placement-{receipt['placementId']}.jpg", picture,
                      receipt | cited_entry(HIDDEN_MAPS, reference, source_path))
                if palimpsest is not None and receipt["placementId"] == BLACKROCK_MOUNTAIN_PLACEMENT:
                    floors = list(blackrock_mountain_floors(tables, read, palimpsest))
                    floor_sources = dict(file_hashes)
                    for entry, picture, floor_receipt in floors:
                        store(entry, picture, floor_receipt, source_files=floor_sources)
            for source_name, name, target in APPROACH_TERRAIN:
                picture, receipt = terrain_detail(tables, target, read)
                source_path = f"HiddenMaps/Maps/Map_{source_name}.lua"
                store(f"terrain-{receipt['areaId']}.jpg", picture,
                      receipt | {"name": name} | cited_entry(HIDDEN_MAPS, reference, source_path))
            for target in FRONTIER_TERRAIN:
                picture, receipt = terrain_detail(tables, target, read)
                store(f"terrain-{receipt['areaId']}.jpg", picture,
                      receipt | cited_entry(SEAMLESS_WORLD_MAP, frontier, GAP_ART_ENTRY))
            for target, published, reviewed in OPENMAP_APPROACHES:
                row, = (line for line in source_rows if line.partition("--")[2].strip() == target[0])
                if not all(re.search(rf"(?<![.\d]){tile}(?![.\d])", row.partition("--")[0]) for tile in published):
                    raise ValueError(f"Unexpected OpenMap texture IDs for {target[1]}")
                picture, receipt = outdoor_approach(tables, target, read, reviewed_tiles=reviewed)
                store(f"placement-{receipt['placementId']}.jpg", picture,
                      receipt | {"sourceReference": ADDON_REFERENCE, "sourceTileIds": sorted(published),
                                 "reviewedTileIds": sorted(reviewed)})
            picture, receipt = outdoor_approach(tables, DUN_ALGAZ_TUNNEL, read)
            store(f"placement-{receipt['placementId']}.jpg", picture,
                  receipt | {"sourceReference": DUN_ALGAZ_SOURCE})
            for source_url, target in LOCAL_TERRAIN:
                picture, receipt = terrain_detail(tables, target, read)
                store(f"terrain-{receipt['areaId']}.jpg", picture, receipt | {"sourceReference": source_url})

            def store_located(target, picture, receipt):
                tiles = receipt.get("sourceTileIds") or located_openmap_tiles(source_rows, tables, target[0], receipt)
                store(f"placement-{receipt['placementId']}.jpg", picture,
                      receipt | {"sourceReference": ADDON_REFERENCE, "sourceTileIds": tiles})

            for area_id, target, supplemental_groups in OPENMAP_POSITIONED_INTERIORS:
                picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id,
                                                     openmap_rows=source_rows, supplemental_groups=supplemental_groups)
                store_located(target, picture, receipt)
            for area_id, target in OPENMAP_POSITIONED_TERRAIN_INTERIORS:
                picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id,
                                                     openmap_rows=source_rows, verify_terrain_area=True)
                store_located(target, picture, receipt)
            for area_id, target in OPENMAP_NAMED_INTERIORS:
                poses = source_rows if target[6] in OPENMAP_EXISTING_APPROACH_POSES else None
                picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id, openmap_rows=poses,
                                                     supplemental_groups=OPENMAP_SUPPLEMENTAL_ROOMS.get(target[6], ()))
                store_located(target, picture, receipt)
            for target in OPENMAP_MODEL_NAMED_INTERIORS:
                picture, receipt = outdoor_approach(tables, target, read, verify_model_name=True)
                store_located(target, picture, receipt)
            for area_id, target in OPENMAP_TERRAIN_BOUND_INTERIORS:
                poses = source_rows if target[6] in OPENMAP_EXISTING_APPROACH_POSES else None
                picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id,
                                                     verify_terrain_area=True, openmap_rows=poses)
                store_located(target, picture, receipt)
            picture, receipt = outdoor_approach(tables, SCHOLOMANCE_ENTRANCE, read, reviewed_tiles={215359},
                                                 expected_area_id=2298)
            store_located(SCHOLOMANCE_ENTRANCE, picture, receipt | {"fragment": True})
            cloudemap_sections = {}
            if capital_source is not None:
                cave_data = read_cloudemap_data(capital_source)
                cloudemap_sections = cloudemap_city_sections(cave_data)
                for picture, receipt in capital_interiors(cave_data, tables, read):
                    stem = f"placement-{receipt['placementId']}"
                    if group := receipt.get("placementSectionGroupId"):
                        stem += f"-section-{group}"
                    store(f"{stem}.jpg", picture, receipt)
                layouts = cloudemap_building_layouts(cave_data)
                for area_id, terrain_bound, target in CLOUDE_BUILDING_APPROACHES:
                    picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id,
                                                         verify_terrain_area=terrain_bound, building=layouts[target[6]])
                    store(f"placement-{receipt['placementId']}.jpg", picture, receipt)
                rows, entry = cloudemap_inventory(cave_data)
                for area_id, target, floors in CLOUDE_BUILDING_FLOORS:
                    for floor_name, line, tiles in floors:
                        world, bounds, payload = cloudemap_row(rows, line)
                        floor_target = (target[0], f"{target[1]} · {floor_name}", *target[2:])
                        picture, receipt = outdoor_approach(tables, floor_target, read, expected_area_id=area_id,
                                                             verify_terrain_area=True, reviewed_tiles=set(tiles),
                                                             building=(world, bounds, payload, entry, line))
                        if tuple(receipt["sourceTileIds"]) != tiles:
                            raise ValueError(f"Unexpected CloudeMap tile inventory for {floor_target[1]}")
                        section = min(group["groupId"] for group in receipt["groups"])
                        store(f"placement-{target[6]}-section-{section}.jpg", picture,
                              receipt | {"placementSectionGroupId": section, "fragment": True})
            if tram_source is not None:
                picture, receipt = deeprun_tram(tram_source, tables, read)
                store(f"world-interior-{receipt['nativeInteriorWorldId']}.jpg", picture, receipt)
            if leatrix_source is not None:
                for picture, receipt in leatrix_interiors(leatrix_source, tables, read, source_rows):
                    if receipt["placementId"] == 70062766:
                        receipt |= barrow_deeps_entrance_location(tables, receipt, read, (.498, .470), (46762, 2252, 786375))
                        if barrow_deeps_material is not None:
                            picture, receipt = restore_winterspring_barrow_deeps(tables, receipt, read, barrow_deeps_material)
                    store(f"placement-{receipt['placementId']}.jpg", picture, receipt)
            for source_url, area_id, terrain_bound, target in NAMED_QUEST_INTERIORS:
                require_published = target[6] in QUEST_INTERIORS_REQUIRING_PUBLISHED_POSITIONS
                if require_published and published_places is None:
                    continue
                picture, receipt = outdoor_approach(tables, target, read, expected_area_id=area_id,
                                                     verify_terrain_area=terrain_bound,
                                                     verify_model_name=area_id is None and not require_published,
                                                     minimum_coverage=.6 if require_published else .8)
                receipt["sourceReference"] = source_url
                location_sources = dict(file_hashes)
                store(f"placement-{receipt['placementId']}.jpg", picture, receipt, require_published=require_published)
                if published_places is not None and receipt["placementId"] in PUBLISHED_BUILDING_FLOORS:
                    store_building_floors(receipt, location_sources)
            for source_url, target in LOCH_DUSKWOOD_TERRAIN:
                picture, receipt = terrain_detail(tables, target, read)
                store(f"terrain-{receipt['areaId']}.jpg", picture, receipt | {"sourceReference": source_url})

            for source_url, parent, area, wdt, adt, cell, placement, root, model, names in CITY_DISTRICTS:
                for name in names:
                    target = (None, name, parent, wdt, adt, cell, placement, root, model)
                    if parent == 1453 and name == "Mage Quarter":
                        picture, receipt = mage_quarter_artwork(tables, target, read)
                    else:
                        picture, receipt = outdoor_approach(tables, target, read, named_section=True,
                                                             cloudemap_sections=cloudemap_sections)
                    if receipt["areaId"] != area:
                        raise ValueError(f"Unexpected city area for {name}")
                    store(f"placement-{placement}-section-{receipt['placementSectionGroupId']}.jpg", picture,
                          receipt | {"sourceReference": receipt.get("sourceReference", source_url),
                                     "fragment": not receipt.get("visibleFootprintReview", {}).get("complete", False)})
            for source_url, target in ADDITIONAL_CITY_TERRAIN:
                picture, receipt = terrain_detail(tables, target, read)
                store(f"terrain-{receipt['areaId']}.jpg", picture, receipt | {"sourceReference": source_url})
            # This named model has no AreaTable assignment of its own. Both zone frames contain it.
            target = (None, "The Hidden Wash", 1441, 782779, 785161, (33, 42), 70492180, 110506, 3054)
            picture, receipt = outdoor_approach(tables, target, read, reviewed_tiles={214409}, minimum_coverage=.93)
            alternate, alternate_receipt = outdoor_approach(
                tables, (*target[:2], 1444, *target[3:]), read, reviewed_tiles={214409}, minimum_coverage=.93)
            if alternate != picture or receipt["fragment"] or alternate_receipt["fragment"]:
                raise ValueError("The Hidden Wash frames must show the same intact interior")
            name_record, = (row for row in tables["WMOAreaTable"]
                            if row["WMOID"] == str(receipt["wmoId"]) and row["NameSetID"] == str(receipt["nameSet"])
                            and row["WMOGroupID"] == "-1" and row["AreaTableID"] == "0"
                            and row["AreaName_lang"] == receipt["name"])
            store("placement-70492180.jpg", picture, receipt | {
                "sourceReference": SMOOTH_MAP_ASSETS, "sourceEntry": "SmoothMapAssets/Places.lua",
                "sourceEntrySha256": SMOOTH_MAP_PLACES_HASH, "sourceLine": 96,
                "nativeModelNameRecordId": int(name_record["ID"]),
                "secondaryParentMapId": alternate_receipt["parentMapId"],
                "secondaryAreaId": alternate_receipt["areaId"],
                "secondaryAssignmentId": alternate_receipt["parentAssignmentId"],
            })

            for line, name, adt, cell, placement, tiles, registration in (
                (151, "Dun Algaz · Lower passage", 778788, (36, 39), 68443158,
                 {214566, 214567, 214568, 214569, 214570, 214573}, None),
                (149, "Dun Algaz · Middle passage", 778793, (36, 40), 68441769,
                 {214566, 214567, 214568, 214569, 214570, 214572, 214573},
                 {"groupId": 1785, "offsetX": 0, "offsetY": -1,
                  "beforeOverlap": .800, "afterOverlap": .915, "canvas": [64, 32]}),
            ):
                target = (None, name, 1437, 775971, adt, cell, placement, 110707, 441)
                offsets = {registration["groupId"]: (registration["offsetX"], registration["offsetY"])} if registration else None
                picture, receipt = outdoor_approach(tables, target, read, expected_area_id=836, verify_terrain_area=True,
                                                     reviewed_tiles=tiles, minimum_coverage=.95, tile_offsets=offsets)
                if receipt["fragment"]:
                    raise ValueError(f"Misaligned passage tile for {name}")
                if registration:
                    receipt["tileRegistration"] = registration
                store(f"placement-{placement}.jpg", picture, receipt | {
                    "sourceReference": SMOOTH_MAP_ASSETS, "sourceEntry": "SmoothMapAssets/Places.lua",
                    "sourceEntrySha256": SMOOTH_MAP_PLACES_HASH, "sourceLine": line,
                })

            for entry, picture, receipt in northshire_abbey(tables, read):
                store(entry, picture, receipt)
            store(*shendralas_temple(tables, read))
            if maputils_buildings is not None:
                for entry, picture, receipt in thendal_tree_floors(tables, read, maputils_buildings):
                    store(entry, picture, receipt)
            if zephras_inn_material is not None:
                for entry, picture, receipt in zephras_inn_floors(tables, read, zephras_inn_material):
                    store(entry, picture, receipt)
            store(*hyjal_barrow_deeps_entrance(tables, source_rows, read))
            for entry, picture, receipt in settlement_interiors(tables, read):
                store(entry, picture, receipt)
            if published_places is not None:
                for target in INTERIOR_FRAGMENTS:
                    if target[4] in PUBLISHED_BUILDING_FLOORS:
                        _, receipt = prepare_cave(tables, target, read, interior_only=True, fragment=True)
                        store_building_floors(receipt)
            store(*wiserunner_cave(tables, read))
            for entry, picture, receipt in reviewed_quest_caves(tables, read, source_rows):
                store(entry, picture, receipt)
            for entry, picture, receipt in named_terrain_artwork(
                    tables, read, NAMED_TERRAIN_DETAILS + REVIEWED_LANDMARK_TERRAIN):
                store(entry, picture, receipt)
            if dalaran_reference is not None:
                for entry, picture, receipt in dalaran_interiors(tables, read, dalaran_reference):
                    store(entry, picture, receipt, restore_layout=False)

            sources = [{"url": f"https://wago.tools/db2/{name}/csv?build={BUILD}", "sha256": checksum}
                       for name, checksum in TABLES.items()]
            sources.extend(({"url": HIDDEN_MAPS, "sha256": HIDDEN_MAPS_HASH},
                            {"url": SEAMLESS_WORLD_MAP, "sha256": SEAMLESS_WORLD_MAP_HASH},
                            {"url": ADDON_REFERENCE, "sha256": OPENMAP_MINIMAP_HASH}))
            sources.extend({"url": url} for url in dict.fromkeys(url for url, _ in LOCAL_TERRAIN))
            sources.append({"url": SMOOTH_MAP_ASSETS, "entry": "SmoothMapAssets/Places.lua",
                            "sha256": SMOOTH_MAP_PLACES_HASH})
            sources.append({"url": NORTHSHIRE_ABBEY_REFERENCE})
            sources.extend({"url": place[-1]} for place in SETTLEMENT_INTERIORS)
            if capital_source is not None:
                sources.append({"url": CLOUDE_MAP, "sha256": CLOUDE_MAP_HASH})
            if tram_source is not None:
                sources.append({"url": HIGH_FIDELITY_MAP, "sha256": HIGH_FIDELITY_MAP_HASH})
            if leatrix_source is not None:
                sources.append({"url": LEATRIX_CAVE_MAP, "sha256": LEATRIX_CAVE_MAP_HASH})
            sources.extend({"url": url} for url in dict.fromkeys(
                url for url, _, _, target in NAMED_QUEST_INTERIORS
                if published_places is not None or target[6] not in QUEST_INTERIORS_REQUIRING_PUBLISHED_POSITIONS))
            sources.extend({"url": url} for url in dict.fromkeys(url for url, _ in LOCH_DUSKWOOD_TERRAIN))
            sources.extend({"url": url} for url in dict.fromkeys(source[0] for source in CITY_DISTRICTS))
            if capital_source is not None:
                sources.extend({"url": reference} for _, _, _, reference in CAPITAL_LOWER_SECTIONS.values())
            sources.append({"url": THUNDER_BLUFF_DISTRICTS})
            if published_places:
                sources.append({"url": PALIMPSEST_URL, "sha256": PALIMPSEST_HASH, "build": PALIMPSEST_BUILD})
            sources.extend({"url": url} for url in (WISERUNNER_LOCATION, WISERUNNER_QUEST))
            sources.extend({"url": url} for url in dict.fromkeys(
                url for url, _, _ in NAMED_TERRAIN_DETAILS + REVIEWED_LANDMARK_TERRAIN))
            manifest = {"clientKey": CLIENT, "build": BUILD, "charts": charts, "sources": sources}
            archive.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")),
                             zipfile.ZIP_DEFLATED)
        destination.write_bytes(bundle.getbuffer())
    finally:
        storage.close()


def prepare(library, game, tables_folder, destination, illustration_tables=None, openmap_caves=None, listfile=None,
            dungeon_map=None, dungeon_floor_map=None, openmap_minimap=None, cloudemap=None, dungeon_positions=None,
            palimpsest=None, cave_materials=None, regrowth_source=None, terrace_rooms_source=None, mine_materials=None,
            *, cave_room_materials=None, maps_forever=None):
    tables = read_tables(tables_folder)
    published_places = published_layouts(palimpsest, digest) if palimpsest else None
    positions = forever_world_map_positions(dungeon_positions) if dungeon_positions else None
    source_rows = read_openmap_poses(openmap_minimap) if openmap_minimap is not None else None
    building_layouts = cloudemap_building_layouts(read_cloudemap_data(cloudemap)) if cloudemap is not None else None
    storage = MapArchiveStorage(library, game, "wowf", "_forever_", BUILD)
    try:
        with zipfile.ZipFile(destination, "w", zipfile.ZIP_DEFLATED) as archive:
            charts = []

            def raw(file_id):
                if cave_materials is not None and file_id in MATERIAL_HASHES:
                    data = (cave_materials / f"{file_id}.blp").read_bytes()
                else:
                    data = storage.read(file_id)
                file_hashes[file_id] = digest(data)
                return data

            for cave in (CAVES + INTERIOR_CAVES + SURFACE_INTERIORS + MULTI_LOD_INTERIORS
                         + PLACED_INTERIORS + INTERIOR_FRAGMENTS + BATTLEGROUND_INTERIORS):
                file_hashes = {}
                fragment = cave in INTERIOR_FRAGMENTS
                render_cutaway = cave[0] == 2098 and cave_materials is not None
                materials = cave_room_materials
                if (cave[5], cave[4]) in ELWYNN_MINE_CUTAWAYS:
                    materials = materials or mine_materials
                picture, receipt = prepare_cave(tables, cave, raw, interior_only=cave not in CAVES,
                                                fragment=fragment, battleground=cave in BATTLEGROUND_INTERIORS,
                                                openmap_rows=source_rows, building_layouts=building_layouts,
                                                render_cutaway=render_cutaway, cave_room_materials=materials)
                restored = None if render_cutaway or receipt.get("materialFill") else restore_published_place(
                    tables, receipt, raw, published_places)
                if restored:
                    picture, receipt = restored
                if cave[4] in ULDAMAN_ENTRANCES:
                    receipt["name"] = ULDAMAN_ENTRANCES[cave[4]]
                    receipt["entranceReference"] = ULDAMAN_REFERENCE
                receipt["sourceFiles"] = file_hashes
                if OPAQUE_BLOCK_TILE in file_hashes:
                    receipt["textureCorrection"] = {"fileId": OPAQUE_BLOCK_TILE, "rectangle": OPAQUE_BLOCK_RECT,
                                                    "removedRgba": OPAQUE_BLOCK_COLOR, "reference": TILE_REVIEW}
                entry = str(receipt["areaId"])
                if cave in PLACED_INTERIORS + BATTLEGROUND_INTERIORS or (fragment and f"{entry}.jpg" in archive.NameToInfo):
                    receipt["placementId"] = cave[4]
                    entry = f"placement-{receipt['placementId']}"
                charts.append(receipt)
                archive.writestr(zipfile.ZipInfo(f"{entry}.jpg"), picture)
                print(f"{receipt['name']}: {receipt['groupCoverage']:.1%} of available model silhouettes")
            for target in TERRAIN_DETAILS:
                file_hashes = {}
                picture, receipt = terrain_detail(tables, target, raw)
                receipt["sourceFiles"] = file_hashes
                charts.append(receipt)
                archive.writestr(zipfile.ZipInfo(f"terrain-{receipt['areaId']}.jpg"), picture)
                print(f"{receipt['name']}: {receipt['areaChunks']} native terrain chunks")
            sources = [{"url": f"https://wago.tools/db2/{name}/csv?build={BUILD}", "sha256": checksum}
                       for name, checksum in TABLES.items()]
            if published_places:
                sources.append({"url": PALIMPSEST_URL, "sha256": PALIMPSEST_HASH, "build": PALIMPSEST_BUILD})
            if building_layouts is not None:
                sources.append({"url": CLOUDE_MAP, "sha256": CLOUDE_MAP_HASH})
            if source_rows is not None:
                sources.append({"url": ADDON_REFERENCE, "sha256": OPENMAP_MINIMAP_HASH})
            if any(value is not None for value in (dungeon_map, dungeon_floor_map, regrowth_source, terrace_rooms_source)):
                catalogue = json.loads((VENDOR / "instance-catalog.json").read_bytes())
            if dungeon_map is not None:
                published = dungeon_map_tiles(dungeon_map)
                for target in DUNGEON_TERRAIN:
                    file_hashes = {}
                    world_id = target[0]
                    layout = None if world_id == 2959 else published[world_id]
                    picture, receipt = dungeon_terrain(tables, target, catalogue, layout, raw)
                    receipt["sourceFiles"] = file_hashes
                    charts.append(receipt)
                    archive.writestr(zipfile.ZipInfo(f"instance-terrain-{world_id}.jpg"), picture)
                    print(f"{receipt['name']}: client terrain overview")
                sources.append({"url": FOREVER_DUNGEON_MAP, "sha256": FOREVER_DUNGEON_MAP_HASH})
                file_hashes = {}
                for picture, receipt in dungeon_interiors(tables, catalogue, raw, positions):
                    receipt["sourceFiles"] = file_hashes
                    file_hashes = {}
                    charts.append(receipt)
                    archive.writestr(zipfile.ZipInfo(f"instance-interior-{receipt['instanceGameMapId']}-{receipt['areaId']}.jpg"),
                                     picture)
                    print(f"{receipt['name']}: {receipt['groupCoverage']:.1%} of the reviewed interior footprint")
            if dungeon_floor_map is not None:
                file_hashes = {}
                floor_source = dungeon_floor_source(dungeon_floor_map)
                floors = chain(blackmaw_interiors(tables, catalogue, floor_source, raw),
                               placed_dungeon_interiors(tables, catalogue, floor_source, raw,
                                                        PLACED_DUNGEON_MODELS, DUNGEON_SECTIONS, positions))
                for picture, receipt in floors:
                    receipt["sourceFiles"] = file_hashes
                    file_hashes = {}
                    charts.append(receipt)
                    if "sourceFloor" in receipt:
                        entry = f"instance-section-{receipt['instanceMapId']}-{receipt['sourceFloor']}.jpg"
                    else:
                        entry = f"instance-floor-{receipt['instanceGameMapId']}-{receipt['instanceFloor']}.jpg"
                    archive.writestr(zipfile.ZipInfo(entry), picture)
                    print(f"{receipt['name']}: {receipt['groupCoverage']:.1%} of the reviewed interior footprint")
                sources.append({"url": DUNGEON_MAP_FLOORS, "sha256": DUNGEON_MAP_FLOORS_HASH})
            if regrowth_source is not None:
                picture, receipt = regrowth_vestibule(tables, catalogue, regrowth_source)
                charts.append(receipt)
                archive.writestr(zipfile.ZipInfo("instance-floor-3001-1.jpg"), picture)
                sources.append({"url": REGROWTH_REFERENCE})
                sources.extend({"url": f"https://wago.tools/api/casc/{file_id}?version={BUILD}", "sha256": checksum}
                               for file_id, checksum in REGROWTH_MATERIAL_HASHES.items())
                print(f"{receipt['name']}: {receipt['groupCoverage']:.1%} of the reviewed interior footprint")
            if terrace_rooms_source is not None:
                material_folder = regrowth_source or terrace_rooms_source
                for picture, receipt in terrace_rooms(tables, catalogue, terrace_rooms_source, material_folder, source_rows):
                    charts.append(receipt)
                    archive.writestr(zipfile.ZipInfo(f"instance-room-3001-{receipt['placementId']}.jpg"), picture)
                    print(f"{receipt['name']}: {receipt['groupCoverage']:.1%} of the reviewed interior footprint")
                sources.append({"url": TERRACE_ROOMS_REFERENCE})
                material_records = json.loads(Path(__file__).with_name("ForeverTerraceRoomSources.json").read_bytes())
                known_urls = {entry["url"] for entry in sources}
                for file_id, checksum in material_records["materialFiles"].items():
                    url = f"https://wago.tools/api/casc/{file_id}?version={BUILD}"
                    if url not in known_urls:
                        sources.append({"url": url, "sha256": checksum})
            if illustration_tables is not None:
                illustration_sources = read_tables(illustration_tables, ART_TABLES)
                filenames = micromap_filenames(listfile) if listfile is not None else {}
                for picture, receipt in illustrated_caves(tables, illustration_sources, openmap_caves, storage.read,
                                                           filenames, maps_forever):
                    charts.append(receipt)
                    entry = f"art-{receipt['artId']}" if "artId" in receipt else f"openmap-{receipt['sourceMapId']}"
                    archive.writestr(zipfile.ZipInfo(f"{entry}.jpg"), picture)
                    print(f"{receipt['name']}: painted cave map {entry}")
                sources.extend({"url": f"https://wago.tools/db2/{name}/csv?build={BUILD}", "sha256": checksum}
                               for name, checksum in ART_TABLES.items())
                sources.append({"url": OPENMAP_CAVES, "sha256": OPENMAP_CAVES_HASH})
                if listfile is not None:
                    sources.append({"url": COMMUNITY_LISTFILE, "sha256": COMMUNITY_LISTFILE_HASH})
                if maps_forever is not None:
                    sources.append({"url": MAPS_FOREVER, "sha256": MAPS_FOREVER_HASH})
            if positions:
                sources.append({"url": FOREVER_WORLD_MAP, "sha256": FOREVER_WORLD_MAP_HASH})
            if cave_materials is not None:
                sources.extend({"url": f"https://wago.tools/api/casc/{file_id}?version={BUILD}", "sha256": checksum}
                               for file_id, checksum in MATERIAL_HASHES.items())
            sources.append({"url": ULDAMAN_REFERENCE})
            manifest = {"clientKey": CLIENT, "build": BUILD, "charts": charts, "sources": sources,
                        "addOnReference": ADDON_REFERENCE}
            archive.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")), zipfile.ZIP_DEFLATED)
    finally:
        storage.close()


def prepare_dungeon_sections(library, game, tables_folder, destination, source, dungeon_positions=None):
    tables = read_tables(tables_folder)
    positions = forever_world_map_positions(dungeon_positions) if dungeon_positions else None
    floor_source = dungeon_floor_source(source)
    catalogue = json.loads((VENDOR / "instance-catalog.json").read_bytes())
    storage = MapArchiveStorage(library, game, "wowf", "_forever_", BUILD)
    try:
        bundle = io.BytesIO()
        with zipfile.ZipFile(bundle, "w", zipfile.ZIP_DEFLATED) as archive:
            charts, file_hashes = [], {}

            def read(file_id):
                data = storage.read(file_id)
                file_hashes[file_id] = digest(data)
                return data

            for picture, receipt in placed_dungeon_interiors(tables, catalogue, floor_source, read,
                                                             EXTRA_DUNGEON_MODELS, EXTRA_DUNGEON_SECTIONS, positions):
                receipt["fragment"] |= any("tile" in observation for observation in receipt["groups"])
                receipt["sourceFiles"] = file_hashes
                file_hashes = {}
                charts.append(receipt)
                entry = f"instance-section-{receipt['instanceMapId']}-{receipt['sourceFloor']}.jpg"
                archive.writestr(zipfile.ZipInfo(entry), picture)
                print(f"{receipt['name']}: {receipt['groupCoverage']:.1%} of the reviewed interior footprint")
            sources = [{"url": f"https://wago.tools/db2/{name}/csv?build={BUILD}", "sha256": checksum}
                       for name, checksum in TABLES.items()]
            sources.append({"url": DUNGEON_MAP_FLOORS, "sha256": DUNGEON_MAP_FLOORS_HASH})
            if positions:
                sources.append({"url": FOREVER_WORLD_MAP, "sha256": FOREVER_WORLD_MAP_HASH})
            manifest = {"clientKey": CLIENT, "build": BUILD, "charts": charts, "sources": sources}
            archive.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")))
        destination.write_bytes(bundle.getbuffer())
    finally:
        storage.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("library")
    parser.add_argument("game")
    parser.add_argument("tables", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--illustration-tables", type=Path)
    parser.add_argument("--openmap-caves", type=Path)
    parser.add_argument("--maps-forever", type=Path, help="Pinned Maps Forever cave illustration inventory")
    parser.add_argument("--listfile", type=Path)
    parser.add_argument("--dungeon-map", type=Path)
    parser.add_argument("--dungeon-floor-map", type=Path)
    parser.add_argument("--dungeon-positions", type=Path, help="Pinned Forever Simple World Map archive")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--extra-dungeon-sections", action="store_true")
    mode.add_argument("--approach-map", type=Path)
    mode.add_argument("--shendralas-temple-materials", type=Path, help="Pinned Forever textures for the temple floors")
    mode.add_argument("--farholde-materials", type=Path, help="Pinned Forever textures for Farholde Keep")
    mode.add_argument("--falaath-materials", type=Path, help="Pinned Forever textures for the Falaath Village floors")
    mode.add_argument("--zephras-watch-materials", type=Path, help="Pinned Forever textures for the Zephras Isle quest buildings")
    mode.add_argument("--shendar-materials", type=Path, help="Pinned Forever textures for the Shen'dar hall and secluded house")
    mode.add_argument("--riverglades-floor-materials", type=Path, help="Pinned Forever textures for the Eastwind Shore deck")
    mode.add_argument("--smooth-map-interiors", type=Path, help="Pinned Smooth Map Places.lua for placed interiors")
    mode.add_argument("--darkwhisper-tunnels", type=Path, help="Pinned Palimpsest pack for Darkwhisper Gorge")
    mode.add_argument("--blackrock-floors", type=Path, help="Pinned Palimpsest pack for Blackrock Mountain floors")
    mode.add_argument("--dire-maul-passages", type=Path, help="Pinned Palimpsest pack for Dire Maul courtyard passages")
    mode.add_argument("--reviewed-quest-caves", type=Path, help="Pinned OpenMap CaveMinimap.lua for verified quest caves")
    mode.add_argument("--dalaran-interiors", type=Path, help="Pinned BetterMaps Forever city inventory")
    mode.add_argument("--cavegrinder-rooms", type=Path, help="Pinned Forever Cavegrinder entrance inventory")
    mode.add_argument("--warsong-entrances", action="store_true", help="Update the verified Forever Warsong Gulch entrances")
    mode.add_argument("--regional-terrain", action="store_true", help="Update the additional Forever zone terrain archive")
    mode.add_argument("--landmark-terrain", action="store_true", help="Update the reviewed Forever landmark terrain previews")
    mode.add_argument("--settlement-interior", type=int, choices=sorted({place[0][6] for place in SETTLEMENT_INTERIORS}),
                      help="Update a reviewed Forever settlement interior by outdoor placement ID")
    parser.add_argument("--frontier-map", type=Path)
    parser.add_argument("--openmap-minimap", type=Path)
    parser.add_argument("--cloudemap", "--capital-map", dest="cloudemap", type=Path)
    parser.add_argument("--palimpsest-interiors", type=Path, help="Pinned Forever Palimpsest interiors pack")
    parser.add_argument("--cave-materials", type=Path, help="Pinned native textures for the Dawning Wood lower passage")
    room_materials = parser.add_mutually_exclusive_group()
    room_materials.add_argument("--cave-room-materials", type=Path,
                                help="Pinned Forever textures for reviewed cave rooms with no minimap tile")
    room_materials.add_argument("--mine-materials", type=Path, help="Pinned Forever textures for the Elwynn mine interiors")
    parser.add_argument("--regrowth-source", type=Path, help="Pinned Forever source files for Regrowth Vestibule")
    parser.add_argument("--terrace-rooms-source", type=Path, help="Pinned Forever source files for the other terrace rooms")
    parser.add_argument("--tram-map", type=Path)
    parser.add_argument("--leatrix-cave-map", type=Path)
    parser.add_argument("--barrow-deeps-material", type=Path, help="Pinned Forever texture 127031 for the Winterspring entrance")
    parser.add_argument("--maputils-buildings", type=Path, help="Pinned MapUtils Forever building inventory")
    parser.add_argument("--dalaran-interior-reference", type=Path, help="Include BetterMaps Dalaran in an approach rebuild")
    parser.add_argument("--zephras-inn-material", type=Path, help="Pinned Forever texture 128616 for the Zephras inns")
    args = parser.parse_args()
    if (args.illustration_tables is None) != (args.openmap_caves is None):
        parser.error("--illustration-tables and --openmap-caves are used together")
    if args.listfile is not None and args.openmap_caves is None:
        parser.error("--listfile requires the illustration inputs")
    if args.maps_forever is not None and (args.openmap_caves is None or args.approach_map or args.extra_dungeon_sections):
        parser.error("--maps-forever requires the cave illustration inputs")
    approach_sources = (args.approach_map, args.frontier_map, args.openmap_minimap)
    if (args.approach_map is not None or args.frontier_map is not None) and not all(approach_sources):
        parser.error("--approach-map, --frontier-map and --openmap-minimap are used together")
    if args.palimpsest_interiors is not None and args.extra_dungeon_sections:
        parser.error("--palimpsest-interiors requires the exterior or cave artwork mode")
    if args.cave_materials is not None and (args.approach_map or args.extra_dungeon_sections):
        parser.error("--cave-materials requires the cave artwork mode")
    if (args.cave_room_materials or args.mine_materials) and (args.approach_map or args.extra_dungeon_sections):
        parser.error("Cave room materials require the cave artwork mode")
    if args.regrowth_source is not None and (args.approach_map or args.extra_dungeon_sections):
        parser.error("--regrowth-source requires the cave artwork mode")
    if args.terrace_rooms_source is not None and (args.approach_map or args.extra_dungeon_sections or not args.openmap_minimap):
        parser.error("--terrace-rooms-source requires the cave artwork mode and --openmap-minimap")
    if args.cloudemap is not None and args.extra_dungeon_sections:
        parser.error("--cloudemap cannot be used with --extra-dungeon-sections")
    if args.tram_map is not None and args.approach_map is None:
        parser.error("--tram-map requires --approach-map")
    if args.leatrix_cave_map is not None and args.approach_map is None:
        parser.error("--leatrix-cave-map requires --approach-map")
    if args.barrow_deeps_material is not None and args.leatrix_cave_map is None:
        parser.error("--barrow-deeps-material requires --leatrix-cave-map")
    if args.maputils_buildings is not None and args.approach_map is None:
        parser.error("--maputils-buildings requires --approach-map")
    if args.dalaran_interior_reference is not None and args.approach_map is None:
        parser.error("--dalaran-interior-reference requires --approach-map")
    if args.zephras_inn_material is not None and args.approach_map is None:
        parser.error("--zephras-inn-material requires --approach-map")
    if args.dungeon_positions is not None and (args.approach_map or not (args.extra_dungeon_sections or args.dungeon_map)):
        parser.error("--dungeon-positions requires an instance artwork source")
    if args.approach_map is not None:
        prepare_approaches(args.library, args.game, args.tables, args.output, *approach_sources, args.cloudemap,
                           args.tram_map, args.leatrix_cave_map, args.palimpsest_interiors, args.barrow_deeps_material,
                           args.maputils_buildings, args.zephras_inn_material, args.dalaran_interior_reference)
    elif args.shendralas_temple_materials is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.shendralas_temple_materials,
                              shendralas_temple_floors, "Shen'dralas temple")
    elif args.falaath_materials is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.falaath_materials,
                              falaath_village_floors)
    elif args.zephras_watch_materials is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.zephras_watch_materials,
                              zephras_watch_floors)
    elif args.shendar_materials is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.shendar_materials,
                              shendar_quest_floors)
    elif args.riverglades_floor_materials is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.riverglades_floor_materials,
                              riverglades_quest_floors)
    elif args.smooth_map_interiors is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.smooth_map_interiors,
                              smooth_map_interiors, per_view_sources=True)
    elif args.darkwhisper_tunnels is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.darkwhisper_tunnels,
                              darkwhisper_tunnel_overview)
    elif args.blackrock_floors is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.blackrock_floors,
                              blackrock_mountain_floors, "Blackrock Mountain interior")
    elif args.dire_maul_passages is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.dire_maul_passages,
                              dire_maul_courtyard_overview)
    elif args.reviewed_quest_caves is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, read_openmap_poses(args.reviewed_quest_caves),
                              reviewed_quest_caves, per_view_sources=True)
    elif args.dalaran_interiors is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.dalaran_interiors,
                              dalaran_interiors, per_view_sources=True)
    elif args.cavegrinder_rooms is not None:
        update_placed_artwork(args.library, args.game, args.tables, args.output, args.cavegrinder_rooms,
                              cavegrinder_rooms, per_view_sources=True)
    elif args.warsong_entrances:
        update_placed_artwork(args.library, args.game, args.tables, args.output, None,
                              warsong_entrances, per_view_sources=True)
    elif args.regional_terrain:
        update_placed_artwork(args.library, args.game, args.tables, args.output, REGIONAL_TERRAIN_DETAILS,
                              regional_terrain_artwork, per_view_sources=True, allow_new=True)
    elif args.landmark_terrain:
        update_placed_artwork(args.library, args.game, args.tables, args.output,
                              REVIEWED_LANDMARK_TERRAIN,
                              named_terrain_artwork, per_view_sources=True)
    elif args.settlement_interior is not None:
        settlements = tuple(place for place in SETTLEMENT_INTERIORS if place[0][6] == args.settlement_interior)
        update_placed_artwork(args.library, args.game, args.tables, args.output, settlements,
                              settlement_interiors, per_view_sources=True)
    elif args.farholde_materials is not None:
        update_farholde_materials(args.library, args.game, args.tables, args.output, args.farholde_materials)
    elif args.extra_dungeon_sections:
        if args.dungeon_floor_map is None:
            parser.error("--extra-dungeon-sections requires --dungeon-floor-map")
        prepare_dungeon_sections(args.library, args.game, args.tables, args.output, args.dungeon_floor_map,
                                 args.dungeon_positions)
    else:
        prepare(args.library, args.game, args.tables, args.output, args.illustration_tables, args.openmap_caves,
                args.listfile, args.dungeon_map, args.dungeon_floor_map, args.openmap_minimap, args.cloudemap,
                args.dungeon_positions, args.palimpsest_interiors, args.cave_materials, args.regrowth_source,
                args.terrace_rooms_source, args.mine_materials,
                cave_room_materials=args.cave_room_materials, maps_forever=args.maps_forever)
