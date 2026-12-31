"""Select the pinned Mainline product for development map preparation."""
from MapArchiveStorage import MapArchiveStorage

CLIENT = "Retail/12.1.7/71586"
BUILD = "12.1.7.71586"


class Mainline(MapArchiveStorage):
    def __init__(self, library, folder):
        super().__init__(library, folder, "wow", "_retail_", BUILD)
