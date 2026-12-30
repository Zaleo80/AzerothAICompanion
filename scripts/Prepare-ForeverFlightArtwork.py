"""Prepare the exact-build Forever taxi frames for local artwork previews."""

import argparse
from collections import defaultdict
import csv
import hashlib
import io
import json
from pathlib import Path

from PIL import Image


BUILD = "1.60.1.71619"
TABLE_HASHES = {
    "UiMap": "1f4aac70eaac015b1d2d0ea0faf6e3d7fb2cf7afdf45e5bb6772d9b80a72346b",
    "UiMapArt": "4e41d771db74b6d6135ad695243ca054760cd8c163f6d7496582152908175fb8",
    "UiMapArtStyleLayer": "a8322f8c5c119f6c018ba47f750b42a8ad7f00f0881f4cec8ad36a35285af499",
    "UiMapArtTile": "5e72ffb01f2a54e44d80c40c5cb7ef6724e7c5d0e4cadc84a341227f4e683c74",
    "UiMapAssignment": "79267e8be8034e47daab14350411b3acc0b1f64e86efc9d821a217497254ca0a",
    "UiMapXMapArt": "81092d619701f0b31a3537129ec5667b38630b5291e211034971a1dde05678dc",
}
TILE_HASHES = {
    8033753: "d00dc0048a5a05384832ac61a2b9e5570b7f0664ec3c249081b7e9820100fcf8",
    7961420: "7913cdbbf3ee73e152cc327d98c5faf19dface17e978043ae7d2eacd16e0ca40",
    8128990: "8abd32f4e26a999bd604a08ad787c7b313593f9b690ded481b77c01f4748ead7",
}
VENDOR = Path(__file__).resolve().parents[1] / "vendor" / "maps"


def checked(path, expected):
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"Unexpected digest for {path.name}")
    return data


def prepare(source, output):
    tables, sources = {}, []
    for name, digest in TABLE_HASHES.items():
        path = source / f"{name}.csv"
        data = checked(path, digest)
        tables[name] = list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))
        sources.append({"url": f"https://wago.tools/db2/{name}/csv?build={BUILD}",
                        "sha256": digest, "retrievedAt": int(path.stat().st_mtime)})
    assignments = defaultdict(list)
    for row in tables["UiMapAssignment"]:
        assignments[row["UiMapID"]].append(row["MapID"])
    physical = {key: values[0] for key, values in assignments.items() if len(values) == 1}
    maps = tables["UiMap"]
    charts, images = [], {}
    for row in (item for item in maps if item["System"] == "1"):
        map_id = row["ID"]
        world, = [item for item in maps if item["System"] == "0" and item["Name_lang"] == row["Name_lang"]
                  and item["Type"] == row["Type"] and physical.get(item["ID"]) == physical[map_id]]
        link, = [item for item in tables["UiMapXMapArt"] if item["UiMapID"] == map_id]
        art_id = link["UiMapArtID"]
        art, = [item for item in tables["UiMapArt"] if item["ID"] == art_id]
        style, = [item for item in tables["UiMapArtStyleLayer"] if item["UiMapArtStyleID"] == art["UiMapArtStyleID"]
                  and item["LayerIndex"] == "0"]
        tile, = [item for item in tables["UiMapArtTile"] if item["UiMapArtID"] == art_id and item["LayerIndex"] == "0"]
        if (link["PhaseID"] != "0" or tile["ColIndex"] != "0" or tile["RowIndex"] != "0"
                or any(style[key] != "512" for key in ("LayerWidth", "LayerHeight", "TileWidth", "TileHeight"))):
            raise ValueError(f"Unexpected taxi frame for {map_id}")
        file_id = int(tile["FileDataID"])
        path = source / f"{file_id}.blp"
        raw = checked(path, TILE_HASHES[file_id])
        buffer = io.BytesIO()
        with Image.open(io.BytesIO(raw)) as image:
            if image.format != "BLP" or image.size != (512, 512) or image.convert("RGBA").getchannel("A").getextrema() != (255, 255):
                raise ValueError(f"Unexpected taxi artwork for {map_id}")
            image.convert("RGB").save(buffer, "JPEG", quality=94)
        jpeg = buffer.getvalue()
        charts.append({"worldMapId": int(world["ID"]), "mapId": int(map_id), "artId": int(art_id),
                       "sha256": hashlib.sha256(jpeg).hexdigest(), "name": row["Name_lang"],
                       "source": {"url": f"casc://wowf/{BUILD}/file/{file_id}", "fileId": file_id,
                                  "sha256": TILE_HASHES[file_id], "retrievedAt": int(path.stat().st_mtime)}})
        images[map_id] = jpeg

    output.mkdir(parents=True, exist_ok=True)
    for map_id, jpeg in images.items():
        (output / f"{map_id}.jpg").write_bytes(jpeg)
    version, build = BUILD.rsplit(".", 1)
    manifest = {"clientKey": f"Forever/{version}/{build}", "charts": charts, "sources": sources}
    (output / "flight-artwork.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Prepared {len(charts)} flight maps for {manifest['clientKey']}.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--output", type=Path, default=VENDOR)
    args = parser.parse_args()
    prepare(args.source, args.output)
