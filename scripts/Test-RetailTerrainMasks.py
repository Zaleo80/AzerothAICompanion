"""Synthetic ADT mask checks. No game files or installed companion needed."""
import struct
import unittest
from pathlib import Path
import runpy

from RetailTerrainChunks import excluded_cells, swim_cells, visual_only


class AreaBounds(unittest.TestCase):
    def test_strips_preserve_holes_gaps_and_tile_seams(self):
        rectangles = runpy.run_path(str(Path(__file__).with_name("Build-RetailAreaBounds.py")))["rectangles"]
        self.assertEqual(rectangles(set()),[])
        self.assertEqual(rectangles({(15,3),(16,3),(17,3)}),[[15,3,18,4]])
        self.assertEqual(rectangles({(15,3),(15,4),(15,6)}),[[15,3,16,5],[15,6,16,7]])
        for points in [{(0,0),(1,1)}, {(0,0),(1,0),(2,0),(0,1),(2,1),(0,2),(1,2),(2,2)}]:
            cells = [(x,y) for l,t,r,b in rectangles(points) for x in range(l,r) for y in range(t,b)]
            self.assertCountEqual(cells,points)


class ModelBounds(unittest.TestCase):
    def setUp(self):
        body = bytearray(304)
        struct.pack_into("<4s4I", body, 0, b"MD20", 272, 5, 304, 128)
        body.extend(b"Test\0")
        self.data = bytearray(struct.pack("<4sI", b"MD21", len(body))) + body
        for code in (b"SFID", b"TXID"):
            self.data.extend(struct.pack("<4sII", code, 4, 100))

    def test_only_simple_visual_placements(self):
        self.assertTrue(visual_only(self.data))
        for offset in (12, 16, 20, 24, 196, 220, 224, 232, 240, 316):
            changed = self.data.copy()
            changed[offset] ^= 1
            self.assertFalse(visual_only(changed), offset)

    def test_modern_decoration_requires_an_empty_collision_section(self):
        for flags in (0x202080, 0x242080):
            data = self.data.copy()
            struct.pack_into("<4I", data, 12, 274, 0, 0, flags)
            struct.pack_into("<6f", data, 196, 1e7, 1e7, 1e7, -1e7, -1e7, -1e7)
            self.assertFalse(visual_only(data))
            data[317:317] = struct.pack("<4sIH", b"TXAC", 2, 0)
            self.assertTrue(visual_only(data))
            data[327:327] = struct.pack("<4sI16x", b"LDV1", 16)
            self.assertTrue(visual_only(data))
            for length in range(len(data)):
                self.assertFalse(visual_only(data[:length]))
            for offset in (12, 16, 20, 24, 196, 208, 220, 224, 228, 232, 236, 240, 244, 321, 331):
                changed = data.copy()
                changed[offset] ^= 1
                self.assertFalse(visual_only(changed), offset)
            for code in (b"PCOL", b"PFID", b"TXAC", b"LDV1", b"XXXX"):
                self.assertFalse(visual_only(data + struct.pack("<4sI16x", code, 16)))
            struct.pack_into("<4I", data, 12, 274, 5, 304, flags)
            self.assertTrue(visual_only(data))

    def test_modern_zero_bounds_reject_unreviewed_layouts(self):
        data = self.data.copy()
        struct.pack_into("<I", data, 12, 274)
        struct.pack_into("<I", data, 24, 0x2080)
        self.assertTrue(visual_only(data))
        self.assertFalse(visual_only(data + struct.pack("<4sI16x", b"LDV1", 16)))
        struct.pack_into("<6f", data, 196, 1e7, 1e7, 1e7, -1e7, -1e7, -1e7)
        self.assertFalse(visual_only(data))

    def test_extra_or_incomplete_data_retains_blocker(self):
        for length in range(len(self.data)):
            self.assertFalse(visual_only(self.data[:length]))
        for code in (b"PFID", b"SFID", b"XXXX"):
            self.assertFalse(visual_only(self.data + struct.pack("<4sII", code, 4, 10)))


class TerrainMasks(unittest.TestCase):
    def setUp(self):
        self.mc = bytearray(128)
        self.water = bytearray(3200)

    def mask(self):
        return excluded_cells(self.mc, self.water, 7)

    def layer(self, number, x, y, width, height, bitmap=0, fmt=0):
        struct.pack_into("<II", self.water, 7*12, 3072, number+1)
        struct.pack_into("<HHff4BII", self.water, 3072+24*number,
                         1, fmt, 0, 0, x, y, width, height, bitmap, 0)

    def test_holes(self):
        self.assertEqual(self.mask(), 0)
        for i in range(16):
            struct.pack_into("<H", self.mc, 60, 1 << i)
            row, col = divmod(i, 4)
            self.assertEqual(self.mask(), sum(1 << (8*(2*row+y)+2*col+x)
                                              for y in range(2) for x in range(2)))
        struct.pack_into("<I", self.mc, 0, 0x10000)
        for i in range(64):
            struct.pack_into("<Q", self.mc, 20, 1 << i)
            self.assertEqual(self.mask(), 1 << i)

    def test_liquid_layers_and_holes_are_combined(self):
        self.layer(0, 1, 3, 3, 3, 3180)
        struct.pack_into("<H", self.water, 3180, 0b100010001)
        self.layer(1, 6, 7, 2, 1)
        self.mc[60] = 1
        self.assertEqual(self.mask(), 0x303 | sum(1 << i for i in (25,34,43,62,63)))
        self.assertEqual(excluded_cells(self.mc, self.water, 8), 0x303)

    def test_liquid_object_uses_full_frame(self):
        self.layer(0, 3, 2, 1, 2, 3180, 42)
        self.water[3187] = 128
        self.assertEqual(self.mask(), 1 << 63)

    def test_uncertain_masks_exclude_the_chunk(self):
        for layout in [(7, 7, 2, 1), (0, 0, 8, 8, 3199), (0, 0, 1, 1, 3180), (0, 0, 0, 0)]:
            self.layer(0, *layout)
            self.assertEqual(self.mask(), (1 << 64)-1)
        with self.assertRaises(ValueError):
            excluded_cells(self.mc, b"", 0)

    def test_only_confirmed_water_cells_keep_their_height(self):
        self.water.extend(bytes(405))
        struct.pack_into("<III",self.water,84,3072,1,3100)
        struct.pack_into("<HHff4BII",self.water,3072,5,427,12,12,0,0,8,8,3150,3200)
        struct.pack_into("<81f",self.water,3200,*([12]*81))
        struct.pack_into("<Q",self.water,3150,0b111)
        struct.pack_into("<Q",self.water,3108,2)
        def cells():
            return list(swim_cells(self.mc,self.water,7,{427:5}))
        self.assertEqual(cells(),[(0,0,12),(0,2,12)])
        self.mc[60] = 1
        self.assertEqual(cells(),[(0,2,12)])
        for offset,fmt,value in [(3072,"H",3),(3074,"H",42),(88,"I",2),(92,"I",0),
                                  (3208,"f",float("nan")),(3208,"f",30),(3092,"I",3201)]:
            original = self.water[:]
            struct.pack_into("<"+fmt,self.water,offset,value)
            self.assertEqual(cells(),[])
            self.water = original

    def test_coastal_depth_bytes_require_explicit_attributes_and_sea_level(self):
        self.water.extend(bytes([255])*81)
        struct.pack_into("<III",self.water,84,3072,1,3100)
        struct.pack_into("<HHff4BII",self.water,3072,2,42,0,0,0,0,8,8,3150,3200)
        struct.pack_into("<Q",self.water,3150,0b1111)
        struct.pack_into("<Q",self.water,3108,4)
        self.mc[60] = 1
        self.assertEqual(list(swim_cells(self.mc,self.water,7,{2:2})),[])
        def cells():
            return list(swim_cells(self.mc,self.water,7,{42:2}))
        self.assertEqual(cells(),[(0,3,0)])
        for offset,fmt,value in [(3072,"H",1),(3074,"H",43),(3076,"f",-1),(3080,"f",1),
                                 (88,"I",2),(92,"I",0),(3092,"I",0),(3092,"I",3201)]:
            original = self.water[:]
            struct.pack_into("<"+fmt,self.water,offset,value)
            self.assertEqual(cells(),[])
            self.water = original


if __name__ == "__main__":
    unittest.main()
