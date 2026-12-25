"""Prepare and audit the pinned Retail base layers. Development only, no game writes."""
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


def inventory():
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
                print("Unresolved", key, row["Name_lang"], "phase variants" if matches else "no art link")
                continue
            yield key, int(matches[0]["UiMapArtID"])


def prepare(library, game, source):
    for name, expected in TABLES.items():
        if digest((source / (name + ".csv")).read_bytes()) != expected:
            raise ValueError(f"Unexpected {name} for {BUILD}")
    tiles = defaultdict(list)
    with (source / "UiMapArtTile.csv").open(encoding="utf-8-sig") as file:
        for row in csv.DictReader(file):
            if row["LayerIndex"] == "0":
                tiles[int(row["UiMapArtID"])].append(int(row["FileDataID"]))
    maps = dict(inventory())
    for directory in ("instance-maps", "flight-maps"):
        for path in (VENDOR / directory).glob("*.json"):
            entry = json.loads(path.read_bytes())
            key = int(path.stem)
            if (entry["build"] != BUILD or entry["mapId"] != key or entry["artId"] != maps.pop(key)
                    or digest(path.with_suffix(".jpg").read_bytes()) != entry["sha256"]):
                raise ValueError(path)

    local = source / "mainline"
    local.mkdir(exist_ok=True)
    reader = Mainline(library, game)
    try:
        for file_id in sorted({i for art in maps.values() for i in tiles[art]}):
            path = local / f"{file_id}.blp"
            data = reader.read(file_id)
            if not path.exists():
                path.write_bytes(data)
            elif path.read_bytes() != data:
                raise ValueError(f"Mismatched Mainline tile {file_id}")
    finally:
        reader.close()
    command = "& ./scripts/Prepare-RetailFlightMaps.ps1 -Native -Source $env:RETAIL_SOURCE -MapId " + ",".join(map(str, sorted(maps)))
    subprocess.run(["pwsh", "-NoProfile", "-Command", command], cwd=ROOT, check=True,
                   env={**os.environ, "RETAIL_SOURCE": str(source)})
    pack(source, maps)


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
                folder = source / "rendered"
                receipt = (folder / f"{key}.json").read_bytes()
                entry = json.loads(receipt)
                image = (folder / f"{key}.jpg").read_bytes()
                if (entry["build"] != BUILD or entry["mapId"] != key or entry["artId"] != art
                        or digest(image) != entry["sha256"] or len(image) > 8388608
                        or [r["sha256"] for r in entry["tables"]] != list(TABLES.values())):
                    raise ValueError(f"Invalid frame {key}")
                archive.writestr(zipfile.ZipInfo(f"{key}.json"), receipt, zipfile.ZIP_DEFLATED)
                # Retain evidence for grids consisting entirely of the same filler tile.
                if len(entry["sources"]) > 1 and len({t["sha256"] for t in entry["sources"]}) == 1:
                    empty += 1
                    continue
                archive.writestr(zipfile.ZipInfo(f"{key}.jpg"), image)
        if path.stat().st_size > 48 * 1024 * 1024:
            raise ValueError("Oversized artwork archive")
        (target / path.name).write_bytes(path.read_bytes())
    print(f"Packed {len(maps)-empty} additional maps for {BUILD}. Repeated tile grids: {empty}")


if __name__ == "__main__":
    prepare(sys.argv[1], sys.argv[2], Path(sys.argv[3]).resolve())
