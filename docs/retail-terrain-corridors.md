# Additional Retail walking links

Reviewed on 28 December 2026 for Mainline 12.1.7.71586. See the [preparation procedure](retail-isolation.md#mainline-terrain-preview).

## Evidence and limits

A zone name alone cannot identify a traversable surface. The geography review included the
[Old Coast Road](https://warcraft.wiki.gg/wiki/Old_Coast_Road) near Jangolode Mine,
[Dreadmist Peak](https://warcraft.wiki.gg/wiki/Dreadmist_Peak) in the Northern Barrens,
and [Pyrewood Village](https://warcraft.wiki.gg/wiki/Pyrewood_Village) in Silverpine Forest.
The descriptions are contextual leads only. They neither establish this build's collision
geometry nor override a blocked cell. All added links derive from the same exact-build
Mainline terrain, structure and liquid records used for the base grid. This remains a
terrain estimate. Phase, dynamic obstacles, interiors and player access require separate evidence.

Forever keeps the directed [Shortest Path Forever](https://github.com/cjber/shortest-path-forever)
movement masks and its existing frame and floor rules. A downhill connection is no evidence
of an uphill connection. Never import a connection from another edition.

## Derivation

The regular grid remains the first choice. A cell can have a diagonal gradient above the
ordinary 2.5-yard full-width threshold even when the path along each cardinal centreline
rises much less. The additional pass measures each triangle separately. For its edge heights
a and b and the centre c, the absolute rise along the path from centre to midpoint is
|a + b − 2c| / 2. Require at most 1.25 yards for this half-step and at most 2.5 yards
across the entire edge. Additionally require the Euclidean norm of the doubled half-step
and the cross-rise to be at most 3.4 yards per 100/24-yard cell width. This is a conservative
modelling choice below 40 degrees. The actual game movement limit is unverified.

Require two usable arms for a new cell and matching facing arms on either side of every
new link. Keep the centre height limit of 250 cm, existing one-yard lateral clearance,
collision checks and hole exclusions. Require dry terrain at both ends. The packer rejects
a changed base input hash, tile layout, water mask, missing tile, lost base flag or link
into an empty cell. Additional model receipts and per-world SHA-256 digests are recorded
in the archive index. Only extra occupancy and east/south adjacency bits are retained.
The base coverage inventory excludes these additional links.

Both ends of each extra edge must fall in the reviewed full-frame
[UI map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586)
of the same world. Other candidate links from the continental build are discarded.
Overlapping maps can display the same underlying world cells.

| World | Reviewed UI map extents | Additional dry links | Additional model receipts |
|---|---|---:|---:|
| Eastern Kingdoms | Silverpine Forest, Elwynn Forest, Westfall | 34,312 | 8 |
| Kalimdor | Durotar, Northern Barrens, Dustwallow Marsh | 74,879 | 7 |

## Routing

Only an unsuccessful exact walk can use the second pass. Keep both snapped cells, including
any height checks. Try the smallest enclosing full zone on the same grid first. If a detour
needs to leave it, search the original frame with the remaining shared expansion budget.
Extra cells are transit only. They never supply new endpoints, service access, road paint,
swimming, quest completion or flight eligibility. A missing or mismatched overlay leaves
the base graph available. No game archive reader or network call is added to the application.

Run the offline tests in `scripts/Test-RetailTerrainSlopes.py` and
`scripts/Test-RetailTerrainMasks.py` alongside contributor checks. The fixed-contact
regression walks verify each step and both endpoints. The 630-case test checks connectivity
by flooding the combined cell graph independently of the ordered route search.
