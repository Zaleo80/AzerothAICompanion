"""Read-only development access to a selected, exact-build WoW product archive."""
import ctypes as ct
from pathlib import Path
import struct


class MapArchiveStorage:
    def __init__(self, library, folder, product, flavor, build):
        folder = Path(folder).resolve()
        if folder.name != flavor or (folder / ".flavor.info").read_text().splitlines()[-1].strip() != product:
            raise ValueError(f"Select the {flavor} installation")
        lines = (folder.parent / ".build.info").read_text(encoding="utf-8-sig").splitlines()
        keys = [field.split("!")[0] for field in lines[0].split("|")]
        products = [dict(zip(keys, row.split("|"))) for row in lines[1:]]
        if [p["Version"] for p in products if p.get("Product") == product and p.get("Active") == "1"] != [build]:
            raise ValueError(f"Mismatched or ambiguous {product} build")
        self.lib = ct.WinDLL(str(Path(library).resolve()))
        self.handle = ct.c_void_p()
        for name in ("CascOpenStorage", "CascGetStorageInfo", "CascOpenFile", "CascGetFileSize64",
                     "CascReadFile", "CascCloseFile", "CascCloseStorage"):
            getattr(self.lib, name).restype = ct.c_bool
        if not self.lib.CascOpenStorage(f"{folder.parent}*{product}", 0, ct.byref(self.handle)):
            raise OSError(f"{product} storage unavailable")
        info = ct.create_string_buffer(32)
        if not self.lib.CascGetStorageInfo(self.handle, 4, info, 32, None):
            self.close()
            raise OSError("Missing product information")
        name, number = struct.unpack("<28sI", info.raw)
        if name.rstrip(b"\0") != product.encode("ascii") or number != int(build.rsplit(".", 1)[1]):
            self.close()
            raise ValueError(f"Unexpected storage product {name!r} {number}")

    def close(self):
        self.lib.CascCloseStorage(self.handle)

    def read(self, file_id):
        file = ct.c_void_p()
        if not file_id or not self.lib.CascOpenFile(self.handle, ct.c_void_p(file_id), 0, 0x13, ct.byref(file)):
            raise OSError(f"Unavailable archive file {file_id}")
        try:
            size, count = ct.c_uint64(), ct.c_uint32()
            if not self.lib.CascGetFileSize64(file, ct.byref(size)) or not 0 < size.value <= 16_777_216:
                raise OSError(f"Unsupported archive file size {file_id}")
            data = ct.create_string_buffer(size.value)
            if not self.lib.CascReadFile(file, data, size.value, ct.byref(count)) or count.value != size.value:
                raise OSError(f"Unreadable archive file {file_id}")
            return data.raw
        finally:
            self.lib.CascCloseFile(file)
