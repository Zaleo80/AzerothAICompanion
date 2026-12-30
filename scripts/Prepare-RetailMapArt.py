"""Prepare and audit the pinned Retail base layers. Development only, no game writes."""
import argparse
from collections import defaultdict
import csv
import hashlib
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import zipfile

from RetailTerrainSource import BUILD, Mainline

ROOT = Path(__file__).resolve().parents[1]
VENDOR = ROOT / "vendor" / "retail"
TABLES = {
    "UiMapArt": "0479C2A9787B3915047CA2B6AA0BB95D597E4075485747D0A642B4CDDE149A90",
    "UiMapArtTile": "A9E71D698088284C29C72326214F8C40DAB55B8E0B86F1B8B277C50AD47049E3",
    "UiMapArtStyleLayer": "A682384554520220F7A9255D8F5F89C644E89D2FA707DE80D81F00973CF05B9B",
}


def digest(data):
    return hashlib.sha256(data).hexdigest().upper()


def inventory(alternate=False):
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        def rows(name):
            return csv.DictReader(io.StringIO(archive.read(name + ".csv").decode("utf-8-sig")))

        links = defaultdict(list)
        for row in rows("UiMapXMapArt"):
            links[int(row["UiMapID"])].append(row)
        for row in rows("UiMap"):
            key = int(row["ID"])
            if key <= 0:
                continue
            matches = [link for link in links[key] if link["PhaseID"] == "0"]
            if len(matches) != 1:
                if not alternate:
                    print("Unresolved", key, row["Name_lang"], "phase variants" if matches else "no art link")
                continue
            base = int(matches[0]["UiMapArtID"])
            if alternate:
                for art in sorted({int(link["UiMapArtID"]) for link in links[key]} - {base}):
                    yield key, art
            else:
                yield key, base


def prepare(library, game, source, alternate=False):
    for name, expected in TABLES.items():
        if digest((source / (name + ".csv")).read_bytes()) != expected:
            raise ValueError(f"Unexpected {name} for {BUILD}")
    tiles = defaultdict(list)
    with (source / "UiMapArtTile.csv").open(encoding="utf-8-sig") as file:
        for row in csv.DictReader(file):
            if row["LayerIndex"] == "0":
                tiles[int(row["UiMapArtID"])].append(int(row["FileDataID"]))
    if alternate:
        frames = sorted(inventory(alternate=True))
    else:
        maps = dict(inventory())
        for directory in ("instance-maps", "flight-maps"):
            for path in (VENDOR / directory).glob("*.json"):
                entry = json.loads(path.read_bytes())
                key = int(path.stem)
                if (entry["build"] != BUILD or entry["mapId"] != key or entry["artId"] != maps.pop(key)
                        or digest(path.with_suffix(".jpg").read_bytes()) != entry["sha256"]):
                    raise ValueError(path)
        frames = sorted(maps.items())

    local = source / "mainline"
    local.mkdir(exist_ok=True)
    reader = Mainline(library, game)
    try:
        for file_id in sorted({i for _, art in frames for i in tiles[art]}):
            path = local / f"{file_id}.blp"
            data = reader.read(file_id)
            if not path.exists():
                path.write_bytes(data)
            elif path.read_bytes() != data:
                raise ValueError(f"Mismatched Mainline tile {file_id}")
    finally:
        reader.close()
    alternate_option = " -AlternateArt" if alternate else ""
    command = ("& ./scripts/Prepare-RetailFlightMaps.ps1 -Native" + alternate_option +
               " -Source $env:RETAIL_SOURCE -MapId " + ",".join(map(str, sorted({key for key, _ in frames}))))
    subprocess.run(["pwsh", "-NoProfile", "-Command", command], cwd=ROOT, check=True,
                   env={**os.environ, "RETAIL_SOURCE": str(source)})
    if alternate:
        pack_alternates(source, frames)
    else:
        pack(source, maps)


def rendered(folder, stem, key, art):
    receipt = (folder / f"{stem}.json").read_bytes()
    entry = json.loads(receipt)
    image = (folder / f"{stem}.jpg").read_bytes()
    if (entry["build"] != BUILD or entry["mapId"] != key or entry["artId"] != art
            or digest(image) != entry["sha256"] or len(image) > 8388608
            or [r["sha256"] for r in entry["tables"]] != list(TABLES.values())):
        raise ValueError(f"Invalid frame {stem}")
    filler = len(entry["sources"]) > 1 and len({t["sha256"] for t in entry["sources"]}) == 1
    return receipt, image, filler


def pack_alternates(source, frames):
    path = source / "phase-art.zip"
    written = 0
    with zipfile.ZipFile(path, "w") as archive:
        for key, art in frames:
            stem = f"{key}-{art}"
            receipt, image, filler = rendered(source / "alternate-art", stem, key, art)
            archive.writestr(zipfile.ZipInfo(f"{stem}.json"), receipt, zipfile.ZIP_DEFLATED)
            if not filler:
                archive.writestr(zipfile.ZipInfo(f"{stem}.jpg"), image)
                written += 1
    if path.stat().st_size > 16 * 1024 * 1024:
        raise ValueError("Oversized phased artwork archive")
    (VENDOR / path.name).write_bytes(path.read_bytes())
    print(f"Packed {written} alternate frames for {BUILD}. Repeated tile grids: {len(frames)-written}")


def pack(source, maps):
    # Stable ID buckets keep individual files below the repository's large-file limit.
    target = VENDOR / "map-art"
    target.mkdir(exist_ok=True)
    empty = 0
    for bucket in range(16):
        path = source / f"{bucket}.zip"
        with zipfile.ZipFile(path, "w") as archive:
            for key, art in sorted(maps.items()):
                if key % 16 != bucket:
                    continue
                receipt, image, filler = rendered(source / "rendered", key, key, art)
                archive.writestr(zipfile.ZipInfo(f"{key}.json"), receipt, zipfile.ZIP_DEFLATED)
                # Retain evidence for grids consisting entirely of the same filler tile.
                if filler:
                    empty += 1
                    continue
                archive.writestr(zipfile.ZipInfo(f"{key}.jpg"), image)
        if path.stat().st_size > 48 * 1024 * 1024:
            raise ValueError("Oversized artwork archive")
        (target / path.name).write_bytes(path.read_bytes())
    print(f"Packed {len(maps)-empty} additional maps for {BUILD}. Repeated tile grids: {empty}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("library")
    parser.add_argument("game")
    parser.add_argument("source", type=Path)
    parser.add_argument("--alternate", action="store_true")
    args = parser.parse_args()
    prepare(args.library, args.game, args.source.resolve(), args.alternate)
