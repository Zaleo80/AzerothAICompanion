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
        hits = module["blocked_arms"](boxes,np.array([0,1,2,3,4,5,5]),
                                      np.array([4096]*6+[4097]),np.full(7,3999))
        self.assertEqual(hits.tolist(),[0,NORTH,WEST,0,15,NORTH,0])

    def test_diagonal_plane_releases_only_separated_corridors(self):
        module = runpy.run_path(str(Path(__file__).with_name("Build-RetailTerrain.py")))
        step = module["STEP"]
        def mask(vertices,base=0,ceiling=2.5):
            tri = np.asarray([vertices],dtype=float)+[4096*step,0,3999*step]
            pieces = np.column_stack((tri.min(1),tri.max(1),module["triangle_planes"](tri),tri.reshape(-1,9)))
            pieces[:,[0,2,3,5]] /= step
            rows,x,y = np.array([0]),np.array([4096]),np.array([3999])
            arms = module["blocked_arms"](pieces,rows,x,y)
            module["refine_arms"](arms,pieces,rows,x,y,np.array([base]),np.array([ceiling]))
            return arms[0]
        def wall(d):
            return [[0,0,d],[d,0,0],[0,2,d]]
        self.assertEqual(mask(wall(1.7)),NORTH|WEST)
        self.assertEqual(mask(wall(1.7)[::-1]),NORTH|WEST)
        self.assertEqual(mask(wall(step-2)),15)
        self.assertEqual(mask(wall(step-2-.0001)),15)
        self.assertEqual(mask([[0,0,0],[step,0,step],[step,0,step]]),15)
        roof = [[0,2.5,0],[step,2.5,0],[0,2.5,step]]
        # A horizontal plane cuts all four arms but the finite corner
        # triangle reaches only the north and west ones.
        corner = [[0,1,0],[1.7,1,0],[0,1,1.7]]
        self.assertEqual(mask(corner),NORTH|WEST)
        self.assertEqual(mask(corner[::-1]),NORTH|WEST)
        self.assertEqual(mask([[0,1,0],[step-2,1,0],[0,1,step-2]]),15)
        self.assertEqual(mask(roof),15)
        self.assertEqual(mask(roof,ceiling=2.49),0)
        self.assertEqual(mask(roof,base=2.5,ceiling=5),15)

    def test_sampled_triangle_contacts_cannot_be_released(self):
        module = runpy.run_path(str(Path(__file__).with_name("Build-RetailTerrain.py")))
        rng = np.random.default_rng(42)
        count = 4096
        step = module["STEP"]
        x,y = rng.integers(0,8192,(2,count))
        low = rng.uniform(-500,2000,count)
        high = low+rng.uniform(2.5,6,count)
        # Each triangle contains a known contact inside the swept box.
        rows = np.arange(count)
        for bit in (NORTH,EAST,SOUTH,WEST):
            dx,dy = rng.uniform(-1,1,(2,count))
            if bit==WEST:
                dx = rng.uniform(-step/2,1,count)
            elif bit==EAST:
                dx = rng.uniform(-1,step/2,count)
            elif bit==NORTH:
                dy = rng.uniform(-step/2,1,count)
            else:
                dy = rng.uniform(-1,step/2,count)
            point = np.column_stack(((x+.5)*step+dx,rng.uniform(low,high),(y+.5)*step+dy))
            a,b = rng.normal(size=(2,count,3))
            tris = np.stack((point+a,point+b,point-a-b),axis=1)
            pieces = np.column_stack((tris.min(1),tris.max(1),module["triangle_planes"](tris),tris.reshape(-1,9)))
            pieces[:,[0,2,3,5]] /= step
            arms = module["blocked_arms"](pieces,rows,x,y)
            module["refine_arms"](arms,pieces,rows,x,y,low,high)
            self.assertTrue(np.all(arms & bit))

    def test_clear_arms_require_both_slopes_and_an_unblocked_centre(self):
        restrict = runpy.run_path(str(Path(__file__).with_name("Build-RetailTerrain.py")))["restrict_arms"]
        valid = np.array([True, True, True, True, False, True, True])
        faces = np.array([15, 15, LIMITED|NORTH|EAST, 0, 15, 15, 15],np.uint8)
        wet = np.array([False, False, False, True, False, False, False])
        restrict(valid,faces,wet,np.array([NORTH, NORTH|SOUTH, EAST, EAST, EAST, 15, 0],np.uint8))
        self.assertEqual(valid.tolist(),[True,True,False,False,False,False,True])
        self.assertTrue(passable_edges(faces[1],15,1))
        self.assertTrue(passable_edges(15,faces[1],1))
        self.assertFalse(passable_edges(faces[1],15,0))
        self.assertFalse(passable_edges(15,faces[1],0))
        self.assertEqual(faces[-1],15)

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
    def test_corridors_check_both_axes_and_still_require_two_sides(self):
        samples = np.array([
            [0,2,2,4,2],            # Cardinal half-rise 1, cross-rise 2.
            [0,2.5,2.5,5,2.5],      # Both axes fit separately but the plane is too steep.
            [0,0,3,3,1.5],          # Excessive longitudinal or lateral rise.
            [0,0,4,4,0],            # Only one clear arm.
            [0,2,2,4,2],            # Explicit hole.
            [0,2,2,4,np.nan],
        ])
        land, faces = land_faces(samples,np.array([0,0,0,0,1,0]),corridors=True)
        self.assertEqual(land.tolist(),[True,False,False,False,False,False])
        self.assertEqual(faces[0],LIMITED|NORTH|EAST|SOUTH|WEST)
        self.assertFalse(passable_edges(faces[0],0,1))
        self.assertFalse(passable_edges(faces[0],LIMITED|EAST,1))
        self.assertTrue(passable_edges(faces[0],LIMITED|WEST,1))

    def test_corridor_packing_requires_dry_occupied_endpoints_across_tiles(self):
        pack = runpy.run_path(str(Path(__file__).with_name("Pack-RetailCorridors.py")))["corridors"]
        tiles = np.zeros((2,10242),np.uint8)
        allowed = np.ones((1,256),bool)
        tiles[1,0] = 1
        tiles[0,65] = 16
        updated = tiles.copy()
        updated[0,65] |= 64
        with self.assertRaises(ValueError):
            pack(tiles,updated,allowed)
        updated[1,2] = 3
        data,count = pack(tiles,updated,allowed)
        self.assertEqual(count,1)
        self.assertEqual(data[8192],1)  # No road paint in the overlay.
        allowed[0,128] = False
        clipped,count = pack(tiles,updated,allowed)
        self.assertEqual(count,0)
        self.assertFalse(any(clipped))
        tiles[1,8194] = updated[1,8194] = 1
        with self.assertRaises(ValueError):
            pack(tiles,updated,allowed)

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
