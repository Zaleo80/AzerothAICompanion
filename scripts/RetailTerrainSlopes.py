"""Directional slope checks for Mainline ADT centres and shared edges."""
import numpy as np


NORTH, EAST, SOUTH, WEST, LIMITED = 1, 2, 4, 8, 16


def land_faces(samples, blocked, corridors=False):
    """Samples are NW, NE, SW, SE and centre, in yards."""
    whole = np.ptp(samples, axis=-1) <= 2.5
    faces = np.zeros(whole.shape, np.uint8)
    lanes = np.zeros_like(faces)
    centre = samples[...,4]
    for bit, i, j in ((NORTH,0,1),(EAST,1,3),(SOUTH,2,3),(WEST,0,2)):
        a, b = samples[...,i], samples[...,j]
        # Across the full edge the rise is b-a. From centre to edge midpoint
        # the run is half as long, so double the rise before combining slopes.
        eligible = np.hypot(b-a,(a-centre)+(b-centre)) <= 2.5
        faces |= eligible.astype(np.uint8)*bit
        if corridors:
            # A cardinal walk follows the median of each facing triangle.
            # Preserve the 1.25 yard half-step and bound the cross-slope
            # separately. Cap the plane itself below 40 degrees even on
            # diagonally pitched ground (3.4 per 100/24 yards).
            along = np.abs((a-centre)+(b-centre))
            across = np.abs(b-a)
            usable = (along <= 2.5) & (across <= 2.5) & (np.hypot(along,across) <= 3.4)
            lanes |= usable.astype(np.uint8)*bit
    limited = ~whole & (np.bitwise_count(faces) >= 2)
    valid = (blocked == 0) & (whole | limited) & np.all(np.isfinite(samples),axis=-1)
    faces |= limited.astype(np.uint8)*LIMITED
    if corridors:
        extra = (blocked == 0) & np.all(np.isfinite(samples),axis=-1) & (np.bitwise_count(lanes) >= 2)
        faces |= np.where(extra,lanes,0).astype(np.uint8)
        faces |= (extra & ~valid).astype(np.uint8)*LIMITED
        valid |= extra
    return valid, faces


def passable_edges(faces, adjacent, axis):
    """A newly admitted slope requires both facing triangles, including at tile seams."""
    outgoing, incoming = (EAST,WEST) if axis == 1 else (SOUTH,NORTH)
    return (((faces | adjacent) & LIMITED) == 0) | (((faces & outgoing) != 0) & ((adjacent & incoming) != 0))
