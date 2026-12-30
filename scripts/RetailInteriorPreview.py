"""Render independently verified room sections without an outdoor frame."""

import math

from PIL import Image, ImageDraw, ImageFont


def room_canvas(groups):
    left = math.floor(2 * min(group["bounds"][0] for group, _ in groups))
    top = math.ceil(2 * max(group["bounds"][4] for group, _ in groups))
    size = (math.ceil(2 * max(group["bounds"][3] for group, _ in groups)) - left,
            top - math.floor(2 * min(group["bounds"][1] for group, _ in groups)))
    if not all(0 < edge <= 2048 for edge in size):
        raise ValueError("Oversized scenario interior panel")
    composition = Image.new("RGBA", size)
    for group, panel in sorted(groups, key=lambda entry: entry[0]["bounds"][2]):
        x, y = group["bounds"][:2]
        affine = (1, 0, left - 2 * x, 0, 1, 2 * y + panel.height - top)
        composition.alpha_composite(panel.transform(size, Image.Transform.AFFINE, affine, Image.Resampling.BICUBIC))
    return composition


def render_sections(sections):
    picture = Image.new("RGB", (1002, 690), (24, 26, 28))
    draw = ImageDraw.Draw(picture)
    font = ImageFont.load_default(size=17)
    for index, (title, groups) in enumerate(sections):
        composition = room_canvas(groups)
        composition.thumbnail((481, 646), Image.Resampling.LANCZOS)
        start = index * 501
        picture.paste(composition, (start + (501 - composition.width) // 2, 35), composition.getchannel("A"))
        draw.text((start + 10, 7), title, font=font, fill=(232, 223, 204))
    return picture
