"""Development-only, read-only access to the pinned Mainline terrain archives."""
import ctypes as ct
from pathlib import Path
import struct

CLIENT = "Retail/12.1.7/71586"
BUILD = "12.1.7.71586"


class Mainline:
    def __init__(self, library, folder):
        folder = Path(folder).resolve()
        if folder.name != "_retail_" or (folder / ".flavor.info").read_text().splitlines()[-1].strip() != "wow":
            raise ValueError("Select the Mainline installation")
        lines = (folder.parent / ".build.info").read_text(encoding="utf-8-sig").splitlines()
        keys = [field.split("!")[0] for field in lines[0].split("|")]
        products = [dict(zip(keys, row.split("|"))) for row in lines[1:]]
        if [p["Version"] for p in products if p.get("Product") == "wow" and p.get("Active") == "1"] != [BUILD]:
            raise ValueError("Mismatched or ambiguous Mainline build")
        self.lib = ct.WinDLL(str(Path(library).resolve()))
        self.handle = ct.c_void_p()
        for name in ("CascOpenStorage", "CascGetStorageInfo", "CascOpenFile", "CascGetFileSize64",
                     "CascReadFile", "CascCloseFile", "CascCloseStorage"):
            getattr(self.lib, name).restype = ct.c_bool
        if not self.lib.CascOpenStorage(str(folder.parent) + "*wow", 0, ct.byref(self.handle)):
            raise OSError("Mainline storage unavailable")
        info = ct.create_string_buffer(32)
        if not self.lib.CascGetStorageInfo(self.handle, 4, info, 32, None):
            self.close()
            raise OSError("Missing product information")
        name, number = struct.unpack("<28sI", info.raw)
        if name.rstrip(b"\0") != b"wow" or number != 71586:
            self.close()
            raise ValueError(f"Unexpected storage product {name!r} {number}")

    def close(self):
        self.lib.CascCloseStorage(self.handle)

    def read(self, file_id):
        file = ct.c_void_p()
        if not file_id or not self.lib.CascOpenFile(self.handle, ct.c_void_p(file_id), 0, 0x13, ct.byref(file)):
            raise OSError(f"Unavailable Mainline file {file_id}")
        try:
            size, count = ct.c_uint64(), ct.c_uint32()
            if not self.lib.CascGetFileSize64(file, ct.byref(size)) or not 0 < size.value <= 16_777_216:
                raise OSError(f"Unsupported Mainline file size {file_id}")
            data = ct.create_string_buffer(size.value)
            if not self.lib.CascReadFile(file, data, size.value, ct.byref(count)) or count.value != size.value:
                raise OSError(f"Unreadable Mainline file {file_id}")
            return data.raw
        finally:
            self.lib.CascCloseFile(file)

