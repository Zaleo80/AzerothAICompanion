"""Update Forever instance previews without changing existing map or image identities."""

import io
import json
import zipfile


def write_instance_previews(sections, client, charts, pictures, sources):
    output = io.BytesIO()
    with zipfile.ZipFile(sections) as existing, zipfile.ZipFile(output, "w") as archive:
        manifest = json.loads(existing.read("manifest.json"))
        if manifest["clientKey"] != client:
            raise ValueError("Unexpected artwork client")
        keys = {(chart["instanceMapId"], chart["sourceFloor"]) for chart in charts}
        manifest["charts"] = [chart for chart in manifest["charts"]
                              if (chart["instanceMapId"], chart["sourceFloor"]) not in keys] + charts
        original_sources = {source["url"] for source in manifest["sources"]}
        manifest["sources"] += [source for source in sources if source["url"] not in original_sources]
        for entry in existing.infolist():
            if entry.filename != "manifest.json" and entry.filename not in pictures:
                archive.writestr(entry, existing.read(entry))
        for filename, image in pictures.items():
            archive.writestr(zipfile.ZipInfo(filename), image)
        archive.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")),
                         compress_type=zipfile.ZIP_DEFLATED)
    sections.write_bytes(output.getvalue())
