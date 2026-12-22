# ADR 0125 — Approximate instance room highlights

The Product Owner authorized a local translucent gold highlight for an observed
subzone in dungeons and raids. This extends ADR 0119 beyond floor selection.
The existing exact player marker takes priority. A highlight represents a named
area of the diagram. Its yellow outer rim pulses over a fixed outline without
changing the viewport. It supplies no player coordinates, navigation origin,
arrival, quest progress, inference request or new game observation.

Use the existing character and instance association and original observation
time. While following, show the outline for up to 180 seconds, matching the
saved location display threshold. Ignore future, missing, superseded or
unavailable names. Require an unambiguous diagram across the physical instance
or a unique supported map identity from the same observation. A tie resolved
only by the floor selector or title priority cannot authorize a highlight.
Keep manual browsing independent. Discard the outline on character or art
changes. Retain the floor and name display when no outline is justified.

## Reference data

The [room audit](../instance-room-audit.md) lists the reviewed names. Each
outline in vendor/maps/instance-rooms.json is a hand-traced approximation
from the corresponding bundled Forever Map diagram (Blizzard / Exehn,
source build 1.60.1.70938). Pairs of integers run from the top left of a
420 by 280 diagram, scaled with the entire map during pan and zoom. Matching
uses the game map ID and the existing reviewed artwork hashes, including
corresponding fallback drawings. Updated artwork needs separate review.
The original atlas manifest and snapshots retain attribution and timestamps.
Labels are English. The game may return different names or no name at all.

## Verification

Exercise the bundled and fallback diagrams, duplicate labels, stale and
missing data, manual floor changes and actual WinForms painting using
synthetic observations. Live room transitions and geographic accuracy
require separate in-game verification. No addon change is needed.
