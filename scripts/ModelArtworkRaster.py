"""Sample a texture on depth-tested triangles for offline map artwork."""

import io
from math import ceil, floor, prod
import struct

from PIL import Image

from RetailTerrainChunks import chunks


def address(coordinate, span, clamp):
    pixel = floor(coordinate * span)
    return min(span - 1, max(pixel, 0)) if clamp else pixel % span


def rasterize(image, depth, points, uv, texture, flags, surface_sample=None):
    (x0, y0, z0), (x1, y1, z1), (x2, y2, z2) = points
    determinant = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
    if determinant >= -0.00001:
        return False

    pixels = image.load()
    samples = texture.load() if texture is not None else None
    for row in range(max(0, floor(min(y0, y1, y2))), min(image.height, ceil(max(y0, y1, y2)))):
        y = row + .5 - y2
        for column in range(max(0, floor(min(x0, x1, x2))), min(image.width, ceil(max(x0, x1, x2)))):
            x = column + .5 - x2
            a = ((y1 - y2) * x + (x2 - x1) * y) / determinant
            b = ((y2 - y0) * x + (x0 - x2) * y) / determinant
            c = 1 - a - b
            if min(a, b, c) < -0.00001:
                continue
            height = a * z0 + b * z1 + c * z2
            offset = row * image.width + column
            if height <= depth[offset]:
                continue
            if surface_sample is None:
                u = a * uv[0][0] + b * uv[1][0] + c * uv[2][0]
                v = a * uv[0][1] + b * uv[1][1] + c * uv[2][1]
                pixels[column, row] = samples[address(u, texture.width, flags & 64),
                                              address(v, texture.height, flags & 128)]
            else:
                pixels[column, row] = surface_sample(a, b, c)
            depth[offset] = height
    return True


def render_opaque_model_floor(root, groups, project, size, read_texture, *, elevation=None):
    image = Image.new("RGBA", size)
    depth = [float("-inf")] * prod(size)
    materials, = root["MOMT"]
    textures = {}
    for group in groups:
        mesh = chunks(group[68:])
        indices = struct.iter_unpack("<3H", mesh["MOVI"][0])
        if "MPY2" in mesh:
            records = struct.iter_unpack("<HH", mesh["MPY2"][0])
        else:
            records = struct.iter_unpack("<BB", mesh["MOPY"][0])
        points = [(*project(x, y), z) for x, y, z in struct.iter_unpack("<3f", mesh["MOVT"][0])]
        uv = list(struct.iter_unpack("<2f", mesh["MOTV"][0]))
        for corners, (flags, number) in zip(indices, records, strict=True):
            if not flags & 32 or number in (255, 65535):
                continue
            first, second, third = vertices = [points[index] for index in corners]
            if elevation is not None and not all(elevation[0] <= point[2] <= elevation[1] for point in vertices):
                continue
            if ((second[0] - first[0]) * (third[1] - first[1]) -
                    (second[1] - first[1]) * (third[0] - first[0])) >= -.00001:
                continue
            flags, _, blend, file_id = struct.unpack_from("<4I", materials, number * 64)
            if blend != 0 or not file_id:
                continue
            if file_id not in textures:
                with Image.open(io.BytesIO(read_texture(file_id))) as texture:
                    textures[file_id] = texture.convert("RGBA")
            rasterize(image, depth, vertices, [uv[index] for index in corners], textures[file_id], flags)
    return image, set(textures)


def render_layered_model_floor(root, group, project, size, read_texture, elevation):
    """Draw the original four diffuse layers of a reviewed shader-23 cutaway."""
    image = Image.new("RGBA", size)
    depth = [float("-inf")] * prod(size)
    materials, = root["MOMT"]
    mesh = chunks(group[68:])
    faces = struct.iter_unpack("<3H", mesh["MOVI"][0])
    records = struct.iter_unpack("<HH", mesh["MPY2"][0])
    vertices = [(*project(x, y), z) for x, y, z in struct.iter_unpack("<3f", mesh["MOVT"][0])]
    uv_sets = [list(struct.iter_unpack("<2f", layer)) for layer in mesh["MOTV"]]
    weights = [(r / 255, g / 255, b / 255) for b, g, r, _ in struct.iter_unpack("<4B", mesh["MOC2"][0])]
    if len(uv_sets) != 4 or any(len(layer) != len(vertices) for layer in [*uv_sets, weights]):
        raise ValueError("Incomplete layered model attributes")
    textures, surfaces = {}, {}

    def texture(file_id):
        if file_id not in textures:
            with Image.open(io.BytesIO(read_texture(file_id))) as asset:
                image = asset.convert("RGBA")
            textures[file_id] = (image.load(), *image.size)
        return textures[file_id]

    for face, (flags, number) in zip(faces, records, strict=True):
        if not flags & 32 or number == 65535:
            continue
        points = [vertices[index] for index in face]
        if not all(elevation[0] <= point[2] <= elevation[1] for point in points):
            continue
        if number not in surfaces:
            material = struct.unpack_from("<16I", materials, number * 64)
            if material[:3] != (0, 23, 0) or not all(material[k] for k in (6, 9, 10, 11, 12, 13, 14, 15)):
                raise ValueError("Unreviewed layered material")
            surfaces[number] = [(texture(material[layer]), texture(material[height]))
                                for layer, height in zip((6, 9, 10, 11), (12, 13, 14, 15), strict=True)]
        layers = surfaces[number]
        uv = [[layer[index] for index in face] for layer in uv_sets]
        w = [weights[index] for index in face]

        def sample(a, b, c):
            base = [a * w[0][i] + b * w[1][i] + c * w[2][i] for i in range(3)]
            base.append(max(0.0, 1 - sum(base)))
            weighted, colours = [], []
            for i, ((diffuse, width, height), (mask, mw, mh)) in enumerate(layers):
                u, v = (a * uv[i][0][axis] + b * uv[i][1][axis] + c * uv[i][2][axis] for axis in (0, 1))
                colours.append(diffuse[address(u, width, False), address(v, height, False)])
                weighted.append(base[i] * max(.004, mask[address(u, mw, False), address(v, mh, False)][3] / 255))
            strongest = max(weighted)
            adjusted = [max(0.0, 1 - strongest + weight) * weight for weight in weighted]
            total = max(sum(adjusted), 1e-6)
            return (*[round(sum(weight * color[channel] for weight, color in zip(adjusted, colours, strict=True)) / total)
                      for channel in range(3)], 255)

        rasterize(image, depth, points, None, None, 0, surface_sample=sample)
    return image, depth, set(textures)
