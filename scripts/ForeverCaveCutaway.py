"""Render the verified lower passage whose native minimap tile shows its cap."""

import hashlib
import io
from math import ceil
import struct

from PIL import Image

from ModelArtworkRaster import rasterize
from RetailTerrainChunks import chunks


MATERIAL_HASHES = {
    127090: "25055ed24c3368680bf5f45a9ba4c6b987e9eab206920626d5e497722a166c59",
    127730: "8079ee8fc6a5a7a30e7bd36185de6f3e4d4680cacd667b882dee8437bf1a2545",
    127809: "ef55a2f6ac0b4bfbcfb47d18c8d09b1b654672b51a2e47ed5e1c280d1807863e",
    127704: "fc0df38024f3f839fd728e7a57a6b5a7a9606c97e2656f0fc06b5fc0fdd1e80b",
    130239: "8f3e4a5493f417bfea2028ec9ff3d3b59b370967081365c067aec6ac1d67ada3",
}
MODEL_HASHES = {
    110616: "107eaddceeea5c7914cbc135920d0c41778bb5f140b26f0d1d43e5719e33395b",
    110621: "3ebc2b5aee229b800c6aa87297dc7f099cf9e9dc6285fdfabc34d73539d9cc44",
    214491: "618c49ea8eb27eb6f614d4b2ff88463b90f84749d4a433f16b618ec645f538a7",
}


def dawning_wood_cutaway(root, group, read):
    for file_id, expected in MODEL_HASHES.items():
        if hashlib.sha256(read(file_id)).hexdigest() != expected:
            raise ValueError(f"Unverified Dawning Wood source {file_id}")

    _, bounds, raw, _ = group
    geometry = chunks(raw[68:])
    vertices = tuple(struct.iter_unpack("<3f", geometry["MOVT"][0]))
    uv = tuple(struct.iter_unpack("<2f", geometry["MOTV"][0]))
    triangles = struct.iter_unpack("<3H", geometry["MOVI"][0])
    original_flags, = geometry["MOPY"]
    face_flags = bytearray(original_flags)
    materials, = root["MOMT"]
    textures = {}
    left, bottom, _, right, top, _ = bounds
    width, height = ceil(2 * (right - left)), ceil(2 * (top - bottom))
    image = Image.new("RGBA", (width, height))
    depth = [float("-inf")] * (width * height)
    frame_top = bottom + (height - 1) / 2
    projected = [(2 * (x - left), 2 * (frame_top - y), z) for x, y, z in vertices]

    for index, (triangle, (flags, material)) in enumerate(
            zip(triangles, struct.iter_unpack("<BB", original_flags), strict=True)):
        if not flags & 32 or material in (28, 255):
            # Material 28 is the pinned upper cap above both passage portals.
            face_flags[2 * index] &= ~32
            continue
        if material not in textures:
            material_flags, shader, blend, file_id = struct.unpack_from("<4I", materials, material * 64)
            if shader != 0 or blend != 0 or file_id not in MATERIAL_HASHES:
                raise ValueError(f"Unverified Dawning Wood material {material}")
            data = read(file_id)
            if hashlib.sha256(data).hexdigest() != MATERIAL_HASHES[file_id]:
                raise ValueError(f"Unverified Dawning Wood texture {file_id}")
            with Image.open(io.BytesIO(data)) as texture:
                textures[material] = (material_flags, texture.convert("RGBA"))
        material_flags, texture = textures[material]
        if not rasterize(image, depth, [projected[i] for i in triangle], [uv[i] for i in triangle],
                         texture, material_flags):
            face_flags[2 * index] &= ~32

    portal_vertices = tuple(struct.iter_unpack("<3f", root["MOPV"][0]))
    portals = tuple(struct.iter_unpack("<HH4f", root["MOPT"][0]))
    visible = image.getchannel("A")
    for portal in (5, 6):
        start, count, *_ = portals[portal]
        vertices = portal_vertices[start:start + count]
        x = round(2 * (sum(v[0] for v in vertices) / count - left))
        y = round(2 * (frame_top - sum(v[1] for v in vertices) / count))
        if not visible.crop((x - 4, y - 4, x + 5, y + 5)).getbbox():
            raise ValueError(f"Dawning Wood passage misses portal {portal}")

    header = b"YPOM" + struct.pack("<I", len(original_flags))
    match = header + original_flags
    if raw.count(match) != 1:
        raise ValueError("Unexpected Dawning Wood face flags")
    return (group[0], bounds, raw.replace(match, header + bytes(face_flags), 1), image)

