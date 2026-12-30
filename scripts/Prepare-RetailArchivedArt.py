"""Index archived Retail illustrations that still use their original client tiles."""
import argparse
import csv
import io
import json
from pathlib import Path
import runpy
import zipfile


reference = runpy.run_path(str(Path(__file__).with_name("Prepare-RetailMinimapFrames.py")))
VENDOR, BUILD = reference["VENDOR"], reference["BUILD"]
checked, digest, read_current_table = (reference[key] for key in ("checked", "digest", "read_table"))
HISTORICAL_BUILD = "10.0.2.46479"
ENTRY = "archived-world-art.json"
ARCHIVED_MAPS = (2026, 2107)
DONOR, ART = 2118, 1709
HISTORICAL_TABLES = {
    "UiMapAssignment": "FD15CDAFCA469A65E3100BC34FF97C862E86382F5C07619A1708DD60A2BC8B28",
    "UiMapXMapArt": "9F3435D3CE44BD388207478C921A58645D4F95CEB567EAC2733AED238F491911",
    "UiMapArtTile": "BACCBF780D37B5A8D74ED7735E2DFBAC7CB6E358BB236D0AAB961E48A280D1E9",
    "UiMapArtStyleLayer": "E7A19EF99B7EE3F0C6F85C1AC022D9308BF3420EB9D20E56F23E6BE4D4BC9773",
    "WorldMapOverlay": "0E0227BCCFB041AC2F9AEAF48D818B6F8981D38D78AFF258FA2022A034C2C965",
    "WorldMapOverlayTile": "260D6B01EE99DD17A26A9AA9FBFFD4CB02E37AC9255432E604974453562A085A",
}
CURRENT_TILE_TABLES = {
    "UiMapArtTile": "A9E71D698088284C29C72326214F8C40DAB55B8E0B86F1B8B277C50AD47049E3",
    "WorldMapOverlayTile": "63B48BB99B11D7F44F88323694AF08015195FCE2ECF59A7B84ECC22F87984B14",
}
VIEWPORT = tuple(f"Region_{index}" for index in range(6)) + tuple(
    f"Ui{edge}_{index}" for edge in ("Min", "Max") for index in range(2))


def rows(data):
    return list(csv.DictReader(io.StringIO(data.decode("utf-8-sig"))))


def source_reference(name, build, checksum):
    return {"url": f"https://wago.tools/db2/{name}/csv?build={build}", "sha256": checksum}


def for_art(records):
    return [row for row in records if int(row["UiMapArtID"]) == ART]


def art_link(tables, map_id):
    row, = (r for r in for_art(tables["UiMapXMapArt"]) if int(r["UiMapID"]) == map_id and r["PhaseID"] == "0")
    return row


def viewport(tables, map_id, physical_id):
    row, = (r for r in tables["UiMapAssignment"] if int(r["UiMapID"]) == map_id
            and r["OrderIndex"] == "0" and int(r["MapID"]) == physical_id)
    return row


def art_manifest(historical, current_tiles):
    old = {name: rows(checked(historical / f"{name}-{HISTORICAL_BUILD}.csv", checksum))
           for name, checksum in HISTORICAL_TABLES.items()}
    with zipfile.ZipFile(VENDOR / "references.zip") as archive:
        manifest = {receipt["file"]: receipt for receipt in json.loads(archive.read("manifest.json"))}
        names = ("UiMap", "UiMapXMapArt", "UiMapAssignment", "UiMapArt", "UiMapArtStyleLayer", "WorldMapOverlay")
        current = {name: read_current_table(archive, name, manifest) for name in names}
    current.update({name: rows(checked(current_tiles / f"{name}.csv", checksum))
                    for name, checksum in CURRENT_TILE_TABLES.items()})

    art, = (row for row in current["UiMapArt"] if int(row["ID"]) == ART)
    dimensions = ("LayerIndex", "LayerWidth", "LayerHeight", "TileWidth", "TileHeight")
    for tables in (old, current):
        frame, = (tuple(row[column] for column in dimensions) for row in tables["UiMapArtStyleLayer"]
                  if row["UiMapArtStyleID"] == art["UiMapArtStyleID"] and row["LayerIndex"] == "0")
        if frame != ("0", "3840", "2560", "256", "256"):
            raise ValueError("Unexpected archived illustration dimensions")
    native_tiles = for_art(current["UiMapArtTile"])
    overlays = sorted(for_art(current["WorldMapOverlay"]), key=lambda row: int(row["ID"]))
    overlay_ids = {row["ID"] for row in overlays}
    overlay_tiles = {row["ID"]: row for row in current["WorldMapOverlayTile"] if row["WorldMapOverlayID"] in overlay_ids}
    if (len(native_tiles) != 150 or {row["ID"]: row for row in native_tiles}
            != {row["ID"]: row for row in for_art(old["UiMapArtTile"])}
            or len(overlays) != 4 or overlays != sorted(for_art(old["WorldMapOverlay"]), key=lambda row: int(row["ID"]))
            or len(overlay_tiles) != 286 or overlay_tiles !=
            {row["ID"]: row for row in old["WorldMapOverlayTile"] if row["WorldMapOverlayID"] in overlay_ids}):
        raise ValueError("The historic Forbidden Reach tile and overlay grids differ from the current ones")

    donor_geometry = viewport(current, DONOR, 2570)
    donor_link = art_link(current, DONOR)
    if art_link(old, DONOR) != donor_link:
        raise ValueError("The current illustration donor changed")
    old_frames = {map_id: viewport(old, map_id, 2444 if map_id != DONOR else 2570)
                  for map_id in (*ARCHIVED_MAPS, DONOR)}
    if any(any(float(row[field]) != float(donor_geometry[field]) for field in VIEWPORT)
           for row in old_frames.values()):
        raise ValueError("The archived and current illustration viewports differ")

    with zipfile.ZipFile(VENDOR / "revealed-maps" / f"{DONOR % 4}.zip") as archive:
        revealed = json.loads(archive.read(f"{DONOR}.json"))
        if ((revealed["mapId"], revealed["artId"], revealed["build"]) != (DONOR, ART, BUILD)
                or set(map(str, revealed["overlayIds"])) != overlay_ids
                or digest(archive.read(f"{DONOR}.jpg")) != revealed["sha256"]):
            raise ValueError("Unexpected current revealed illustration")

    views = []
    for map_id in ARCHIVED_MAPS:
        if (not any(int(row["ID"]) == map_id and row["System"] == "0" for row in current["UiMap"])
                or any(int(row["UiMapID"]) == map_id for row in current["UiMapXMapArt"] + current["UiMapAssignment"])):
            raise ValueError(f"Archived map {map_id} has a current assignment or illustration")
        views.append({"mapId": map_id, "donorMapId": DONOR, "artId": ART,
                      "historicalArtLink": art_link(old, map_id), "historicalAssignment": old_frames[map_id]})
    sources = [source_reference(name, HISTORICAL_BUILD, checksum) for name, checksum in HISTORICAL_TABLES.items()]
    sources.extend(source_reference(name, BUILD, checksum) for name, checksum in CURRENT_TILE_TABLES.items())
    sources.extend(manifest[name + ".csv"] for name in names)
    return {"build": BUILD, "sourceBuild": HISTORICAL_BUILD, "views": views, "sources": sources,
            "currentDonorAssignment": donor_geometry, "currentDonorLink": donor_link,
            "historicalDonorAssignment": old_frames[DONOR], "revealedSha256": revealed["sha256"]}


def prepare(historical, current_tiles, output):
    receipt = art_manifest(historical, current_tiles)
    bundle = io.BytesIO()
    with zipfile.ZipFile(VENDOR / "phase-art.zip") as previous, zipfile.ZipFile(bundle, "w") as archive:
        for entry in previous.infolist():
            if entry.filename != ENTRY:
                archive.writestr(entry, previous.read(entry))
        archive.writestr(zipfile.ZipInfo(ENTRY), json.dumps(receipt, separators=(",", ":")), zipfile.ZIP_DEFLATED)
    output.write_bytes(bundle.getbuffer())
    print(f"Indexed {len(receipt['views'])} historical Forbidden Reach map illustrations.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("historical", type=Path)
    parser.add_argument("current_tiles", type=Path)
    parser.add_argument("--output", type=Path, default=VENDOR / "phase-art.zip")
    args = parser.parse_args()
    prepare(args.historical, args.current_tiles, args.output)
