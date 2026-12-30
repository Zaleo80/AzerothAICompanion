"""Prepare the Prismatic Talus diagram from its exact Forever minimap textures."""

import argparse
import csv
from functools import partial
import hashlib
import io
import json
import math
from pathlib import Path
import struct

from PIL import Image, ImageChops, ImageDraw

from ModelArtworkRaster import render_opaque_model_floor
from RetailTerrainChunks import chunks


BUILD = "1.60.1.71619"
CLIENT = "Forever/1.60.1/71619"
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"
INTERIOR_GROUP = 0x2000
DIGESTS = {
    "Map.csv": "ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887",
    "WMOAreaTable.csv": "7c7d993af2639e903e429613e260b5871a99262d7777dc0cfc8063f695fd71f2",
    "WmoMinimapTexture.csv": "0f4180245b26bf881b06f4f7d16e46e3c21b9d3cab979e1cc39dd568a75c928f",
    "7278158.wdt": "25ad5ee93cc048e44c537697e0bbe0d36434727496e6c36dca17e33d1b8d639d",
    "7352900.adt": "d18a402b05ab0fe83d4aeb009500a3301b3446a5245f4668ce26455be0a82f9b",
    "111119.wmo": "a81ae4114a5cecf7ebe5c0574bb1984dc423b77b8c5b3b814f2ef75dcd3b8f99",
    "111120.wmo": "1b5557e1d8eaca212f976ab164f8fdbd5b6d915ab99700d407d65907946cecc3",
    "111121.wmo": "c33e322bbc1cbdca591c3ddc64bebdfd28eaf29953016e04217b3ec29fdf4249",
    "111122.wmo": "c60a97d13164ff06515c54423e5aef8b362e31cb3630bf6ae3c2d766cf774533",
    "111123.wmo": "6459a2dd8b05de28596d7e1b1d80c1ae8e552d79345d8dde25cde6c9fc7b3fe6",
    "111124.wmo": "e56c89ccd0f0a41a66d3de45b4bfc37e125c3a186920de27b0b28007e5078ca1",
    "111125.wmo": "b2fd9597e1b76922858c0294d2477a586aaecbb1fd2a5e799381959c778cf257",
    "111126.wmo": "3d191da85b30f6cbeffbf40617c39b15be7c6157d2e44a469f18760325c97c90",
    "111127.wmo": "9d7faaf1b2ac9da44d3053386adf2d6644ebe8b7bba8249621323172ee4cc0b2",
    "214984.blp": "cee2bc567909f58e688ccb94881e90011fa10f710eec888bfe0ac06bba7c963e",
    "214985.blp": "e1f633abfa96d23e49d9a078a76b25bb33652d9333693d1263fed41f1b896216",
    "214986.blp": "022d3dd66e2beca8a3a7372c1e14a1afa6a09bc9dbccfc989d39f9123b55fe4c",
    "214987.blp": "913e61257062cfbc979a45c3fd57c1063711dc2435be334401512197dae313ea",
    "214988.blp": "4af139f4527cae5f45e1ca611039986fe12a5e5fbdac184be7b2ee01a56c9a98",
    "214989.blp": "a1ffa869831fd7f97664947084358e64f3b4225fde069bbb8ae7fb5ead39612b",
    "214990.blp": "3b642f32c1632f1606b22471ffbfdab75073309ca007da7f143e8a77b90a0b3a",
}


EXTERIOR_MATERIALS = {
    128486: "e132e8552850a25fa32546f3edcceb2558a80f93da5f631e271d4bc97507d492",
    128488: "03cf2c850225abdac27d0139836b87bb5e68d9cdecd2518d7bfa0ed8fc53e699",
    128489: "a6c6c0913a11e4b6a81026e86d13823aaf987295cb654f7134f1af1f2b4c2ae1",
    128501: "ad38033504f44380c54941bb60997327b5fb76f541dab143e82583b44875ef20",
    128502: "e81c371d1ec4243785484508b66dc349d0fe3787eec43b6df5fa74feb8548f50",
    128503: "c140c46b490c572df802b4f3aa6732ad6e0b3505ea3483818313df253e4f07d2",
    128504: "1d391d51275fa799f4b7abf70ab190ac9cbf968c480dc8c024dcae59440740fa",
    128505: "5e59b5c79933ef094579eafa1e99a86144a5cf8501bb09e467b8eb257eaa8a06",
    128508: "1e6cd07e9a398ea5c2264d2ae1a06cba35b943c332949855cf3f8636ce6779c9",
    128509: "65199853c56ab8a0996174aad5d06bb44378caf6d8054708959b688024ee105b",
    128510: "4118698dca8b8cd03df527ec1ef0aef22053a47266c7bd9a9ed110e23014af1b",
}


def checked(path):
    raw = path.read_bytes()
    if hashlib.sha256(raw).hexdigest() != DIGESTS[path.name]:
        raise ValueError(f"Unverified Forever source {path.name}")
    return raw


def table(path):
    return list(csv.DictReader(io.StringIO(checked(path).decode("utf-8-sig"))))


def silhouette(raw, size, left, top, *, rendered_faces_only=False, project=None):
    # Compare visible native texture pixels against the placed model's own geometry.
    # Geometry is used for scale validation and is never rendered into the diagram.
    geometry = chunks(raw[68:])
    if project is None:
        def project(x, y):
            return 2 * (x - left), 2 * (top - y)
    vertices = [project(x, y) for x, y, _ in struct.iter_unpack("<3f", geometry["MOVT"][0])]
    mask = Image.new("1", size)
    painter = ImageDraw.Draw(mask)
    triangles = struct.iter_unpack("<3H", geometry["MOVI"][0])
    if rendered_faces_only:
        format, records, absent = ("<HH", "MPY2", 65535) if "MPY2" in geometry else ("<BB", "MOPY", 255)
        face_materials, = geometry.get(records, (b"",))
        if len(face_materials) != len(geometry["MOVI"][0]) // 6 * struct.calcsize(format):
            raise ValueError("Missing material flags for the rendered cave footprint")
        materials = struct.iter_unpack(format, face_materials)
        triangles = (triangle for triangle, (flags, material) in zip(triangles, materials, strict=True)
                     if flags & 0x20 and material != absent)
    for triangle in triangles:
        painter.polygon([vertices[index] for index in triangle], fill=255)
    return mask


def opacity(image):
    return image.getchannel("A").point(lambda value: 255 if value > 64 else 0).convert("1")


def render(groups, yaw, *, omit_misaligned=False, rendered_faces_only=False, minimum_coverage=.8,
           complete_artwork=None, partial_tile_groups=(), register_legacy_tiles=False):
    left = min(bounds[0] for _, bounds, _, _ in groups)
    right = max(bounds[3] for _, bounds, _, _ in groups)
    bottom = min(bounds[1] for _, bounds, _, _ in groups)
    top = max(bounds[4] for _, bounds, _, _ in groups)
    canvas = Image.new("RGBA", (math.ceil(2 * (right - left)), math.ceil(2 * (top - bottom))))
    partial_canvas = Image.new("RGBA", canvas.size) if partial_tile_groups or register_legacy_tiles else None
    model = Image.new("1", canvas.size)
    observations = []
    for group_id, bounds, raw, image in sorted(groups, key=lambda group: group[1][2] + group[1][5]):
        footprint = silhouette(raw, canvas.size, left, top, rendered_faces_only=rendered_faces_only)
        model = ImageChops.logical_or(model, footprint)
        if image is None:
            observations.append({"groupId": group_id, "tile": "not published"})
            continue
        expected = silhouette(raw, image.size, bounds[0], bounds[1] + (image.height - 1) / 2,
                              rendered_faces_only=rendered_faces_only)
        actual = opacity(image)
        common = ImageChops.logical_and(expected, actual).histogram()[255]
        union = ImageChops.logical_or(expected, actual).histogram()[255]
        evidence = {"groupId": group_id}
        use_partial_tile = group_id in partial_tile_groups
        if register_legacy_tiles and union and common / union < .85:
            # Some legacy tiles start one pixel below their geometry in the native tile grid.
            aligned = Image.new("RGBA", image.size)
            aligned.paste(image, (0, -1))
            aligned_opacity = opacity(aligned)
            painted = actual.histogram()[255]
            aligned_common = ImageChops.logical_and(expected, aligned_opacity).histogram()[255]
            expected_pixels = expected.histogram()[255]
            if (painted and aligned_opacity.histogram()[255] == painted and aligned_common > common and
                    aligned_common >= .99 * painted and aligned_common >= .5 * expected_pixels):
                image, actual, common = aligned, aligned_opacity, aligned_common
                union = expected_pixels + painted - common
                use_partial_tile = True
                evidence["registeredTileOffset"] = (0, -1)
        position = (round(2 * (bounds[0] - left)), round(2 * (top - bounds[1])) - image.height)
        if not union or common / union < .85:
            if use_partial_tile:
                painted = actual.histogram()[255]
                if not painted or common / painted < .97:
                    raise ValueError(f"Partial texture falls outside the verified group {group_id}")
                clipped = image.copy()
                clipped.putalpha(ImageChops.multiply(clipped.getchannel("A"), expected.convert("L")))
                partial_canvas.alpha_composite(clipped, position)
                observations.append(evidence | {"tile": "verified partial original texture",
                                     "texturePixels": painted, "verifiedPixels": common,
                                     "silhouettePixels": expected.histogram()[255]})
                continue
            if not omit_misaligned:
                raise ValueError(f"Group {group_id} disagrees with the verified texture scale")
            observations.append({"groupId": group_id, "tile": "texture disagrees with model footprint"})
            continue
        observations.append(evidence | {"silhouetteOverlap": round(common / union, 3)})
        canvas.alpha_composite(image, position)
    if partial_canvas is not None:
        canvas = Image.alpha_composite(partial_canvas, canvas)
    if complete_artwork is not None:
        canvas = complete_artwork(canvas, model, left, top)
    model_pixels = model.histogram()[255]
    covered = ImageChops.logical_and(model, opacity(canvas)).histogram()[255] / model_pixels if model_pixels else 0
    if covered < minimum_coverage:
        raise ValueError("Insufficient supported cave coverage")
    canvas = canvas.rotate(yaw - 90, Image.Resampling.BICUBIC, expand=True)
    return encode_diagram(canvas), observations, round(covered, 3)


def encode_diagram(canvas):
    canvas = canvas.crop(canvas.getchannel("A").getbbox())
    scale = min(890 / canvas.width, 570 / canvas.height)
    canvas = canvas.resize((round(canvas.width * scale), round(canvas.height * scale)), Image.Resampling.LANCZOS)
    frame = Image.new("RGBA", (1002, 668), (22, 26, 29, 255))
    frame.alpha_composite(canvas, ((1002 - canvas.width) // 2, (668 - canvas.height) // 2))
    output = io.BytesIO()
    frame.convert("RGB").save(output, "JPEG", quality=94)
    return output.getvalue()


def complete_talus_exterior(original, model, left, top, *, root, group, material_directory):
    def read_texture(file_id):
        data = (material_directory / f"{file_id}.blp").read_bytes()
        if hashlib.sha256(data).hexdigest() != EXTERIOR_MATERIALS.get(file_id):
            raise ValueError(f"Unexpected Prismatic Talus exterior texture {file_id}")
        return data

    def project(x, y):
        return 2 * (x - left), 2 * (top - y)

    exterior, materials = render_opaque_model_floor(root, [group], project, original.size, read_texture)
    if materials != EXTERIOR_MATERIALS.keys():
        raise ValueError("Unexpected Prismatic Talus exterior material inventory")
    footprint = silhouette(group, original.size, left, top)
    exterior.putalpha(ImageChops.multiply(exterior.getchannel("A"), footprint.convert("L")))
    completed = Image.alpha_composite(exterior, original)
    before = ImageChops.logical_and(model, opacity(original)).histogram()[255]
    after = ImageChops.logical_and(model, opacity(completed)).histogram()[255]
    if (before, after, model.histogram()[255]) != (22900, 27741, 28533):
        raise ValueError("Unexpected Prismatic Talus model coverage")
    return completed


def prepare(folder, map_table, output, exterior_material_directory=None):
    identity, = (row for row in table(map_table) if row["ID"] == "3001")
    area = [row for row in table(folder.parent / "WMOAreaTable.csv") if row["WMOID"] == "4015" and row["NameSetID"] == "1"]
    named, = (row for row in area if row["WMOGroupID"] == "-1" and row["AreaName_lang"] == "Prismatic Talus")
    if identity["InstanceType"] != "1" or int(identity["WdtFileDataID"]) != 7278158:
        raise ValueError("Unexpected Shaper's Terrace map identity")
    maid, = chunks(checked(folder / "7278158.wdt"))["MAID"]
    if 7352900 not in struct.unpack_from("<3I", maid, (43 * 64 + 35) * 32)[1:]:
        raise ValueError("The cave placement tile is absent from the source world")
    placement, = (record for block in chunks(checked(folder / "7352900.adt"))["MODF"]
                  for record in struct.iter_unpack("<II12f4H", block) if record[:2] == (111119, 67519823))
    if placement[5] != 0 or placement[7] != 0 or placement[-2:] != (1, 1024):
        raise ValueError("The placed cave does not use the Prismatic Talus name set at native scale")
    root = chunks(checked(folder / "111119.wmo"))
    if struct.unpack_from("<I", root["MOHD"][0], 32)[0] != 4015:
        raise ValueError("Unexpected root model")
    texture_rows = {int(row["GroupNum"]): row for row in table(folder.parent / "WmoMinimapTexture.csv") if row["WMOID"] == "4015"}
    groups = []
    interiors = []
    group_flags = [struct.unpack_from("<I", root["MOGI"][0], offset)[0]
                   for offset in range(0, len(root["MOGI"][0]), 32)]
    files = [file_id for file_id, in struct.iter_unpack("<I", root["GFID"][0])]
    for number, (file_id, flags) in enumerate(zip(files, group_flags, strict=True)):
        raw, = chunks(checked(folder / f"{file_id}.wmo"))["MOGP"]
        group_id, = struct.unpack_from("<I", raw, 56)
        header_flags, = struct.unpack_from("<I", raw, 8)
        if (flags ^ header_flags) & INTERIOR_GROUP:
            raise ValueError(f"Conflicting interior flags for group {group_id}")
        bounds = struct.unpack_from("<6f", raw, 12)
        texture = texture_rows.get(number)
        image = None
        if texture:
            if texture["BlockX"] != "0" or texture["BlockY"] != "0":
                raise ValueError("Unexpected tile origin")
            with Image.open(io.BytesIO(checked(folder / f"{texture['FileDataID']}.blp"))) as tile:
                if tile.format != "BLP":
                    raise ValueError("Unexpected minimap format")
                image = tile.convert("RGBA")
        group = (group_id, bounds, raw, image)
        groups.append(group)
        if flags & INTERIOR_GROUP:
            interiors.append(group)
    if {group[0] for group in groups} != {int(row["WMOGroupID"]) for row in area if row is not named}:
        raise ValueError("Model groups do not match the Prismatic Talus name set")
    complete_artwork = None
    if exterior_material_directory is not None:
        group, = (raw for group_id, _, raw, image in groups if group_id == 18879 and image is None)
        complete_artwork = partial(complete_talus_exterior, root=root, group=group,
                                   material_directory=exterior_material_directory)
    jpeg, observations, coverage = render(groups, placement[6], complete_artwork=complete_artwork)
    if complete_artwork is not None and hashlib.sha256(jpeg).hexdigest() != (
            "bf3307fde8a52d4a5be5a7159e63aba3583e1f5559748c26d87dcde457e0b8d5"):
        raise ValueError("Unexpected complete Prismatic Talus image")
    if not interiors or any(image is None for _, _, _, image in interiors):
        raise ValueError("Missing a published Prismatic Talus interior minimap")
    _, _, interior_coverage = render(interiors, placement[6], minimum_coverage=.95)
    interior_ids = {group[0] for group in interiors}
    for observation in observations:
        observation["interior"] = observation["groupId"] in interior_ids

    slug, number = "shapers-terrace", 2
    map_id = 1_000_000_000 + int.from_bytes(hashlib.sha256(f"{slug}:{number}".encode()).digest()[:4], "big") % 900_000_000
    sources = [{"url": f"https://wago.tools/db2/{Path(name).stem}/csv?build={BUILD}", "sha256": DIGESTS[name]}
               for name in ("Map.csv", "WMOAreaTable.csv", "WmoMinimapTexture.csv")]
    raw_sources = [{"url": f"https://wago.tools/api/casc/{Path(name).stem}?version={BUILD}", "sha256": digest}
                   for name, digest in DIGESTS.items() if not name.endswith(".csv")]
    reference = {
        "id": map_id, "name": f"Dungeon · {identity['MapName_lang']} — {named['AreaName_lang']}",
        "sourceUrl": sources[1]["url"], "imageSource": sources[2]["url"],
        "artSha256": hashlib.sha256(jpeg).hexdigest(), "points": [],
        "instance": {"slug": slug, "name": identity["MapName_lang"], "kind": "Dungeon", "gameMapId": 3001,
                     "parentMapId": 1449, "floor": number, "floorName": named["AreaName_lang"],
                     "clientKey": CLIENT, "sourceBuild": BUILD},
    }
    manifest = {"maps": [reference], "sources": sources, "rawSources": raw_sources, "reviewedOn": "2026-12-28",
                "addOnReference": "https://www.curseforge.com/wow/addons/openmap/files/9606381",
                "placement": list(placement), "groups": observations, "partial": False,
                "modelSilhouetteCoverage": coverage, "interiorSilhouetteCoverage": interior_coverage}
    if complete_artwork is not None:
        raw_sources.extend({"url": f"https://wago.tools/api/casc/{file_id}?version={BUILD}", "sha256": checksum}
                           for file_id, checksum in EXTERIOR_MATERIALS.items())
        manifest["exteriorMaterialArtwork"] = {"groupId": 18879, "recoveredPixels": 4841,
                                               "footprintPixels": 28533, "textureFileIds": sorted(EXTERIOR_MATERIALS)}
    (output / f"{map_id}.jpg").write_bytes(jpeg)
    (output / "native-instance-floors.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n",
                                                        encoding="utf-8", newline="\n")
    print(f"Prepared {named['AreaName_lang']} with {interior_coverage:.1%} interior silhouette coverage "
          f"({coverage:.1%} including exterior geometry).")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("map_table", type=Path)
    parser.add_argument("--output", type=Path, default=VENDOR)
    parser.add_argument("--exterior-materials", type=Path)
    args = parser.parse_args()
    prepare(args.source, args.map_table, args.output, args.exterior_materials)
