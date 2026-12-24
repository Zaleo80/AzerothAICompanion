"""Directional terrain fixtures. Requires the offline preparation NumPy dependency."""
import unittest
import runpy
from pathlib import Path
import numpy as np
from RetailTerrainSlopes import EAST, NORTH, SOUTH, WEST, LIMITED, land_faces, passable_edges


class StructureBounds(unittest.TestCase):
    def test_cross_clearance_in_world_cells(self):
        module = runpy.run_path(str(Path(__file__).with_name("Build-RetailTerrain.py")))
        edge = 0.5 - 1 / module["STEP"]
        boxes = np.array([[0,0,0,.2,1,.2], [0,0,0,edge,1,.1], [0,0,.5,.1,1,.5],
                          [.8,0,.8,.9,1,.9], [.5,0,.5,.5,1,.5], [.1,0,.1,1.1,1,.2]])
        boxes += [4096,0,3999,4096,0,3999]
        hits = module["corridor_hits"](boxes,np.array([0,1,2,3,4,5,5]),
                                      np.array([4096]*6+[4097]),np.full(7,3999))
        self.assertEqual(hits.tolist(),[False,True,True,False,True,True,False])

    def test_slanted_wall_keeps_surface_but_releases_empty_corners(self):
        bounds = runpy.run_path(str(Path(__file__).with_name("Build-RetailTerrain.py")))["triangle_bounds"]
        triangle = np.array([[0.,0.,0.],[48.,0.,48.],[0.,16.,0.]])
        boxes = np.concatenate(list(bounds(triangle[None])))
        self.assertEqual(len(boxes),64)
        def covered(point):
            return np.any(np.all((boxes[:,:3]<=point)&(point<=boxes[:,3:]),axis=1))
        for i in range(33):
            for j in range(33-i):
                self.assertTrue(covered(np.array([i,j,32-i-j])@triangle/32))
        self.assertFalse(covered([0,2,48]))
        self.assertFalse(covered([48,16,48]))
        self.assertTrue(np.all(boxes[:,:3]>=triangle.min(0)))
        self.assertTrue(np.all(boxes[:,3:]<=triangle.max(0)))


class DirectionalSlopes(unittest.TestCase):
    def test_corner_and_diagonal_relief(self):
        samples = np.array([
            [0,0,0,4,0],           # Only north and west avoid the raised corner.
            [0,1.5,1.5,3,1.5],     # Moderate diagonal slope.
            [0,2,2,4,2],           # Combined gradient exceeds the bound.
            [0,0,4,4,0],           # One isolated triangle.
            [0,0,0,4,0],           # Hole.
            [0,0,0,np.nan,0],      # Missing corner.
            [0,0,0,0,2.5],         # Existing whole-cell boundary.
        ])
        land, faces = land_faces(samples,np.array([0,0,0,0,1,0,0]))
        self.assertEqual(land.tolist(),[True,True,False,False,False,False,True])
        self.assertEqual(faces[0],LIMITED|NORTH|WEST)
        self.assertEqual(faces[1],LIMITED|NORTH|EAST|SOUTH|WEST)
        self.assertFalse(faces[-1]&LIMITED)

    def test_both_faces_are_required_for_new_edges(self):
        corner = LIMITED|NORTH|WEST
        flat = NORTH|EAST|SOUTH|WEST
        self.assertTrue(passable_edges(flat,corner,1))
        self.assertTrue(passable_edges(flat,corner,0))
        self.assertFalse(passable_edges(corner,flat,1))
        self.assertFalse(passable_edges(corner,flat,0))
        self.assertFalse(passable_edges(WEST,corner,1))
        self.assertFalse(passable_edges(NORTH,corner,0))
        self.assertFalse(passable_edges(0,corner,0))
        self.assertTrue(passable_edges(0,0,1))


if __name__ == "__main__":
    unittest.main()
