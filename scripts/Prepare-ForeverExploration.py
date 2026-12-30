"""Prepare the missing Forever Zul'Gurub exploration tile for Stranglethorn Vale."""

import argparse
import hashlib
import io
import json
from pathlib import Path
import runpy
import zipfile

from PIL import Image

from MapArchiveStorage import MapArchiveStorage


BUILD = "1.60.1.71619"
MAP = 1434
ART = 2160
OVERLAY = 5252
FILE_ID = 2213196
TILE_HASH = "e72105e55cd89131f0f9001083ea5ea14a9fa5d24dd165a1fdf1457f0d375058"
BASE_HASHES = [
    "92a7cb2e62a436a606ad1c4f51098064ed75062cce61980d44e1273894b5acfd",
    "56a0148f83be0d7cc4ab48692cbd005ead40c31a15520832191a855e25f77e4d",
]
NAME_SOURCE = {
    "url": "https://github.com/wowdev/wow-listfile",
    "snapshot": "listfile-archive.zip",
    "sha256": "FAD77619D2923ED7D4743B658F4EBB00945667C75A91B12B4555F289DB2C9CBE",
    "filename": "Interface/WorldMap/Stranglethorn/ZulGurub1.blp",
}


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def prepare(library, game, source, output):
    read_tables = runpy.run_path(str(Path(__file__).with_name("Prepare-ForeverBattlegroundMaps.py")))["read_artwork_tables"]
    tables, table_sources = read_tables(source)
    link, = [row for row in tables["UiMapXMapArt"] if row["UiMapID"] == str(MAP)]
    overlay, = [row for row in tables["WorldMapOverlay"] if row["ID"] == str(OVERLAY)]
    art, = [row for row in tables["UiMapArt"] if row["ID"] == str(ART)]
    style, = [row for row in tables["UiMapArtStyleLayer"]
              if row["UiMapArtStyleID"] == art["UiMapArtStyleID"] and row["LayerIndex"] == "0"]
    width, height = (int(style[key]) for key in ("LayerWidth", "LayerHeight"))
    x, y = (int(overlay[key]) for key in ("OffsetX", "OffsetY"))
    if ((link["UiMapArtID"], link["PhaseID"]) != (str(ART), "0")
            or (overlay["UiMapArtID"], overlay["PlayerConditionID"], overlay["Flags"], overlay["AreaID_0"])
            != (str(ART), "0", "4", "19")
            or (width, height, x, y) != (1002, 668, 483, 8)
            or (overlay["TextureWidth"], overlay["TextureHeight"]) != ("256", "256")
            or any(row["WorldMapOverlayID"] == str(OVERLAY) for row in tables["WorldMapOverlayTile"])):
        raise ValueError("Unexpected Stranglethorn Vale exploration frame")

    game_files = MapArchiveStorage(library, game, "wowf", "_forever_", BUILD)
    try:
        raw = game_files.read(FILE_ID)
    finally:
        game_files.close()
    if digest(raw) != TILE_HASH:
        raise ValueError("Unverified Zul'Gurub texture")
    encoded = io.BytesIO()
    with Image.open(io.BytesIO(raw)) as tile:
        if tile.format != "BLP" or tile.size != (256, 256):
            raise ValueError("Unexpected Zul'Gurub texture dimensions")
        tile.convert("RGBA").save(encoded, "PNG", optimize=True)
    pixels = encoded.getvalue()
    receipt = {"mapId": MAP, "artId": ART, "overlayId": OVERLAY, "build": BUILD, "baseHashes": BASE_HASHES,
               "frameWidth": width, "frameHeight": height, "x": x, "y": y, "sha256": digest(pixels),
               "nativeSource": {"url": f"casc://wowf/{BUILD}/file/{FILE_ID}", "sha256": TILE_HASH},
               "filenameSource": NAME_SOURCE, "tables": table_sources}

    with zipfile.ZipFile(output, "w") as archive:
        archive.writestr(zipfile.ZipInfo(f"{MAP}.json"), json.dumps(receipt), zipfile.ZIP_DEFLATED)
        archive.writestr(zipfile.ZipInfo(f"{MAP}.png"), pixels)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("library")
    parser.add_argument("game")
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    prepare(args.library, args.game, args.source, args.output)
