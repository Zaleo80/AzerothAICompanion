"""Directional slope checks for Mainline ADT centres and shared edges."""
import numpy as np


NORTH, EAST, SOUTH, WEST, LIMITED = 1, 2, 4, 8, 16


def land_faces(samples, blocked):
    """Samples are NW, NE, SW, SE and centre, in yards."""
    whole = np.ptp(samples, axis=-1) <= 2.5
    faces = np.zeros(whole.shape, np.uint8)
    centre = samples[...,4]
    for bit, i, j in ((NORTH,0,1),(EAST,1,3),(SOUTH,2,3),(WEST,0,2)):
        a, b = samples[...,i], samples[...,j]
        # Across the full edge the rise is b-a. From centre to edge midpoint
        # the run is half as long, so double the rise before combining slopes.
        eligible = np.hypot(b-a,(a-centre)+(b-centre)) <= 2.5
        faces |= eligible.astype(np.uint8)*bit
    limited = ~whole & (np.bitwise_count(faces) >= 2)
    valid = (blocked == 0) & (whole | limited) & np.all(np.isfinite(samples),axis=-1)
    return valid, faces | limited.astype(np.uint8)*LIMITED


def passable_edges(faces, adjacent, axis):
    """A newly admitted slope requires both facing triangles, including at tile seams."""
    outgoing, incoming = (EAST,WEST) if axis == 1 else (SOUTH,NORTH)
    return (((faces | adjacent) & LIMITED) == 0) | (((faces & outgoing) != 0) & ((adjacent & incoming) != 0))
