# Retail data and isolation checks

## Scope

Game edition is a data boundary across the application. Shared code and a shared local database
are supported. A matching numeric map, character GUID, quest, node or item ID alone never selects
a reference across editions. Keep existing user data and never migrate a reference by relabelling it.

| Area | Boundary |
| --- | --- |
| Collector, import and visual packets | Mainline uses interface 120107 and the Retail character prefix before hashing. Identity, selected installation and observation source keys must agree. |
| Goals, notes, chats, plans, event history and preferences | Character IDs include the edition. The legacy shared strategy table stays with Forever. Retail gets a separate player profile and independent version checks. General chat has no player strategy or game catalogue. |
| Advice and lookup | Use the captured edition, version and build in each request. Preserve the publisher's original source client separately from edition. Reject mismatches before freezing lookup rows. Require positive edition and version applicability for external research. A URL alone cannot establish relevance. |
| References and UI | Use the active atlas, coordinate frames, flights, instance floors and catalogue for the selected product. Reset map selection on product changes. Keep the two update paths, manifests and local caches separate. |
| Observations | Preserve original unlock proofs only within a compatible product family. Keep fares, market observations, visits, public research and item references scoped by client. |

## Base levels

Use the selected build's UiMap ContentTuningID for standard zones. Only
when the ID is zero, accept a single full-map assignment with a valid frame,
matching world and identical AreaTable name. Keep both additional receipts
for this case. Read the positive ordered MinLevelSquish and MaxLevelSquish
fields only when both scaling offsets are zero. Do not derive a character's
scaled levels or access from these base values.

Older archives remain readable without ContentTuning. On restore, a validated
download may lack area, expansion skill or level tables present in the local
Retail package. Add only missing tables in memory when the build and every
shared DB2 file digest match. Preserve the download's travel revision, fishing
samples and all source receipts. Validate the composed archive before use.
The current and previous downloads remain unchanged until a normal refresh.
The manual update check
can identify the missing table for the same build. A new DB2 build refreshes
the table alongside UiMap. Travel-only and fishing-only changes retain the
existing table selection. A client mismatch suppresses the ranges in map
tooltips and local lookup.

## Shared local navigation

ADR 0134 applies to the automatic route and manual map preview. The selected character,
client key and atlas revision bind the host to a single compatible source set. The shared
planner connects ordered destinations to walking paths, learned taxis, fixed services
and eligible researched transport. Directions, travel notes and map geometry follow the
same result. The preview remains available independently for testing.

Retail uses the Mainline terrain archive, directed TaxiPath links, TaxiNodes coordinates
and reviewed literal Modern transport records. Both flight endpoints require learned access.
A conditional taxi also needs a current directed quote. A public base price is not a fare.
Flight time is estimated at 32 yards per second or 120 seconds across worlds. Modern costs
are time weights. An unnamed portal departure in the pinned revision can
use a destination map label only with a unique departure record, a single
outgoing portal and matching destination node and portal map IDs. Coordinates
come from the original node. Minimum level and quest conditions are checked
independently of faction on each direction. Unsupported phase, event and other restrictions exclude the service.
Public charts and local lookup expose return directions for portals, trams
and zeppelins only when the pinned Modern edge parser confirms both directions.
A return inherits the same faction, level and quest conditions. The
original record retains the source fields and each return references it.
For the pinned Modern revision and matching client, portal nodes on child
maps can appear on a parent chart with a unique, unphased frame in the
same outdoor world. Parent insets are excluded. Local records retain the
source map, original coordinates and projection receipts. Only a type 6
child with a single area assignment, no WMO group or placement and a zone
parent can supply a routing endpoint. Interior projections describe horizontal
position only. No projected portal serves as a spatial anchor for other data.
The planner does not invent a walk across unconnected terrain. Retail routes retain an
access warning. Validate them in game, especially around buildings, portals and phased areas.

## Mainline terrain preview

Use View → Map → Preview Retail roads on a covered map with Retail 12.1.7.71586.
Shift-click two points in the same map region. Blue marks likely road paint and green marks
other land candidates. Teal marks candidate water cells. Gold shows the resulting local path. On a continent map a path can
cross zone boundaries within the same frame. Use a zone map for finer selection. No walking
edge joins different worlds, separate insets, uncertain floors or disconnected components.
Changing the map or character clears the preview and cancels outstanding work.

The [coverage inventory](retail-road-coverage.md) counts each distinct terrain frame separately.
Besides outdoor worlds, a standard zone can use its own independent world grid.
Require a single full-map rectangle with unrestricted height, a world file ID,
no parent terrain and no building or group restriction. Repeated assignments
with identical geometry can describe different areas in the same frame.
Keep each world separate even when its visible name matches another zone.
This adds 30 zones on build 71586. It supplies no service access, floor links
or evidence that the player is in a particular phase.
A cell spans about 4.17 yards. A road-like diffuse texture must dominate the terrain alpha
layers to receive the road preference. Unnamed dirt and rock have no such preference.
The generator excludes liquid and hole cells from dry ground and checks
model origins and overlapping structure bounds. A directly identified decorative
[M2 model](https://github.com/wowemulation-dev/warcraft-rs/blob/main/docs/src/formats/graphics/m2.md)
can leave its origin open only for the recognized layout with empty collision bounds,
no collision arrays and no external physics or unknown chunks.
Use only reviewed MDDF placements 0x40 and 0x240 with the direct file
identifier bit. See the [placement reader](https://github.com/TrinityCore/TrinityCore/blob/master/src/tools/vmap4_extractor/adtfile.cpp)
and [model triangle reader](https://github.com/TrinityCore/TrinityCore/blob/master/src/tools/vmap4_extractor/model.cpp)
for the field conventions. Check the original model bytes in build 71586.
For version 272 require the original all-zero bounds and reviewed flags.
For version 274 accept zero bounds or, on the two reviewed layouts with
TXAC, the exact inverted empty box with minima +10,000,000 and maxima
−10,000,000. Require zero radius and zero counts and offsets for triangle,
vertex and normal data. A missing model name is allowed only with both
offset and length zero on version 274. Require complete SFID and TXID
tables. Reject duplicate chunks and unrecognized layouts, including PCOL
or PFID. This test can only remove an origin blocker. It cannot provide a
surface, open a terrain hole or remove another model's obstruction.
Structures of all sizes can be refined with transformed
triangle bounds when their position matches the placement. For triangles
spanning more than one terrain step along any axis, split all three edges
at their midpoints and retain the bounding boxes of all four pieces.
Stop after three subdivisions or when a group exceeds 65,536 triangles
in a pass. Unsplit triangles keep their full extent for the initial test. This can release empty
corners while retaining the complete surface. Incomplete model geometry retains
the conservative box. For transformed boxes covering at most 1,024 cells
in a tile, keep the fractional coordinates. For each overlapping cell
check its entire vertical span including headroom. For dry terrain, block each affected
centre-to-edge corridor with a one-yard margin on each side. Combine
obstructions from all pieces before requiring at least two clear,
slope-qualified directions. An obstruction in the central square closes
all four directions. The opposite face in the next cell must also pass.
Swimming still requires the entire cross to be clear.
The margin is an offline modelling choice and does not prove clearance
in game. Larger boxes still block every overlapping cell.

A slanted triangle's box can reach an arm without its surface reaching
that arm. Project the whole arm volume onto the triangle's unit normal
in world yards. Include the central square, floor and headroom. Keep the
block unless the interval misses the plane by more than 0.001 yards.
This is a sufficient separation test. A degenerate face, tangency or
uncertain overlap retains the original box test. Every triangle must
clear an arm before the slope and neighbour checks can admit that link.

For finite faces, also test each triangle edge against the arm box in
the XY, XZ and YZ projections. A separating axis in any projection with
more than 0.001 yards of clearance rules out contact even if the extended
plane crosses the box. Ignore zero-length projected axes. This releases
space beyond wall and roof corners while preserving contact at the edge.

The standard dry cell requires at most 2.5 yards of relief
across the centre and four corners. For greater relief, evaluate the four
triangles from the centre to each side. The two perpendicular rises over a
cell width are the height difference along the side and twice the rise
from the centre to its midpoint. Their Euclidean norm must be at most
2.5 yards. Require at least two eligible triangles and an actual link.
Every new link needs eligible triangles on both sides of the shared edge,
including across tile seams. Water cannot supply a dry triangle.
Only cardinal neighbours with a centre height difference of at most
250 cm have a land edge. A* scores a road cell at one, other land at two and water at six, with a limit of
750,000 forward discoveries. A separate destination-side check starts with
256 cells and doubles as the forward search grows, up to 131,072 cells.
Only exhaustion of the entire reverse frontier can rule out connectivity.
An intersection leaves route selection, costs and reconstruction to A*.
A missing result can mean a disconnected component or the search limit.
The preview does not verify collision clearance, bridges, interiors, phase, access or walkability.
Terrain beneath a platform can differ from the visible surface. Validate in game before using
these candidates for guidance. This preview is independent of progression, Chat and automatic routing.

For each occupied cell the archive stores one derived surface elevation in
quarter-yard bands, in the same order as the grid occupancy bits. The reader
checks the per-world digest, byte length and occupancy count before use.
It loads these bands only when a route endpoint supplies a height, for example
from the build-specific taxi catalogue. Both editions require a surface within
ten yards of that height. Retail includes 0.13 yards of rounding uncertainty
in the limit. A missing player height stays unknown. The surface grid cannot
identify which of several stacked floors the player occupies.

Both editions check the selected initial walk for a long return near an
origin with unknown height. Require at least 600 yards travelled before
returning within 40 yards at a height difference above 10 and at most
40 yards, including uncertainty at both ends. The remaining walk must
be independently routable to the original endpoint and cost less than
half the original walk. The check runs after transport selection. It
leaves the initial approach unresolved and excludes it from the displayed
time. A measured initial height keeps the full route. No vertical link
or player floor is inferred.

The shared itinerary planner can show an onward walk when the observed
start has no nearby terrain cell or lies in a small disconnected patch.
If the position includes a measured height, each candidate must match it
within the shared elevation tolerance including rounding uncertainty. Retail
rejects the fallback if a surface exists in the normal snap radius but no
surface there matches the height. Keep the start fixed unless the search exhausts
its connected component within 8,192 cells, excludes the destination and
touches no frame edge. The component may extend outside the search disc
and re-enter it. Exclude all of its cells from alternative starting points.
The radius still bounds the actual gap to the first drawn cell.
Up to eight distinct local patches within 80 yards share one bounded
search on the same game map. A candidate may never be the goal itself.
Before counting a patch against that limit, check its links. A patch
completely enclosed in the candidate set has no path to the opposite
endpoint. Drop it only after visiting every cell in the patch. A link to
the excluded exact goal counts as an exit, even inside the same search
disc. For two open endpoints the discs are disjoint. The candidate cell must
match any measured endpoint height. When identifying connected patches,
follow all valid links inside the disc, including climbs and descents
outside that height band. Such a link cannot prove an exit. Leaving a disc
qualifies a patch for the normal terrain search without establishing a route.
When several starting patches qualify, initialize each search root with
the straight-line gap in grid units weighted at the highest cell cost
and rounded up. This prevents a long omitted approach from ranking as
free. The value ranks alternatives within the same terrain search only.
The first plotted point is the chosen cell. The missing initial approach
has no geometry or travel time and the itinerary remains incomplete.
Exact destinations retain their normal location checks. Only a quest with
a positive ID in the Objective phase can use an unresolved final approach.
If the normal walk and nearby start fail, search up to eight connected
patches within 40 yards of the objective. Apply the same isolation checks
to that endpoint and skip the fallback when the objective has a known height.
When both ends need an approach, require disjoint search discs and a span
above 80 and at most 1,200 yards. Leave at least 20 yards between discs.
Try a 40-yard destination radius first. If the origin radius is still below
80 yards and no path was found, try 30 and then 20 yards for the destination,
moving the saved distance to the origin within its 80-yard cap. All pairs
and projections for this middle walk share the same 750,000-cell budget.
Draw only the connected segment, keep the sourced pin and stop before the
unresolved interaction. Boarding, turn-in and pickup points remain exact.
When a single quest objective has only a partial walk, compare its omitted
endpoint distances with the gap between two independently connected sections.
Prefer the two sections only for a strictly smaller gap on the same display
map. Preserve the approach when a ride or subsequent stop is involved.
If a single approach fails, the same independent-section display used for
quest objectives can also show the walk toward a learned flight departure
over 80 and at most 1,200 yards away. Prefer the objective when both are
available. Require a measured station height and an eligible onward ride
that reaches a planned stop within budget. The two sections share no
edge and have no ride attached. Report the gap and exclude its time.
Reaching either section cannot establish boarding or complete a stop.

If neither a single walk nor two sections using the normal endpoints are
available, a display-only search can consider nearby endpoints on walks
over 80 through 1,200 yards. Require an unmeasured origin. A measured
station must keep its height-compatible cell. Only an unmeasured quest
objective may use an alternative destination. Retain the normal radius
and isolation checks. Search all candidate roots together, with at most
8,192 cells per side in this pass. Reject intersecting searches and require
at least one entire side exhausted away from the map edge. Count the
distances from both requested endpoints to their selected cells and the
internal gap together. Reject a sum greater than half the requested span.
Keep the same dry gap, elevation, section length and projection checks as
for two sections with ordinary endpoints. Show where the walk is incomplete
and count only the drawn sections in its duration.
A failed terrain search cannot trigger additional research. When no route
starts because of a missing or ambiguous surface, movement over eight yards
can trigger a local recalculation after ten seconds. Require a current
position at most three seconds old and an in-world snapshot for this shorter
distance. Ordinary movement retains the 80-yard threshold.

### Offline preparation

The reader expands each low-resolution hole flag to its four covered cells
and reads each high-resolution hole bit directly. Every liquid layer contributes
to the exclusion mask. Use the layer's row-major bitmap within its rectangle,
or the full rectangle if no bitmap exists. Liquid object formats use the
full 8 by 8 frame. Inconsistent layer bounds exclude the entire chunk.
An independent bit per cell identifies water. Require a single liquid layer.
For freshwater, require a matching stationary object and a height-depth material.
Only the reviewed Water, Slow Water and Fast Water types without a spell effect
qualify. For coastal water, require the build's Ocean type 2 and format 42,
both height bounds at sea level, an explicit attribute record and a complete
9 by 9 depth array. Depth bytes do not represent vertex heights. Exclude deep
cells, holes, missing attributes and surfaces with invalid vertices. Require the
surface to reach the terrain centre and keep the highest terrain sample within
1.5 yards above the water. Check object and building clearance at the surface.
Limit relief across water vertices and water-to-water steps to 0.5 yards and
shore transitions to 1.25 yards. Like Forever, count swimming steps at three
times the distance for estimated travel time. This does not confirm safe passage.
Check the synthetic layouts with
`python -B scripts/Test-RetailTerrainMasks.py` and use the preparation NumPy
environment for `python -B scripts/Test-RetailTerrainSlopes.py`. The conventions are documented
in the [TrinityCore ADT structures](https://github.com/TrinityCore/TrinityCore/blob/master/src/tools/map_extractor/adt.h)
and [map extractor](https://github.com/TrinityCore/TrinityCore/blob/master/src/tools/map_extractor/System.cpp).
The input remains the pinned Mainline data. The 100-yard dry row across ADTs
778227 and 778427 and an adjacent wet row form a separate runtime regression.

Use a complete, local Mainline build 12.1.7.71586 with the active product `wow`, Python 3.14,
NumPy 2.4.2, a trusted x64 Unicode build of
[CascLib](https://github.com/ladislav-zezula/CascLib/tree/52f2edcfad3bf8ba5d88154ae6a1b79348fbe779)
configured to reject encrypted frames and the SHA-256 pinned
[community filename index](https://github.com/wowdev/wow-listfile/releases/tag/202612230304).
Only texture names referenced by the Mainline terrain are used for classification.
[Retail DB2](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586) tables in
`vendor/retail/references.zip` supply the map assignments and world file IDs.
The WDT MAID records specify the tile inputs. Use an existing empty working directory
outside the repository and keep all source assets there. Save the original
[LiquidType](https://wago.tools/db2/LiquidType/csv?build=12.1.7.71586),
[LiquidMaterial](https://wago.tools/db2/LiquidMaterial/csv?build=12.1.7.71586) and
[LiquidObject](https://wago.tools/db2/LiquidObject/csv?build=12.1.7.71586)
CSV files as `<table>.csv` in the liquid input directory. Preparation verifies
the three pinned digests before reading terrain.

```text
python scripts/Build-RetailTerrain.py <library> <_retail_> <list.csv> <work> --liquids <liquid-directory>
python scripts/Build-RetailAreaBounds.py <library> <_retail_> <work>
python scripts/Pack-RetailTerrain.py <work> <list.csv>
```

The packer checks each expected world, rejects failed tiles and verifies grid digests.
Review `vendor/retail/terrain.zip` and the regenerated inventory together. The archive contains
derived connectivity, frame definitions and file ID / SHA-256 receipts by world. The game file
index pins the archive digest. The companion reads the validated Retail data group locally.
It never needs the development tools or game archives. A different build requires new inputs.
The original Elwynn sample remains an independent regression fixture. To reproduce it, retain the
85 responses from `https://wago.tools/api/casc/{file}?version=12.1.7.71586` as `775971.wdt`
and `{file}.adt` and run `python scripts/Prepare-RetailRoads.py <source-directory>`.

[Mapzeroth Modern](https://github.com/tr0tsky0/Mapzeroth/tree/ac3786e076f24b30cb0216fbc79935124c3a2fc2/Data/Modern)
crossings have separate conditional endpoint chains and never supply road geometry.

## Retail map coverage

The reference archive includes four additional DB2 tables for local area search.
Use `AreaTable.ParentAreaID` within one game map, stopping at the first assigned
ancestor. Reject cycles and competing owners. A static AreaPOI still needs a
valid projection in that owner's frame. The area name alone provides no point.
Search can focus on a single unambiguous `WorldMapOverlay` hit rectangle divided
by the matching layer-zero dimensions from `UiMapArt` and `UiMapArtStyleLayer`.
This is a UI region. It cannot provide a navigation destination, an exploration
flag or a spawn. Zone-only matches open the map without a target.

When no overlay rectangle is available, a single unphased zone frame can
use a matching terrain area to focus search. The offline reader checks each
tile against the retained source receipts, then groups its
[MCNK area IDs](https://github.com/TrinityCore/TrinityCore/blob/master/src/tools/map_extractor/adt.h)
by game world. Merge adjacent chunks into horizontal runs and join consecutive
rows only when the entire run matches. Keep at most 512 rectangles per area,
omitting a more complex area in full. Selection frames all parts together,
but shading and local search dismissal use the individual strips. There is
no search icon at the centre of a gap. The runtime requires a unique area
name in that world, an exact client match and all strips wholly inside the map. Missing terrain,
ambiguous names, conditional maps and competing rectangles retain zone-only
search. These extents are local display data. They supply no provider
coordinates, map pins or evidence of access.

An unassigned root can also yield a local search name when the game world
has exactly one standard zone assignment, the name is unique within the
world and the complete terrain rectangle fits the zone. A missing parent,
cycle, foreign world or competing owner disqualifies this fallback. These
names disappear when terrain is unavailable. The DB2-only provider records
retain their original scope.
For a map with multiple phases, take only unconditional area IDs present on
every artwork, including the base. Discard all focus rectangles in this case.
An empty layer rules out any shared names. A directly assigned subarea must
match the assignment's game map and have a unique zone owner. A zone covering
multiple game maps may list those names without selecting a coordinate frame.

Earlier downloaded archives remain readable as a unit. Check revisions manually
in External updates to add a missing area table group at the same build.
A new DB2 build includes the whole group. Partial groups fail validation.
Terrain lookup requires a matching active atlas, character build and terrain
archive. Only metadata and frame bounds enter the request's local index.

The 12.1.7.71586 UiMap table contains 1,974 IDs. The artwork index covers 1,912.
It includes 354 of 355 dungeon views and 313 of 314 raid views. Five UI maps
have both a world and an instance presentation, so count distinct UI IDs for
overall coverage. A blank publisher name uses a numeric display label.

The atlas resolves instance floors by unique game map assignment and instance type.
A floor can have no boss or cover several terrain rectangles. Only attach normalized
journal positions when the encounter, instance and game map agree. Keep the floor's
private ID and never project it into the parent. Additional UI frames such as caves,
scenarios and battlegrounds are local display entries without inferred outdoor geometry.
Map art does not establish a player position.

Fourteen maps have a unique phase-zero image and alternate phases. The map notice
identifies the base view. These variants do not authorize a community JPEG lookup,
a flight connection or a claim about the active phase. The following 28 IDs have
no UiMapXMapArt row. A schematic preserves any independently known points. Do not
substitute a similarly named map or adjacent floor.

| UI map IDs | Missing artwork in this build |
| --- | --- |
| 1515, 1611 | The Eternal Palace and Dark Citadel, one floor each |
| 997, 1158, 1343 | Tirisfal Glades, Arathi Highlands and Darkshore variants |
| 1009, 1523, 1643 | Atul'Aman, Solesa Naksu [DNT] and Ardenweald |
| 1614–1617, 1658–1659, 1661, 1720, 1724, 2275 | Test and deprecated entries |
| 1656, 1705, 1715, 1728, 1762 | Torghast and related interiors |
| 2026, 2063, 2107, 2252, 2668 | Forbidden Reach and Dragon Isles variants and The Great Sea |

Another 34 Torghast UI maps have a link but every tile in the published base
grid is the same black image. The archives retain their receipts and omit the
empty JPEG. These IDs are 1716, 1834, 1835, 1837, 1839, 1841, 1842, 1844, 1848,
1849, 1858, 1859, 1861, 1863–1865, 1880, 1881, 1887, 1889, 1891, 1894–1896,
1899–1901, 1909, 1910, 1914 and 2009–2012. Sparse images with actual room detail
remain available. The final row of UI map 2016 uses 128-pixel-high source tiles.
Keep the uncovered margin empty to preserve the positions of the other rows.

### Preparing the map inputs

Use the same read-only Mainline storage and CascLib build as for terrain. In a
dedicated source archive outside the checkout retain the pinned Wago Tools exports
[UiMapArt](https://wago.tools/db2/UiMapArt?build=12.1.7.71586),
[UiMapArtTile](https://wago.tools/db2/UiMapArtTile?build=12.1.7.71586) and
[UiMapArtStyleLayer](https://wago.tools/db2/UiMapArtStyleLayer?build=12.1.7.71586)
as CSV files named after their tables. Keep original retrieval timestamps.
The existing flight and instance sets retain their own receipts. Reproduce the
standalone journal set with `scripts/Prepare-RetailFlightMaps.ps1 -Instance -MapId 225,2494,2497,2498,2499,2529,2530,2533,2534,2588,2589,2590,2606,2607,2608,2609,2610`.
Use `-Collect` only for intentional public input preparation.

Run `python -B scripts/Prepare-RetailMapArt.py <library> <_retail_> <source-archive>`
to verify the table hashes, read the remaining base tiles and prepare the 16 archives.
These use the UI map ID modulo 16. Each frame has a receipt with its build, map and
art IDs, grid positions, source identifiers, timestamps and hashes. The 3840 × 2560
frames are reduced to 1920 × 1280 after assembly, retaining the entire frame.
The executable indexes the archives by digest for the Retail first-use download.
Browsing remains offline. Valid manually downloaded community images retain precedence.

The contributor suite decodes the indexed images with the application reader,
checks for blank frames and compares the missing IDs against the explicit list.
Check redistribution rights, public availability at the indexed revision, live
alignment and player positions separately before release.

## Encounter Journal search

Join a named JournalEncounter to its JournalInstance and keep the journal
encounter ID distinct from DungeonEncounterID and the location row ID.
The same game map can be shared by a raid and a world journal. A floor pin
requires a matching instance map, a sourced UI floor and valid coordinates.
Only a placed sibling under the same JournalInstanceID can associate an
otherwise unplaced name with an instance. A shared MapID alone is insufficient.

Both editions group unplaced names once per instance. Selecting one opens
the instance details with no search marker. The displayed overview floor
does not identify the encounter's floor. Other named Retail journal entries
open a local text notice without navigating. The lookup data has no map,
coordinates or boss key for either kind of unplaced entry. Journal metadata
cannot establish player progress or encounter availability.

## Local flight charts

When no outdoor position exists, match the Retail taxi's game map and
three-dimensional location against local UI assignments in system zero.
Require unphased art and unconditional map visibility. All matching rows
must agree on a single map. For a pin, require identical projected points
and at least one assignment independent of a world model placement or group.
With only map agreement, show the map name in the other taxi entries list
and let search open the map for learned points without a marker.

Use the private display ID for an instance floor. Never convert a floor
coordinate into outdoor geometry or infer access, a fare or the active floor.
The main map and search use personal taxi evidence and keep visible observations
ahead of static pins. The separate flight chart retains unknown access for
unobserved nodes. An atlas for a different client build cannot supply the chart.

## Optional gathering and fishing

The [Retail catch feed](https://thesaltybobber.com/data/catch-tables-retail.json)
published on 2026-12-16 had zero zones and zero catches at retrieval
(Unix time 1798079671, SHA-256
`33FC71C130A3684D0BB58877449ABDF0E512BB55F040CD3BE615C7E100721552`).
The original response is retained with the source archives. Both HEAD and GET
reported ETag `W/"6b228fc6-83"` and Last-Modified 2026-12-16 13:19:02 UTC.
Use these validators only until a valid catalogue supplies its own receipt.
This allows a first detected change to use the normal skippable update flow.
Unknown revisions do not trigger downloads. Empty, inconsistent or older
publications cannot replace installed samples. Manual collection remains
available in External updates.

The shared parser allows up to the world catalogue size, bounded between
200 and 500 zones, with the original 2 MiB and 2,000 spot limits. Search
opens a zone only for a unique map match. A catch record retains the
publication date, retrieval time, source URL and digest. The publisher's
client build remains unknown.

View → Map → Retail gathering, fishing and vendors imports a local copy of
[CurseForge file 10215943](https://www.curseforge.com/wow/addons/matfinder/files/10215943).
The listing, ZIP filename and internal version differ. The exact digest and Retail
interface 120107 identify the reviewed input. The original ZIP stays local. Only the two
bounded static data tables are read. No code, addon installation, player file or runtime
network request is involved in importing. To exercise the optional integration test set
`RETAIL_MATFINDER_FIXTURE` to the original archive outside the workspace.

Material and pool associations are zone references. Coordinates shared by multiple zones
cannot identify individual nodes. Skill-line requirements are retained without Classic Era
suffixes. Unverified skill-up thresholds cannot produce eligible gathering markers.
Reported percentages have no sample sizes and remain separate from measured catch counts.
Keep named fishing reports even when the publisher omits a map or supplies
an ID absent from the world atlas. Preserve an unmatched positive ID as
reported metadata only. Both catalogues disable map opening on these rows.
The local fishing lookup retains their names without attaching a map ID,
position, measured count or inferred floor.

The fishing catalogue lists imported zones and pools alongside any measured
samples. Only measured rows have Recorded and Spot sample values. The map
search opens a zone when only an association is known. A MatFinder gathering
object can also supply a pin when its zone and coordinates are unique and
its name, expansion and required rank match a single skill rule.
A fishing object can supply a reported position if its area text matches
one zone name exactly, its ID maps to one name and position, and the zone
has a single unphased artwork. Coordinate conflicts and multi-zone labels
remain unplotted. The same observed Fishing requirement applies to these
landmarks and GatherMate2 schools. The zone records expose no coordinates.
Search accepts the reported object or pool name as well as the item name.
An association opens the zone without creating an eligible gathering pin.
Profession, Skill and ProfessionMastery objectives check the exact skill ID
and retain the timestamp and hash of the section that supplied its rank.
Equally recent conflicting ranks cannot supply proof.
Check the observed expansion skill, availability and actual catches in game. The exact source
build is unknown. A new archive requires review.

The same optional archive supplies material vendor reports. Keep vendor NPC
IDs separate from gathering object IDs. An item can have several sellers.
Use a zone only when the publisher map ID and label match the Retail atlas.
A pin additionally requires an unconditional zone with a single unphased
artwork and a consistent name, map and coordinate across all reports for
that NPC. Missing positions and disagreements prevent a pin. Keep reported
prices and access requirements as text. They establish neither current stock
nor affordability. The local lookup retains the source digest and requires
current build verification. Map links require the matching Retail client.

The same dialog accepts both original GatherMate2 ZIPs listed in the
[notices](../THIRD-PARTY-NOTICES.md). Select them together in either order.
The importer verifies both digests before storage and reads only literal
names and Retail position tables. The map shows one reported point per
occupied cell in a 10 by 8 grid for each type and name. Local reference
lookups return at most 20 such positions per group. Fishing schools require
observed fishing and supply no catch statistics. Map search and request-owned
local lookups can match an item to an eligible reported site by exact map,
object name and profession requirements. MatFinder positions also require
the same object ID. The lookup retains MatFinder's source and digest separately
from the position evidence. These associations do not verify a catch, a
current spawn or the publisher build. Set `RETAIL_GATHERING_FIXTURE`
to a directory outside the workspace containing `GatherMate2-1.52.7.zip`
and `GatherMate2_Data-v42.0.zip` for the optional integration test.

For gathering reports without a verified trivial rank, require an unambiguous
object name, map, profession, expansion skill line and minimum rank. Apply the
character filter before showing results. Require at least three distinct
reported positions inside the same named area on the matching terrain build.
This conservative threshold limits isolated reports and does not establish
independent observations. Search shades only the matching terrain strips.
A normal place search may still use the artwork hit rectangle. That
rectangle cannot establish that a material report falls in the area.
Conditional maps and interior extents cannot supply a terrain match.
The material lookup returns up to 20 distinct area names, their total and
source receipts without exposing those positions. A site result takes priority
over areas in search, followed by zone-only evidence.

Rebuild the 208 gathering skill rules with
`python -B scripts/Prepare-RetailSkillLimits.py <source-directory>` using
the three pinned CSVs listed in the script. Older atlases without SkillLine
cannot supply gathering pins. Variants must agree on the expansion and minimum
rank. If skill gain depends on the variant, hide the marker until the observed
training cap or the highest trivial rank is reached. Never reuse the base
profession rank or the rank from a different expansion.
