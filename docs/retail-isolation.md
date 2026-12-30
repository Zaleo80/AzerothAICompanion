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
python scripts/Build-RetailTerrain.py <library> <_retail_> <list.csv> <corridor-work> --liquids <liquid-directory> --corridors --worlds 0 1
python scripts/Pack-RetailCorridors.py <corridor-work>
```

The last two commands use a separate empty directory and the same Mainline inputs.
They retain the base grid and add [transit-only terrain links](retail-terrain-corridors.md)
for the Eastern Kingdoms and Kalimdor. Rebuild them after packing the base terrain.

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

The 12.1.7.71586 UiMap table contains 1,974 IDs. The base artwork index covers
1,912. The exploration composites bring display coverage to 1,946 distinct IDs.
It includes 354 of 355 dungeon views and 313 of 314 raid views. Five UI maps
have both a world and an instance presentation, so count distinct UI IDs for
overall coverage. A blank publisher name uses the parent area's name when available.

The atlas resolves instance floors by unique game map assignment and instance type.
A floor can have no boss or cover several terrain rectangles. Only attach normalized
journal positions when the encounter, instance and game map agree. Keep the floor's
private ID and never project it into the parent. Additional UI frames such as caves,
scenarios and battlegrounds are local display entries without inferred outdoor geometry.
Map art does not establish a player position.

The map bar shows Stormwind City and Orgrimmar for their reviewed Horrific
Vision maps. Stormwind UI maps 1470 and 2404 appear under **Map version**
on Stormwind City (84). Orgrimmar UI maps 1469 and 2403 appear under
**Map version** on Orgrimmar (85). These display families use the original
Retail assignment records and the scenario world's cosmetic parent.
Assault on Broken Shore (858) is a version of Broken Shore (646). Its
source uses world 1666, assignment 44622 and art 883. The scenario world
names the Broken Isles as its cosmetic parent and uses the published
Broken Shore viewport. [Blizzard's scenario description](https://worldofwarcraft.blizzard.com/en-us/news/20602168).

The **Legion Command Ship · Interior details** preview is available under
**Map version → Terrain details** on Broken Shore and its Assault on Broken
Shore version. Mainline world 1695 places model 10057 at the two published
scenario objective positions in the original Assault on Broken Shore
viewport. The preview uses four original minimap tiles for groups 48106
and 53052. The ship's exterior shell lacks minimap image tiles. The
preview has no position transform. Reproduce it with `--phase-overviews`.
[Assault on Broken Shore](https://www.wowhead.com/quest=46734/assault-on-broken-shore),
[WoW-Pro's scenario objective positions](https://www.wow-pro.com/broken-shore-armies-of-legionfall-guide/).

Broken Shore (646) also offers **The Highlord's Return · Twisting Nether**
under **Map version → Terrain details**. Mainline WDT 1544153 and placement
16822583 identify the playable arena's root model 9806, group 46454 and
area 8538. The four original model minimap tiles match 97.83% intersection
over union with rendered MOPY faces at the native scale. The surrounding
terrain minimap tile is unavailable. The model-local artwork has no
player-position transform. Reproduce it with `--phase-overviews`.
[Blizzard's Mage Tower overview](https://worldofwarcraft.blizzard.com/en-us/news/23736141).

Black Rook Hold (754, The Rook's Roost) offers **End of the Risen Threat ·
Exterior** under **Map version → Terrain details**. Live Mainline queue
1471 links scenario 1281 to world 1710. WDT 1561681 tags the terrain with
Black Rook Hold area 8583 from the standard dungeon world 1501 and places
the fortress model 1135232 as object 16932868. The minimap visible in the
final-stage screenshot matches the original exterior terrain at 0.950
normalized color correlation. The preview uses four native tiles at
that location. Individual scenario rooms remain unverified and the
preview has no position transform. Reproduce it with `--phase-overviews`.
[Blizzard's challenge overview](https://worldofwarcraft.blizzard.com/en-us/news/23736141),
[Icy Veins final-stage screenshot and guide](https://www.icy-veins.com/wow/end-of-the-risen-threat-a-legion-timewalking-mage-tower-guide).

The Worgen starting zone (179) opens as a version of Ruins of Gilneas
(217). Ruins of Gilneas City (218) offers the starting city (202) and
the Worgen heritage scenario (1577). The pinned live assignments attest
the peninsula and city viewports across the outdoor world, starting
world 654 and heritage world 2211. The battleground (275) has its own area
and map family. [Gilneas starting zone](https://warcraft.wiki.gg/wiki/Gilneas_(starting_zone)),
[Gilneas reclamation](https://news.blizzard.com/en-us/article/24053287/take-flight-seeds-of-renewal-is-now-live).

The Arathi Highlands **Void Zone** (2257) uses the separate physical world
2695 and artwork 1865. Its two assignments share the published Arathi
Highlands (14) viewport. The **Midnight campaign finale** (2443) is a version
of the Midnight Silvermoon City map (2393). The finale uses physical world
2907 and artwork 1965. Its viewport matches the Midnight city within 0.005
world units. World 2907 names the Eastern Kingdoms as its cosmetic parent.
The pinned artwork receipts include all 12 Void Zone tiles and all 150
campaign finale tiles. These art IDs have no exploration layers in either
the pinned WorldMapOverlay table or Leatrix Maps 12.1.26.
[Retail physical map IDs](https://warcraft.wiki.gg/wiki/MapID),
[Retail map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).

Arathi Highlands offers **Rise of the Red Dawn** (2372) and **Catch Up
Experience** (2451). Tirisfal Glades offers **Return to Lordaeron** (2070).
BtWQuests: The War Within 11.6 identifies the Rise of the Red Dawn
questline. Each version retains its original UI map and assignment. The menu's
**Client terrain map** opens the corresponding native view. The two
Arathi phases each use 30 original tiles from worlds 2796 and 2927.
Return to Lordaeron shows all 25 tiles in its world 2532 viewport,
fitted to the terrain around Brill and the ruins. Its visible crop carries
no coordinate transform. The five empty cells in each Arathi frame
and the 38 in the Tirisfal frame have no terrain or minimap records.
The **Void Zone** version also offers all 35 original terrain tiles from
world 2695. Both published Void Zone assignments use the same rectangle.
Reproduce the views with
`Prepare-RetailMinimapFrames.py <source-directory> --terrain-versions 2070 2257 2372 2451`.
[Rise of the Red Dawn](https://warcraft.wiki.gg/wiki/Trouble_in_the_Highlands),
[BtWQuests: The War Within 11.6](https://www.curseforge.com/wow/addons/btwquests-the-war-within/files/9950100),
[Catch Up Experience](https://worldofwarcraft.blizzard.com/en-us/news/24263354),
[Return to Lordaeron](https://www.wowhead.com/storyline/return-to-lordaeron-1294).

The Black Empire campaign uses separate authored versions of eight raid and
dungeon floors. **Map version** groups each pair on its own floor. This includes
Blackwing Descent (285/1538 and 286/1539), Halls of Origination's Four Seats
(299/1542), Mogu'shan Palace (453/1544 and 454/1545), and Mogu'shan Vaults
(471/1547, 472/1548 and 473/1549). The pinned live WDT and object files place
the same native root at the same transform within each pair. The floor names,
WMO groups and display rectangles agree across the two physical worlds. An
exact scenario location opens its own illustration. Coordinates remain scoped
to the source world and map ID.
[Beginning the Descent](https://www.wowhead.com/quest=57290/beginning-the-descent),
[The Halls of Origination](https://www.wowhead.com/quest=56209/the-halls-of-origination),
[The Engine of Nalak'sha](https://warcraft.wiki.gg/wiki/The_Engine_of_Nalak%27sha).

The same menu includes five further authored scenario versions with
independently scoped model assignments. The Vault of Lights (297/1540),
Tomb of the Earthrager (298/1541) and Throne of Ancient Conquerors
(455/1546) use the Black Empire campaign layouts. The Trial at the Temple
adds the Temple of the Jade Serpent (429/791) and The Scrollkeeper's Sanctum
(430/792). Each association verifies the original artwork, both physical
worlds, floor names and the reviewed shared WMO groups at the source
placements. The approved group subsets identify the related floors.
The map uses the source illustration's own scope and coordinates.
[The Halls of Origination](https://www.wowhead.com/quest=56209/the-halls-of-origination),
[The Engine of Nalak'sha](https://warcraft.wiki.gg/wiki/The_Engine_of_Nalak%27sha),
[The Trial at the Temple](https://www.wowhead.com/quest=42765/the-trial-at-the-temple).

The Frozen Throne (192/701) in Icecrown Citadel offers the **Legion artifact
scenario** artwork for both quests that use physical world 1480. Retail
12.1.7.71586 assigns art 197 to the raid and art 725 to the scenario. The
raid's full-frame assignments omit placement IDs. Its native WDT 820428
and scenario WDT 1122982 place both shared room models at the same
positions. The association requires both raid groups, all four scenario
placement/group pairs and matching horizontal viewport bounds. Exact
scenario locations keep map 701 and its source coordinates.
[The Call of Icecrown](https://warcraft.wiki.gg/wiki/Quest:The_Call_of_Icecrown),
[The Frozen Flame](https://warcraft.wiki.gg/wiki/The_Frozen_Flame),
[Retail map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).

The Legion introduction's Hiding in the Stacks scenario adds four Karazhan
versions (350/794, 352/795, 353/796 and 359/797). The original raid and the
scenario place the same native root 108559, model 4449, on WDT 834192 and
1271904 respectively. Each pair uses the same assigned room groups. The
Banquet Hall and The Guest Chambers retain their original breadcrumbs and
show The Grand Ballroom and The Opera Hall in their version labels.
[Hiding in the Stacks](https://www.wowhead.com/quest=40755/hiding-in-the-stacks),
[Archivist Elysiana](https://warcraft.wiki.gg/wiki/Archivist_Elysiana),
[Retail replay availability](https://us.forums.blizzard.com/en/wow/t/calling-of-the-council-quest-broken/2335473).

Ulduar's shared quest scenario on world 1579 adds authored versions of the
Antechamber (148/744), Spark of Imagination (151/745) and Inner Sanctum
(149/746). The last version is named The Observation Ring. Mainline WDT
825015 and 1325930 place root 112553 at the same transform. The scene
uses explicit placement 14279660 for the shared groups. The raid's
legacy assignments omit placement IDs. The raid floors are nested under
Ulduar map 147, which shares The Storm Peaks parent 120 with the scenario
floors. Both instances keep the coordinates of their original authored maps.
[The Diamond King](https://www.wowhead.com/quest=42970/the-diamond-king),
[The Creator's Workshop](https://www.wowhead.com/quest=42158/the-creators-workshop),
[Spark of Imagination](https://www.wowhead.com/quest=54918/spark-of-imagination).

Daggerspine Point (2594, art 2089) and Broken Throne (2585, art 2090)
appear as **Map version** choices on Eversong Woods (2395) and Zul'Aman
(2437). Blizzard identifies their geographic zones, and HandyNotes
1.4.1 identifies the exact scenario UI maps. The pinned Retail assignment
rows bind each cropped illustration to its own scenario world and the
appropriate ordinary map. Both original zone maps keep their own coordinates.
[Blizzard's Ritual Sites overview](https://worldofwarcraft.blizzard.com/en-us/news/24244461),
[HandyNotes: Ritual Sites 1.4.1](https://www.curseforge.com/wow/addons/handynotes-ritualsites/files/8640500/additional-files).

The Isle of Quel'Danas (2424) offers **Parhelion Plaza** (2565, art 2068)
and **The Sunwell** (2566, art 2069) alongside its other map versions.
Retail 12.1.7.71586 binds the plaza's complete cropped frame to area
16211, whose parent is the scenario island's area 16182. The Sunwell's
assignment uses placement 64673046 and group 73556. WDT 6378051 places
root 6029193 there with name set 2, which resolves to The Sunwell.
Both views retain the published UI frame and original map ID.
[Parhelion Plaza](https://www.wowhead.com/zone=16211/parhelion-plaza),
[From Darkness, Light](https://www.wowhead.com/quest=90867/from-darkness-light),
[HandyNotes: Midnight v177](https://www.curseforge.com/wow/addons/handynotes-midnight/files/9959287).

Undercity (90) offers **Battle for Lordaeron** (998). The scenario uses
its own physical map 1760, WDT 1629013 and placed Undercity model
1783532. Its full-frame assignment 45135 identifies placement 17935826.
The two UI maps share artwork 95 and keep separate marker coordinates.
[Battle for Lordaeron (Alliance)](https://warcraft.wiki.gg/wiki/The_Battle_for_Lordaeron),
[Battle for Lordaeron (Horde)](https://warcraft.wiki.gg/wiki/The_Battle_for_Lordaeron_(Horde)).

The Black Temple raid offers **Pursuing the Black Harvest** on its exterior
and seven interior floors (339–346 and 490–497). Its exterior maps use
full-frame terrain assignments 42028 and 42686 and matching horizontal
bounds. The two exact-build worlds place root 108713 at matching
transforms. All seven interiors match their respective room groups and
viewports. Their individual art records contain the same rendered pixels.
The exterior illustrations have small visible differences.
[Warlock Green Fire quest](https://www.wowhead.com/guide/warlock-green-fire-quest-6113).

**Dragon Keeping** appears on The High Gate (704/2230) and Halls of Valor
(705/2231). Retail 12.1.7.71586 assigns both worlds the same art, room
groups and viewport on each floor. The regular dungeon and quest scenario
retain their distinct placements and native map IDs.
[Dragon Keeping](https://www.wowhead.com/quest=76465/dragon-keeping).

Seven additional quests use their own authored dungeon or raid frames
in Retail 12.1.7.71586. Each keeps its native map ID and marker coordinates.

| Geographic floor | Quest version | UI map | Art |
| --- | --- | --- | --- |
| Black Temple · Temple Summit (346) | Confrontation at the Black Temple | 759 | 784 |
| The Arcway (749) | All In | 798 | 823 |
| Halls of Valor (705) | The Trial of Rage | 829 | 854 |
| Throne of the Four Winds (328) | Gathering of the Storms | 857 | 882 |
| The Eye of Eternity (141) | Dispersion of the Discs | 881 | 906 |
| The Azure Vault · Upper Chamber (2074) | The Last Conflict | 2183 | 1735 |
| Darkflame Cleft (2303) | New Candle, New Hope | 2304 | 1875 |

The first four pairs and Darkflame Cleft use the same placed native
root and matching transforms in the standard and quest worlds. The
Shaman version's 29 assigned model groups occur in the standard raid.
The Eye of Eternity quest uses group 24890 on a relocated, rotated copy
of root 248278. The Azure Vault pair assigns group 67794 to the same
location with distinct native roots and authored extents. It uses the
scenario image and its own frame for exact quest links.
[Confrontation at the Black Temple](https://www.wowhead.com/quest=42921/confrontation-at-the-black-temple),
[All In](https://www.wowhead.com/quest=43567/all-in),
[The Trial of Rage](https://www.wowhead.com/quest=46207/the-trial-of-rage),
[Gathering of the Storms](https://www.wowhead.com/quest=46792/gathering-of-the-storms),
[Dispersion of the Discs](https://www.wowhead.com/quest=45354/dispersion-of-the-discs),
[The Last Conflict](https://www.wowhead.com/quest=72950/the-last-conflict),
[New Candle, New Hope](https://warcraft.wiki.gg/wiki/New_Candle%2C_New_Hope).

The pet battle dungeons in Gnomeregan (227/840, 228/841 and 229/842)
and The Deadmines (291/835 and 292/836) share their original room groups
and have distinct authored art. The shapes of their authored frames agree
across the original and scenario worlds. The pet battle maps use generic
floor numbers in their version labels. The maps bar retains the named
geographic floors.
[Gnomeregan pet battle dungeon](https://worldofwarcraft.blizzard.com/en-us/news/22808930),
[Deadmines pet battle dungeon](https://www.wowhead.com/guide/pet-battle-challenge-dungeon-deadmines).

Wailing Caverns (279/825) and Stratholme's Gauntlet (318/1505) also offer
**Pet battle dungeon**. In Retail 12.1.7.71586, the Wailing Caverns scenario's
11 assigned WMO groups occur in the standard dungeon. The scene uses root
109567 and its own artwork (850). Stratholme's pet battle and
**Stirring in the Shadows** (827) versions share the Gauntlet's native
root 110159, placement transform and viewport. They share 39 and 38 of the
Gauntlet's assigned groups respectively, and use distinct art 1299 and 852.
The Paladin scenario's client parent is Western Plaguelands (22). Both
scenarios appear with The Gauntlet under the standard Eastern Plaguelands
parent (23). Exact links keep their native map IDs and coordinates.
[Wailing Caverns pet battle dungeon](https://worldofwarcraft.blizzard.com/en-gb/news/20517028/a-call-from-the-caverns-pet-battle-dungeon-preview),
[Stratholme pet battle dungeon](https://www.wowhead.com/guide/stratholme-pet-battle-challenge-dungeon),
[Stirring in the Shadows](https://www.wowhead.com/quest=45770/stirring-in-the-shadows).

The Blackrock Depths pet battle dungeon (1578, art 1345) uses the
Detention Block (242, art 253) viewport. Its complete illustration
retains the Detention Block's layout with different room details.
The standard WDT 780172 places root 108299. Scenario WDT 3083220 places
the rebuilt root 2159768 at placement 26617473. The match checks all 19
full-frame assignments on each map and the identical viewport. The
Shadowforge City floor retains its separate layout. All four scenario images
use the complete published 1002 × 668 frame. The Retail overlay table has no
separate exploration layers for these four art IDs.
[Blackrock Depths pet battle dungeon](https://worldofwarcraft.blizzard.com/en-us/news/23232342/new-pet-battle-dungeon-blackrock-depths),
[OpenMap 0.8.19.2 Retail](https://www.curseforge.com/wow/addons/openmap/files/10415842).

Throne of the Tides (322/742 and 323/743) uses the Abyssal Maw artwork for
the Legion artifact quest. The native placement of root 306105 agrees
across the dungeon and scenario, and the original floor names remain in
the maps bar. The Arcatraz (269/889 and 270/890) uses separate art and
shifted viewports for Foiling the Legion's Jailbreak. Its dungeon and
scenario share root 112067 and the verified room groups. Exact links open the scenario map
and retain its source coordinates.
[The Dark Queen and the Sea](https://warcraft.wiki.gg/wiki/The_Dark_Queen_and_the_Sea),
[Foiling the Legion's Jailbreak](https://www.wowhead.com/quest=47134/foiling-the-legions-jailbreak).

Slayer's Rise keeps its outdoor map 2444 in the Voidstorm breadcrumb and
lists battleground map 2397 under **Map version**. Blizzard identifies the
same location in both modes. The outdoor assignments 68793 and 69322 use
world 2771 and art 2066. Battleground assignment 68580 uses world 2799 and
art 1934. The illustrated frames share landmarks and use different crops.
Both complete twelve-tile grids remain on their respective UI maps.
[Blizzard's Slayer's Rise preview](https://worldofwarcraft.blizzard.com/en-gb/news/24223778/toma-las-armas-con-las-actualizaciones-del-jcj-para-midnight).

Each version retains its own selected map ID, artwork and coordinate
frame. An exact quest or advice location opens its assigned UI map.

Fourteen maps have a unique phase-zero image and alternate phases. The map notice
identifies the base view. The existing map version menu opens 19 alternate
map/artwork pairs in an image preview. Two art IDs for The Lost Isles share
identical base pixels and have different exploration layers. The menu shows
thumbnails for unnamed phase art and minimap details. The atlas uses phase IDs
from UiMapXMapArt internally and groups phases that share art. Each archive entry
must match the selected atlas build, UI map ID and artwork ID. Previews display
only the artwork. The primary map continues to use its original coordinates and
navigation state. Ten previews across eight maps use exploration overlays
authored for the selected alternate art ID. The other nine use their base frames.
Gilneas art 216 restores the complete Northgate Woods overlay. Overlay 2799
links the native right edge as the bottom row and omits both bottom tiles.
The matching exact-build overlays 2785 and 2813 establish the 282 × 298
rectangle at the same offset for the same area. The renderer applies that
grid using the four textures from the art 216 phase only. The receipt
preserves the published dimensions and corrected tile placement.
[Native bottom-left tile](https://wago.tools/api/casc/438554?download&version=12.1.7.71586),
[native bottom-right tile](https://wago.tools/api/casc/438555?download&version=12.1.7.71586).
Thaldraszus (2025) uses the original Temporal Conflux terrain grid in the
standard revealed frame. Both Revendreth maps (1525 and 1688) use the intact
terrain grid and retain their independent **After The Master of Lies** previews.
The [pinned Mapster review](https://github.com/Nevcairiel/Mapster/blob/6e0410ca82e208d24a0e3cd097a8a06dade3c711/FogClearData.lua)
identifies the matching rectangles and original texture filenames. The
[community listfile](https://github.com/wowdev/wow-listfile/releases/tag/202612280032)
resolves the filenames to file IDs. The artwork comes from native Retail
12.1.7.71586 textures. The receipts preserve the overlay IDs, condition IDs,
source references and hashes of the verified row-major tile grids.
Twenty-eight IDs have no UiMapXMapArt row. Six of those
now display native minimap imagery cropped to their own published assignment.
The Eternal Palace (1515), Ardenweald (1643), Vestibule Of Eternity (1715) and
Torghast, Tower of the Damned (1762), and Dragon Isles (2063) keep their individual UI IDs and source
worlds. The Great Sea (2668) displays the Eastern Kingdoms illustration
(13, art 14). The two primary assignments share the same world and exact full
viewport, so the companion can use the illustrated frame with The Great Sea's
own map ID. **Map version → Client minimap (partial)** opens the original
terrain view, which extends beyond the Eastern Kingdoms' WDT tile grid.
Search distinguishes same-named
Retail maps by map type, expansion or parent area. Placement and route evidence
still come from the existing observation and navigation sources.
On UI map 1715, **Map version → Chill's Reach** opens the original illustration
on UI map 1717, art 1437. Both have a single terrain assignment with identical
canvas bounds on Maldraxxus Broker Islands (world 2368, WDT 3493361). The
frozen basin and the surrounding spires match the two native minimap tiles.
The maps bar shows **Chill's Reach** for both views. The illustration offers
**Client minimap** under **Map version**. Direct map links open their
original UI map ID, and each map keeps its own area identity. The similarly
named Bastion location is a different area. The Eternal Palace's unscoped raid overview has no matching standalone illustration.
[Chill's Reach](https://warcraft.wiki.gg/wiki/Chill%27s_Reach),
[Vestibule of Eternity in Bastion](https://warcraft.wiki.gg/wiki/Vestibule_of_Eternity).

Torghast overview 1762 and the **Mort'regar illustration** on map 1987 both
show the same platform and bridge layout. Their current assignments 52474
and 65998 use physical map 2162, with each viewport boundary less than
0.52 yards apart. Map 1762 names the Torghast parent area 10472. The
illustrated map names the Mort'regar area 13412. The map version selector
opens both original IDs. Each view retains the artwork and coordinates of
its own assignment.
[Mort'regar](https://www.wowhead.com/zone=13412/mortregar),
[Retail map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).

**Map version → Terrain details** on Nazjatar opens Gate of the Queen and
The Royal Approach as separate native terrain images. The Gate preview is
also available from The Eternal Palace's unscoped raid overview, with an
Exterior label. The Gate and The Royal Approach belong to Nazjatar assignment
45973 on physical map 1718, WDT 1574136. Their terrain chunks establish
AreaTable records 10546 and 11383. The renderer retains the original tiles
and checks 81 and 41 matching terrain chunks respectively. The raid overview
on physical map 2164 and its eight authored floor illustrations retain their
own artwork and coordinate frames.
[The Eternal Palace entrance](https://warcraft.wiki.gg/wiki/Eternal_Palace),
[Wowhead Nazjatar map guide](https://www.wowhead.com/guide/comprehensive-nazjatar-guide).

The **8.1 Darkshore Outdoor Final Phase** view opens under **Map version**
on Darkshore (62). It displays its own terrain overview on UI map 1343.
The source uses all 89 original minimap tiles in the exact Retail WDT for
physical map 2131, `DarkshoreOutdoorPhase`. Assignment 46024 on the standard
Darkshore UI map references AreaTable 10288 on the phase's physical map.
The terrain retains 2,613 chunks with that area ID. The phase's own UI map
has no assignment or illustration. The overview keeps the native tile
positions and aspect ratio in the WDT grid. Unindexed cells stay empty
and the view carries no world-map coordinate transform.
[UI map 1343](https://warcraft.wiki.gg/wiki/UiMapID),
[physical map 2131](https://warcraft.wiki.gg/wiki/MapID),
[community listfile](https://github.com/wowdev/wow-listfile/releases/tag/202612280032).

Solesa Naksu [DNT] (1523) opens an unpositioned terrain overview. The unique
matching world 2246 has an indexed WDT and a single 512 × 512 minimap tile.
All 256 chunks in the indexed ADT identify area 10887. The sourced image
provides no UI map transform or evidence of current player access. Reproduce
it by passing the directory containing `solesa-2246-native-sources.zip` to
`Prepare-RetailMinimapFrames.py` with `--solesa-overview`.
[Retail UI map inventory](https://warcraft.wiki.gg/wiki/UiMapID).

Atul'Aman (1009) and Ardenweald Covenant Chapter 2 Scenario (1720) open
their complete native dungeon illustrations. Torghast Entrance (1705) and
the legacy Torghast Map Floor 10 (1656) have partial model minimap imagery.
Their assignments match the exact Mainline model placements. Eight more
records lack a base illustration or archived map image. Five show client
terrain or model artwork. Three have a separate regional overview while
browsing without position data. A position, marker or route restores the
schematic so the overview never receives geographic overlays.

| UI map IDs | Display in this build |
| --- | --- |
| 997, 1158 | Regional overviews from Tirisfal Glades (18) and Arathi Highlands (14) |
| 1615 | Deprecated entry with three native model details |
| 1658 | Original terrain fragment for the legacy Torghast test floor |
| 2275 | Complete original terrain grid for Khaz Algar underground |
| 1724 | Original Vortrexxis interior and a separate exterior model preview |
| 1728 | Two native model details for The Runecarver |
| 2252 | Regional overview from Dragon Isles Adventure Map (2057) |

The preview list requires the exact Retail build, matching UI names, type,
system and background atlas, a verified source assignment and original
base art record, and no UI assignment or art link on the selected map.
The archived pictures retain their original IDs and receipts. These are
labelled regional references only. The three previews do not create map
versions, links, playable destinations or transforms. Missing artwork
leaves the schematic available.

A separate audit checked map artwork links and assignments for records
997, 1158, 1658, 2252 and 2275 in seven live Retail
snapshots from 8.0.1.28153 through 11.0.2.56110 and in 12.1.7.71586.
None of those snapshots assigns a geographic illustration to those IDs.
Only 1658 has assignments in the sampled builds. The 148 rows reference
107 Torghast model placements. A scan of all 2,294 readable object files
indexed by the current world WDT 2461919 found one matching placement,
covering two assignment rows. The 32 object files covering the published
viewport in live 9.0.2.36639 resolve the same placement. The remaining
records lack a geographic viewport
in the checked snapshots. The named geographic variants use their own
map records. The current UiMapLink, UiMapGroupMember and UiMapFogOfWar
tables also have no entries for 997, 1158, 1658 or 2252.
[Early artwork links](https://wago.tools/db2/UiMapXMapArt?build=8.0.1.28153),
[Archived assignments](https://wago.tools/db2/UiMapAssignment?build=11.0.2.56110),
[Current assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586),
[map links](https://wago.tools/db2/UiMapLink?build=12.1.7.71586),
[map groups](https://wago.tools/db2/UiMapGroupMember?build=12.1.7.71586),
[fog records](https://wago.tools/db2/UiMapFogOfWar?build=12.1.7.71586).
Yatlas 2.1.0, using Mainline build 12.1.7.71423, also has no zone bounds for
997, 1158 or 2252. Its bounds for The Great Sea (2668) match the current
assignment and extend beyond the indexed terrain grid.
[Yatlas 2.1.0](https://www.curseforge.com/wow/addons/yatlas/files/10384468).

The legacy test floor (1658) displays the verified partial terrain as its
fallback when no complete artwork is available. The same image opens under
**Map version → Terrain details → Torghast · Legacy floor fragment**.
The four original minimap tiles are
indexed by the current Retail WDT. Two contain the connected floor and
match the original texture of the surviving placement on 346 opaque
pixels. The view also shows the connected section beyond the edge of
the old map frame. The fragment uses its own crop and has no player-position
transform. A missing or mismatched terrain archive leaves the schematic
available.
Reproduce it with `Prepare-RetailModelMinimaps.py`, the pinned placement
receipt under `wmo-1658` and the original tiles in `verified-floor-fragment`.
[Shadowlands alpha map inventory](https://www.wowhead.com/news/shadowlands-alpha-build-34081-preamble-currencies-strings-followers-312107).

The Retail 12.1.7.71586 catalogue comparison resolved 1,973 of 1,974
native UI map IDs, including instance floors under their native IDs.
The linked-art audit found one record outside the browsable catalogue.
Twisting Nether (645), art 668, maps to world 1462 and The Master's
Promontory (7577). The documented quest scene on that map stayed in the
Legion alpha. It does not enter the playable coverage count.
[AreaTable](https://wago.tools/db2/AreaTable?build=12.1.7.71586),
[Nether Crucible scene](https://warcraft.wiki.gg/wiki/Nether_Crucible#Alpha_version).

Gnomeregan world 1683 has a native placement and a queue record, 1416.
That record identifies **Imminent Launch**, scenario 1220, a Mage Tower
challenge that did not ship. It is outside the playable coverage count.
[Retail queue records](https://wago.tools/db2/LFGDungeons?build=12.1.7.71586),
[Imminent Launch](https://warcraft.wiki.gg/wiki/Imminent_Launch).

The Retail edition of HandyNotes: MapNotes 3.8.4 identifies 397 maps
with dungeon interior pins and 143 maps with entrance pins. Every
referenced UI map opens in the companion with standard or verified
artwork. The three unassigned variants and the detail-only entries have no pins in
those two addon tables.
[HandyNotes: MapNotes 3.8.4](https://www.curseforge.com/wow/addons/mapnotes/files/10599550).

The Forever edition of Atlas Dungeon Locations 1.55.01 lists 35 named
instances and the Blackrock Mountain approach. Its public release archive
has SHA-256 `d344514ea681ba0bcb15fc327bf1e56e0a627dc7e5607b656699af27fafa86f5`.
The instance names in `Data-ClassicForever.lua` resolve to 34 distinct
physical maps in the companion. All 80 matching floor records displayed
artwork or original minimap imagery in the map canvas for Forever
1.60.1.71619. The Blackrock Mountain approach opens as an interior preview
from Searing Gorge and as three painted previews from Burning Steppes.
Both surface zones also offer four north-up **Blackrock Mountain** floor
plans under **Interior floor plans**. Palimpsest's pinned floor positions verify
all 43 original interior texture groups of placed model 21070 (373730).
The separate artwork exposes the two Forgewright's Tomb ramps and the
Blackrock Spire ramp beneath overlapping regions of the overview.
The first two floor previews are marked as fragments because individual
textures leave gaps. Each view is cropped around its own floor artwork
and uses the published floor number.
[Forever Blackrock Mountain approaches](https://coachcarry.com/blog/wow-forever-blackrock-spire-dungeon-guide),
[Palimpsest interiors pack](https://www.curseforge.com/wow/addons/palimpsest-realmapterrain-forever-interiors-pack/files/9945540).

Update an existing approach archive with the matching client and pinned
floor comparison pack:

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --blackrock-floors <Palimpsest_RealMapTerrain_Forever_Interiors-0.8.1.zip>
```
This addon's inventory covers dungeon entrances and is one cross-check
for coverage. The separate canvas audit also includes Naxxramas and
the two floors of The Barrow Deeps.
[Atlas Dungeon Locations 1.55.01](https://www.curseforge.com/wow/addons/atlas-dungeon-locations/files/10348363).

The Forbidden Reach (2118) offers **Map version → Terrain details →
Dracthyr starting area**. This view uses all 56 original terrain tiles from
world 2785 in Retail 12.1.7.71586. Their 14,336 chunks identify area 15509.
The client records the abbreviated Dracthyr introduction as area 15780 and
links The War Creche (2373) to that world. The preview leaves the map's
original coordinates and The War Creche's interior artwork available.
Reproduce it with `Prepare-RetailMinimapFrames.py <source-directory> --dracthyr-overview`.
[Blizzard's 11.0.5 update notes](https://worldofwarcraft.blizzard.com/en-us/news/24145980/20th-anniversary-celebration-update-notes).

Tirisfal Glades (18) offers **Tyr's Fall · Artifact scenario** and **Tomb
of Tyr · Interior** under **Map version → Terrain details**. The first
preview uses all 16 tiles in the outdoor cluster of world 1539. The source
records a separate 16-tile cluster outside that exterior. The interior
preview fits four native groups of the placed Tomb of Tyr model 10302 to
its geometry and omits the exterior group. Neither preview supplies an
assignment for map 997. Reproduce both entries with
`Prepare-RetailMinimapFrames.py <source-directory> --tirisfal-artifact-overviews`.
[Tyr's Fall](https://warcraft.wiki.gg/wiki/Tyr%27s_Fall),
[Tomb of Tyr](https://warcraft.wiki.gg/wiki/Tomb_of_Tyr).

Both Scarlet Monastery floors (435 and 436) offer **Map version → Terrain
details → The Headless Horseman**. The seasonal preview uses all six indexed
tiles from physical world 2645 and WDT 5169538 in Retail 12.1.7.71586. Its native
terrain includes the Chapel Gardens and Forlorn Cloister. The crop shows the
monastery grounds and preserves the original tile positions. Queue 285 names the
Headless Horseman and lists the standard Scarlet Monastery world 1004. The
seasonal world has no UI map assignment, so the preview carries no marker
transform. Reproduce it with `Prepare-RetailMinimapFrames.py <source-directory>
--headless-horseman-overview` using the pinned `LFGDungeons.csv` and
`headless-horseman-2645-native-source.zip`.
[Blizzard's Hallow's End event](https://worldofwarcraft.blizzard.com/en-us/news/24310656).

The Athenaeum in Scarlet Halls (432) offers **Arator · The Path of Light**
(2438). Both UI maps use artwork 444, with identical authored viewports and
ten matching room groups. Retail 12.1.7.71586 places the same model root
579147 at the same transform in physical worlds 1001 and 2857. Exact map
links retain the selected world and UI map. The story version also offers a
terrain preview of the approach and halls from all 15 indexed tiles in WDT
6374630. The terrain crop has no quest marker transform. Reproduce it with
`Prepare-RetailMinimapFrames.py <source-directory> --scarlet-halls-story-overview`
and the pinned `scarlet-halls-story-2857-native-source.zip` and `QuestPOIBlob.csv`.
BtWQuests 2.71.0 lists quests 86842–86844 in Arator's chapter. Its
`BtWQuestsMidnight/Arator.lua` corroborates the quest sequence. The original
POI records within physical world 2857 use UI map 2438 for all three quests.
[Scarlet Power](https://www.wowhead.com/quest=86842/scarlet-power),
[Light Miswielded](https://www.wowhead.com/quest=86843/light-miswielded),
[Retail quest map records](https://wago.tools/db2/QuestPOIBlob?build=12.1.7.71586),
[BtWQuests 2.71.0](https://www.curseforge.com/wow/addons/btw-quests/files/9950259).

**Map version → Underground · Client terrain** on Khaz Algar (2274) opens
UI map 2275. A legacy objective record for Antifungal Firestarter still points
to that UI map in physical world 2601. The view uses all 768 occupied cells
from Retail 12.1.7.71586 WDT 4914790. The official continent illustration
remains the default. UI map 2275 lacks a published viewport, so the terrain
overview supplies no normalized marker or route coordinates.

**Pillar-nest Vosh · Interior** opens from Azj-Kahet and the underground
version. Native object tile 4920894 places model 15799 with name set 1. Its
group 70335 supplies a complete four-tile minimap grid. The four original
textures have 98.9% footprint overlap with the model, and all seven objective
positions fall within painted areas of the grid. BtWQuests identifies the quest
within the Azj-Kahet chapter. The preview also shows the lower chamber from
Ratts' Race. Blizzard identifies the chamber, and the community locations for
the Peculiar Gem and Eye of the Void both fit its original liquid grid when
projected through assignment 67562 and placement 44247940. The two north-facing
panels fit independently. The lower cutaway uses original rock texture layers
and a tinted pool surface. Reproduce the overview and both panels with
`Prepare-RetailMinimapFrames.py <source-directory> --underground-quest-overviews`.
The pinned source directory contains the original terrain archive, cave model
and textures, and the four quest and model table exports named in the producer.
[Retail quest map records](https://wago.tools/db2/QuestPOIBlob?build=12.1.7.71586),
[Pillar-nest Vosh storyline](https://www.wowhead.com/storyline/pillar-nest-vosh-5647),
[BtWQuests: The War Within 11.6](https://www.curseforge.com/wow/addons/btwquests-the-war-within/files/9950100),
[Blizzard's account of Ratts' Revenge](https://worldofwarcraft.blizzard.com/en-us/news/24179881/),
[Peculiar Gem](https://warcraft.wiki.gg/wiki/Peculiar_Gem),
[Eye of the Void](https://warcraft.wiki.gg/wiki/Eye_of_the_Void_%28Azj-Kahet%29).

**Pillar-nest Xesh · Interior** opens from **City of Threads - Lower**
(2216) and the Khaz Algar underground version. World 2601 places the
cave model separately at 43938138 with name set 2. Six quest points
from Pillar-nest of Horrors fall on its original minimap image. The
lower chamber is a cutaway from the same model group. Its position matches
the HandyNotes v177 achievement reference, which falls inside the model's
11 by 11 liquid grid. The cutaway uses the original rock texture layers
and a tinted pool surface. Both panels face north and fit independently.
The images have no position transform. Reproduce this view with
`Prepare-RetailMinimapFrames.py <source-directory> --pillar-nest-xesh-overview`,
the pinned HandyNotes archive, and the original model and texture files
named in the producer.
[HandyNotes: The War Within v177](https://www.curseforge.com/wow/addons/handynotes-the-war-within/files/9959286),
[Pillar-nest Xesh achievement](https://warcraft.wiki.gg/wiki/No_Harm_Ever_Came_From_Reading_A_Book),
[Layered WMO material reference](https://github.com/wowmodelviewer/wowmodelviewer/blob/ab6060333415dbcc31328447896ea33c2a36a4f6/Tools/UnityRendererProject/Assets/Scripts/Wow/WmoMaterialSemantics.cs).

Sixteen Retail PvP arenas without a UI map assignment have artwork under
their geographic map's **Map version → Terrain details**. Dalaran Sewers
appears on the Northrend Dalaran Underbelly floor, Nagrand Arena stays with
Outland Nagrand and Empyrean Domain appears in Bastion. Its physical world
ID 2373 is independent of The War Creche's UI map ID 2373. The images use
native Retail 12.1.7.71586 tiles, with the play area cropped using published
WoW Arena Logs bounds. Cage of Carnage uses bounds from exact native
placements in the Demolition Dome, including the starting platforms
and arena seating. The two old arena worlds only have zero-level queue
records in this build. Arena artwork is a preview without a player or
quest coordinate frame. Reproduce the bundle with
`Prepare-RetailMinimapFrames.py <arena-source-directory> --arena-overviews`.
[Retail PvP queue map records](https://wago.tools/db2/BattlemasterListXMap?build=12.1.7.71586),
[WoW Arena Logs play-area bounds](https://github.com/wowarenalogs/wowarenalogs/blob/fcd8f224487393c947177a52ae0113559b778e2e/packages/shared/src/data/zoneMetadata.ts),
[arena geography](https://warcraft.wiki.gg/wiki/Arena),
[Blizzard's Cage of Carnage announcement](https://worldofwarcraft.blizzard.com/en-us/news/24178759/the-undermined-content-update-is-now-live).


Three playable Retail scenarios without UI map assignments have native
previews under **Map version → Terrain details**. **Awakening the Machine**
opens from The Ringing Deeps using the placed Hall of Awakening model's
bounds. **Escape the Burrows!** opens from City of Threads - Lower and
uses all four tiles from its scenario world. **Cursed Keepsake** opens
from both Razorwind Shores and Founder's Point using the same two tiles
cropped around the terrain containing the island. Each picture uses its
own native 12.1.7.71586 world. Reproduce the previews with
`Prepare-RetailMinimapFrames.py <scenario-source-directory> --scenario-overviews`.
[Retail scenario records](https://wago.tools/db2/LFGDungeons?build=12.1.7.71586),
[Awakening the Machine](https://www.method.gg/guides/awakening-the-machine-world-event-overview),
[Escape the Burrows](https://www.wowhead.com/zone=15134/the-burrows),
[Cursed Keepsake neighborhood locations](https://www.wowhead.com/npc=262726/cursed-keepsake).


Six additional Retail map views open under **Map version → Terrain details**.
Stormwind City shows **The Unseen Blade**. Eastern Plaguelands shows the
**Light's Hope Chapel** class campaign. The Waking Shores shows the
**Obsidian Citadel** campaign. Zuldazar shows the **Battle for Dazar'alor**
Jaina Lorewalking ship. Arathi Highlands shows its **Battle for Azeroth**
outdoor phase. Both Uldum maps can open the **Visions of N'Zoth** terrain.
The original images come from each phase's native physical world in
12.1.7.71586. Stormwind, Light's Hope and the Obsidian Citadel retain
terrain tags inherited from their cosmetic parents. The separate
Stormwind build's native tiles cover the city crop, and the Uldum crop
uses the 80 complete tiles surrounding its native Uldum area. The
artwork receipts establish no new UI assignment or coordinate frame.
Reproduce this bundle with
`Prepare-RetailMinimapFrames.py <phase-source-directory> --phase-overviews`.
[The Unseen Blade](https://www.wowhead.com/quest=42504/the-unseen-blade),
[The Fourth Horseman](https://www.wowhead.com/quest=43686/the-fourth-horseman),
[Wrathion's Gambit](https://www.wowhead.com/storyline/wrathions-gambit-1301),
[Retail Arathi Highlands](https://www.wowhead.com/zone=9734/arathi-highlands),
[HereBeDragons' Uldum phase](https://github.com/Nevcairiel/HereBeDragons/blob/90a7b2d8c065010dfb866e2b6bd56f5bc930029b/HereBeDragons-2.0.lua).

Icecrown Citadel's Frozen Throne floor (192) offers **The Frozen Throne ·
Arthas Lorewalking** under **Map version → Terrain details**. Its four
original tiles come from Retail world 2819. The pinned WDT and object tiles
identify both Frozen Throne model placements. Their bounds define the crop,
and the artwork stays on the Frozen Throne floor as an independent preview.
Reproduce it with the same phase overview command.
[Lorewalking: No King Rules Forever](https://warcraft.wiki.gg/wiki/Lorewalking%3A_No_King_Rules_Forever).

The upper Halls of Valor floor (705) offers **The God-Queen's Fury · Hall of
Glory** in the same menu. Four original textures cover the arena floor from
Retail world 1703. The scenario object's name set and the parent map's WMO group
assignment identify Hall of Glory group 51952. The composed texture and native
model silhouettes overlap by 99.24% of their union. The cropped room opens
without a geographic position. Reproduce it with the phase overview command
and the pinned source files in its `god-queen-hall-native-model` directory.
[The God-Queen's Fury](https://www.wowhead.com/guide/sigryn-dps-mage-tower-legion-timewalking-guide-god-queens-fury).

Three Legion campaign previews appear under **Map version → Terrain details**.
Mount Hyjal (198) opens **Defense of Aviana · Shrine of Aviana**. Azsuna
(630) opens **You Can't Take the Sky from Me · Rhut'van Peak**, including
the placed Legion ship. Val'sharah (641) opens **The Fate of Val'sharah ·
Temple of Elune**. Each preview uses its complete exact-build Retail
12.1.7.71586 terrain grid and the reviewed landmarks in that scenario.
The map selection stays on the corresponding geographic map.
Reproduce all three with `--phase-overviews` and the
`legion-outdoor-reviewed-scenarios.json` receipt in the pinned source directory.
[Defense of Aviana](https://www.wowhead.com/quest=46318/defense-of-aviana),
[Rhut'van Peak](https://www.wowhead.com/quest=46319/you-cant-take-the-sky-from-me),
[Temple of Elune](https://www.wowhead.com/quest=38743/the-fate-of-valsharah).

Four Pandaria phase previews open under **Map version → Terrain details**.
Kun-Lai Summit (379) shows **Serenity's End · Peak of Serenity** with nine
tiles from physical world 1014. Its two regular assignments (45058 and
64313) point to Pandaria as a continent. The terrain itself identifies
the Peak of Serenity area (6153) within Kun-Lai Summit (5841).
The Jade Forest (371) offers **Garrosh'ar Point · Alliance landing**,
**Serpent's Heart · Before the battle**, and **Honeydew Glade · Horde
landing**. The crops use one, one, and four tiles respectively from
physical worlds 971, 972, and 1076. Their native area chunks and parent
world identify The Jade Forest. The geographic maps keep their own
artwork and coordinates.
Reproduce the previews with `--phase-overviews` and the
`pandaria-reviewed-phases.json` receipt in the pinned source directory.
[Serenity's End](https://www.wowhead.com/quest=12103/before-the-storm),
[Alliance landing](https://www.wowhead.com/quest=31733/touching-ground),
[Serpent's Heart](https://www.wowhead.com/quest=29931/the-serpents-heart),
[Horde landing](https://www.wowhead.com/quest=31766/touching-ground).

Stonetalon Mountains (65) and Durotar (1) offer the bombed Thal'darah
Grove and the Hellscream's Fist departure scene under **Terrain details**.
The previews use original terrain from worlds 731 and 1074. On Isle of
Thunder (504), the Sunreaver Onslaught and Kirin Tor Offensive previews
each show the offshore fleet and its landing site. Worlds 1120 and 1121
each supply two nonadjacent tiles for the separate panels. The parent
world (1064) and terrain area identities link the panels to Isle of
Thunder's geographic map. Reproduce the four previews using
`--phase-overviews` and `kalimdor-and-thunder-reviewed-phases.json`.
[Thal'darah Grove](https://www.wowhead.com/quest=26115/to-be-horde),
[Hellscream's Fist](https://www.wowhead.com/quest=29690/into-the-mists),
[Zeb'tula](https://www.wowhead.com/quest=32212/the-assault-on-zebtula),
[Shaol'mara](https://www.wowhead.com/quest=32644/the-assault-on-shaolmara).

**Karazhan Catacombs · Artifact halls** opens from Deadwind Pass (42) and
the existing Karazhan Catacombs map (46) under **Terrain details**. The
Legion scenario uses world 1533 and its own WDT. Native placement 13442938
and the WMO name set identify area 7971. Ten assignments on the authored
catacombs map identify the same placement and rooms. The local preview
uses all eleven original interior textures. Each aligns to its named
room, including the smaller painted area of group 48383. The exterior
group has no original texture. Reproduce the preview with
`--phase-overviews` and `karazhan-catacombs-reviewed-scenario.json`.
[The Dark Riders](https://www.wowhead.com/quest=40623/the-dark-riders).

Dragonblight (115) offers **A Dark Place · Uuna** under **Map version →
Terrain details**. The map uses two original minimap tiles containing the
forest clearing on world 930. The exact Retail 12.1.7.71586 terrain records
area 9463 on 5,118 chunks. The placed tiles are cropped around the clearing
and displayed at 1.8 times their original brightness.
Kun-Lai Summit (379) offers **The Voice of Thunder · Temple of the White
Tiger** in the same menu. All six original terrain tiles from world 1526
show the approach and temple. Area 8451 identifies the scenario world and
319 terrain chunks match Temple of the White Tiger area 7951. Queue records
1686 and 1222 identify the scenes and supply their physical map IDs. The
previews preserve their parent map selections and depict the original
terrain in their own local frames. Reproduce both with `--phase-overviews`.
[A Dark Place](https://www.wowhead.com/guide/uunas-storyline-a-dark-place-5508),
[The Voice of Thunder](https://www.wowhead.com/quest=39771/the-voice-of-thunder),
[WoW-Pro's Shaman campaign reference](https://www.wow-pro.com/shaman-artifact-and-class-hall/).

Kun-Lai Summit (379) offers **Endless Halls · Room scenery** under
**Map version → Terrain details**. The Tomb of Secrets is the entry point
for this Lucid Nightmare encounter. The view shows both room sets in the
four original minimap tiles from world 1764. All 1,024 terrain chunks
identify area 8980. The source also verifies the two placed models and
the current client queue record 1583. The maze generates player-specific
connections. The preview has no map coordinates or route information.
Reproduce the artwork with `--phase-overviews`.
[Blizzard's account of the maze](https://worldofwarcraft.blizzard.com/en-gb/news/21115833),
[LucidNav for Retail 12.1.7](https://www.curseforge.com/wow/addons/lucidnav).

**Tomb of Secrets · Interior** opens on the same Kun-Lai Summit map. Its
three original tiles cover 98.3% and 94.7% of the two rendered interior
footprints. Pandaria WDT 805681 indexes both object tiles for placement
6731242. WMO name set 2 identifies Tomb of Secrets (area 6200). The
external entrance group has no published minimap tile. The preview
uses the local model frame. Reproduce it with `--tomb-of-secrets-overview`
and the reviewed Tomb of Secrets model source.
[Tomb of Secrets](https://warcraft.wiki.gg/wiki/Endless_Halls).

**The Maw → Map version → Shadowlands introduction** opens UI map 1960
with its own assignment 64460 and art 1649. Both Maw maps share the
published geographic viewport within 0.005 world units. The phase's
**Client terrain map** shows all 54 indexed tiles in that frame from
world 2456. The native chunks verify the River of Souls and Altar of
Domination on the introduction's own terrain. Use `--terrain-versions 1960`
to reproduce the preview.
[Shadowlands introduction](https://www.wowhead.com/guide/introduction-story-shadowlands-lore).

On the introduction map, **Map version → Altar of Domination**
shows overlay 4729 in the same frame. The receipt ties player condition 89867
to modifier tree 162690 and areas 13223 and 13607. To reproduce it with
`--conditional`, retain `PlayerCondition.csv` and `ModifierTree.csv` in the
same pinned source archive.
[PlayerCondition](https://wago.tools/db2/PlayerCondition?build=12.1.7.71586),
[ModifierTree](https://wago.tools/db2/ModifierTree?build=12.1.7.71586).

**The Trial of Faith · Auchindoun** opens from Auchindoun (593) and
Talador (535) under **Map version → Terrain details**. Its 38 original
textures show eight rooms and passage groups of the placed model 7568
in world 1374. Name set 1 identifies area 7381. The ordinary dungeon's
WDT places the same model at the same transform with a different
placement ID and name set. Groups 44445, 44446 and 45792 contribute source
art outside the ordinary floor's group assignments.
[The Trial of Faith](https://www.wowhead.com/quest=36168/the-trial-of-faith),
[WoW-Pro's Garrison Campaign](https://www.wow-pro.com/garrison-campaign/).

**Echo of Garrosh Hellscream · Inner Sanctum** opens from Orgrimmar (85)
and the Siege of Orgrimmar Inner Sanctum floor (567). The source is group
36648 on world 1884, with name set 1 on placed model 7299. The original
twelve tiles cover 81.2% of the room's rendered footprint. Both previews
use their local model axes and preserve their parent map selections.
Reproduce them with `--phase-overviews` and the checked scenario,
room and reference-floor sources.
[Echo of Garrosh Hellscream](https://warcraft.wiki.gg/wiki/Echo_of_Garrosh_Hellscream_%28quest%29).

The Sinkhole in Hallowfall offers **Dry** and **Flooded illustration** under
**Map version**. Retail 12.1.7.71586 supplies the dry UI map 2300 with art
2018 and the earlier flooded illustration on UI map 2301 with art 1873.
Both have full client UI rectangles on physical world 2687, with separate
locations for their model placements. The verified pair accepts an exact
source-map location on either illustration and preserves its own map
coordinates. The display link does not supply a cross-version projection.
The dry map also offers **Map version → Terrain details → The Sinkhole · Dry cavern**.
The artwork-only preview uses nine original terrain tiles from playable
world 2767 (queue 2659), including the entrance shaft and main cavern.
WDT 5793987 contains all nine tiles. Their 2,304 terrain chunks belong to
area 15006, and the native objects contain the dry cavern placement 49417985.
Reproduce the preview with `--phase-overviews` and `scenario-2767-native-source.zip`.
[Ghosts of K'aresh update notes](https://news.blizzard.com/en-us/article/24226698/ghosts-of-k-aresh-content-update-notes).

Raszageth's floor in Vault of the Incarnates (2125) offers **Map version →
Terrain details → Story Mode · Raszageth's arena**. Story Mode queue 3013
and difficulty 220 use physical world 2950. WDT 6938579 and placement
63933221 identify the arena's own grid. Its four original tiles show
the encounter platforms and the entrance to the arena. The illustrated
raid floor retains its own map ID and coordinates. Reproduce the preview
with `--phase-overviews` and `scenario-2950-native-source.zip`.
[Blizzard's Story Mode hotfixes](https://worldofwarcraft.blizzard.com/en-gb/news/24247515).

Tak-Rethan Abyss (2259) offers **Map version → Client minimap (partial)**
alongside its authored illustration. This preview uses 61 original
tiles from dry cavern groups 71655, 71657 and 71658. It verifies the native
placement 64281045 on physical world 2689 against assignments 69186–69188
and renders within that UI map's rectangle. The entrance tile 5635883
matches 98.06% of the model silhouette union for group 71655. The other
tiles in that group extend outside its floor. Reproduce the preview by passing the pinned source directory
containing `wmo-2259` to `Prepare-RetailModelMinimaps.py --authored-previews-only`.
[Retail map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).

Tak-Rethan Abyss (2259) offers **Dry cavern** and **Flooded cavern** under
**Map version → Terrain details**. Dungeon Finder record 2660 identifies
the dry version on world 2768. Its preview uses nine original terrain tiles
from WDT 5793988, with a brightness adjustment. The source checks all
3,072 chunks of area 15327 in its twelve-tile inventory.

Dungeon Finder record 2513 identifies the flooded version on world 2689.
Its preview uses the three painted tiles of WDT 5363899. The fourth tile
contains only the flat background. The source checks all 1,024 chunks of
area 15008 and binds the preview to the six assignments for UI map 2259.
The uniform grey background becomes a dark matte and a gamma adjustment
makes the original underwater features easier to read. Both previews have
their own terrain frame and no position transform. Reproduce them with
`--phase-overviews`, `scenario-2689-native-source.zip` and
`scenario-2768-native-source.zip`.
[Retail Dungeon Finder records](https://wago.tools/db2/LFGDungeons?build=12.1.7.71586),
[Tak-Rethan Abyss](https://warcraft.wiki.gg/wiki/Tak-Rethan_Abyss),
[Ghosts of K'aresh update notes](https://news.blizzard.com/en-us/article/24226698/ghosts-of-k-aresh-content-update-notes).

The Sinkhole (2300) offers the same two choices. Dungeon Finder record 2510
identifies the flooded cavern on world 2687. Its six original WDT 5363725
tiles include the surface opening, connecting passage and lower cavern.
The source checks all 1,536 chunks of area 15175 and binds the preview to
the three assignments for UI map 2300. The flooded preview uses a dark
matte outside the published terrain and a gamma adjustment for readability.
The existing dry preview uses world 2767. Reproduce both with
`--phase-overviews`, `scenario-2687-native-source.zip` and
`scenario-2767-native-source.zip`.
[The Sinkhole](https://warcraft.wiki.gg/wiki/The_Sinkhole).

Western Plaguelands (22) and the campaign access map Bastion (1533) offer
**Map version → Terrain details → Andorhal · Uther's memory**. Retail
Dungeon Finder record 2194 identifies the chapter on world 2465. Its
separate WDT 3995304 contains two minimap tiles and 512 chunks of the
campaign's Andorhal area (13650). The preview uses both tiles and has
no position transform. Reproduce it with `--phase-overviews` and
`scenario-2465-native-source.zip`.
[I Intend to Live Forever](https://warcraft.wiki.gg/wiki/I_Intend_to_Live_Forever).

The Runecarver's Oubliette (1912) offers **The Primus Returns · Campaign
chamber**, and Earthcrawl Mines (2269) offers **Earthcrawl Mines · Brann's
story**, both under **Map version → Terrain details**. The first uses four
tiles from physical world 2471 and queue record 2196. The second uses six
tiles from physical world 2836 and queue record 2773. The exact Retail
records, object tiles and placement receipts verify the same root model
on each story world and its reference map. Brann's world places and
rotates the mine differently, so the preview uses that world's own
terrain. Both views use a brightness adjustment and have no position
transform. Reproduce them with `--phase-overviews` and the two
`scenario-<world>-native-source.zip` archives and shared model receipts.
[Untangling the Sigil](https://www.wowhead.com/quest=63726/untangling-the-sigil),
[I Want My Hat Back](https://warcraft.wiki.gg/wiki/I_Want_My_Hat_Back).

Jaina's Lorewalking maps for **Hyjal Summit** and **Theramore Isle**
include **Map version → Client terrain map**. The Hyjal story view
(2716) is available from the standard raid map (329) and uses 24 tiles
from physical world 3061. Theramore has a normal story view (2717) and a
ruined story view (2718) under the same Theramore Isle entry. Both use
six tiles from physical world 3059, but the client assigns the two
scenes to different rectangles. The artwork and coordinates remain
bound to assignments 70122, 70123 and 70124. Reproduce the terrain with
`Prepare-RetailMinimapFrames.py <source-directory> --terrain-versions 2716 2717 2718`.
[Echoes of the Worldcore update notes](https://worldofwarcraft.blizzard.com/en-us/news/24317868).

Silvermoon City (2393) offers **Aqir Attack** as a map version. The
scenario keeps UI map 2605 and assignment 69553. The **Aqir Attack ·
Terrain** preview uses the 16 original tiles available from world 3071
and verifies 575 chunks of the city's scenario area. This view covers
the scenario's native terrain extent. The original city illustration
provides the larger context. The terrain preview does not define a
position transform. Reproduce it with `--assigned-variant-overviews 2605`
and `silvermoon-aqir-attack-native-source.zip`.
[Silvermoon City scenario](https://www.wowhead.com/zone=16948/silvermoon-city).

**Thros, The Blighted Lands** (1045), **The Eastern Glades** (2146), and
**The Black Empire** (2228) offer **Map version → Client terrain map**.
The exact Retail frames contain 20, nine, and one indexed tiles,
respectively. The first two also have 68 and three cells whose WDT has
no minimap, terrain or active-cell record. The Thros preview fits its
original terrain inside the window for legibility. The Black Empire
preview verifies the authored assignment against model 4892444,
placement 44733890, and groups 68662–68663. Each view retains its original
authored map. Reproduce the previews with
`Prepare-RetailMinimapFrames.py <source-directory> --terrain-versions 1045 2146 2228`.
[Jaina's Thros scenario](https://warcraft.wiki.gg/wiki/Lorewalking%3A_Daughter_of_the_Sea),
[Tyr's Fall](https://www.wowhead.com/quest=72443/tyrs-fall),
[Tyr's Guard in the Black Empire](https://warcraft.wiki.gg/wiki/Tyr%27s_Guard).

The Retail world selector offers **Talebound**. It opens **Quillgrave**,
with **Red Hollow**, **Darkhaven**, **Greenthistle Wood**, **Greywake's
Expedition**, and **Grove of the Night Court** in the same map selector.
The exact Retail 12.1.7.71586 files identify the hub and introduction on
physical world 2863 and WDT 6393147. The four tales use world 2910 and
WDT 6663599. Neither world has published UI map assignments. The display maps use
original terrain from their native area footprints.
Darkhaven includes the cathedral area.
Greywake's Expedition masks chunks assigned to neighbouring areas.
The images retain the world, terrain tile and ADT hashes. They have no
coordinate transform or navigation links to standard Retail maps.
Quillgrave's version menu also opens **The Final Confrontation**. The
Old Friends stage (17146) belongs to Retail scenario 3436, which assigns
the finale to Quillgrave area 16862 in world 2910. The version displays
36 original tiles and retains the Quillgrave breadcrumb. Reproduce
`vendor/retail/talebound-art.zip` with
`Prepare-RetailTaleboundMaps.py <library> <_retail_> <output> --scenario-tables <directory>`
and the pinned CSVs in that directory.
[Scenario](https://wago.tools/db2/Scenario/csv?build=12.1.7.71586),
[ScenarioStep](https://wago.tools/db2/ScenarioStep/csv?build=12.1.7.71586),
[Old Friends in Quillgrave](https://www.reddit.com/r/wow/comments/1yjdvem/talebound_the_storyteller_had_enough/),
[Talebound launch guide](https://news.blizzard.com/en-us/article/24316569/now-live-talebounds-twisted-tales-and-deadly-fates-await),
[TaleTracker](https://addons.wago.io/addons/taletracker).

Azsuna (630) offers **The Mage Hunter · Faronaar and Balaadur's realm**
under **Map version → Terrain details**. Twenty original Retail
12.1.7.71586 tiles in world 1616 show Faronaar and the floating arena in
separate panels. The published ritual location matches the Altar of End Times
terrain chunk (8207) through Azsuna assignment 43488. The arena crop contains
floating rock placement 14600474, corroborated by the stage five gameplay
image. The preview has no position transform. The pinned scenario archive
and reviewed section receipt reproduce it with `--phase-overviews`.
[Quest](https://www.wowhead.com/quest=42479/the-mage-hunter),
[Stage five image](https://wowquesting.weebly.com/uploads/8/0/8/2/80828608/tmh-28_orig.jpg).

Undercity (90) offers **Rescue Koltira · Interior map** under
**Map version → Terrain details**. The placed world 1617 model's named
groups verify the Sewers, Royal Quarter and Apothecarium. The unpositioned
preview uses 37 original minimap textures covering 34 groups in two
labelled panels. Five original diffuse textures fill the remaining entrance
ramp in Sewers group 3159 using its exact geometry and UVs. Portal 132 joins
it to the painted group 3160. The rendered panel covers 98.76% of its
original render-face footprint before compositing. Reproduce the view with
`--phase-overviews`, the pinned scenario archive, interior-group receipts
and exact-build textures 127395, 127846, 127847, 128555 and 128556.
[A Personal Request](https://www.wowhead.com/quest=42708/a-personal-request),
[WoW-Pro's scenario entrance reference](https://www.wow-pro.com/death-knight-artifact-and-class-hall/).

The legacy Magisters' Terrace floor (349) offers **Trial of Style ·
Assembly Chamber** under **Map version → Terrain details**. The placed
scenario model and its name set identify group 23122. Its original Retail
12.1.7.71586 minimap tile matches 95.75% of the reviewed model footprint.
The legacy dungeon floor keeps its own map and position frame. The preview
shows the room's permanent artwork. Reproduce it with `--phase-overviews`
using the pinned scenario archive and the verified room receipt.
[The Trial of Style](https://www.wowhead.com/guide/transmogrification/trial-of-style-event).

Bastion (1533) offers **The Greater Good · Citadel of Loyalty and Elysian
Hold** under **Map version → Terrain details**. The preview uses all 21
original tiles in scenario world 2305 from Retail 12.1.7.71586. Its terrain
chunks identify Bastion, Court of Elation and Citadel of Loyalty. The scenario
places the Elysian Hold sanctum at Archon's Rise. The parent world and both
locations agree with the live quest and scenario records. Bastion keeps its
own map selection and coordinate frame. The preview has no position overlay.
Reproduce the view with the `--phase-overviews` producer and the
`greater-good-reviewed-scenario.json` receipt in the pinned source directory.
[The Greater Good](https://www.wowhead.com/quest=58846/the-greater-good).

Dreadscar Rift (717) offers **Thwarting the Twins · Twisting Nether** and
**The Wrathsteed of Xoroth · Summoning Platform** under **Map version → Terrain
details**. Retail worlds 1684 and 1719 supply two original terrain tiles each
at the same platform crop. The source receipts verify the platform placements
independently. The Rift map's original assignment contains the Wrathsteed
scenario's Summoning Platform area as a direct child in AreaTable. The twins'
scenario publishes its own Twisting Nether area. Both previews retain their
own world and artwork identities. Reproduce them with the phase overview
command and `dreadscar-platform-reviewed-scenarios.json`.
[The Summoning Platform](https://warcraft.wiki.gg/wiki/Summoning_Platform),
[Thwarting the Twins](https://warcraft.wiki.gg/wiki/Twisting_Nether_%28Thwarting_the_Twins%29),
[The Wrathsteed of Xoroth](https://warcraft.wiki.gg/wiki/The_Wrathsteed_of_Xoroth).


Six Draenor scenario views use the same terrain-details menu. Frostfire
Ridge shows the Battle of Thunder Pass, Shadowmoon Valley shows Karabor,
Gorgrond shows the Iron Approach, and Nagrand shows the Grommashar assault
and Highmaul Coliseum. Edge of Reality opens from Draenor because its
portals occur in multiple zones. The Karabor defense and vision share a
native world, as do the Alliance and Horde at Grommashar. Their separate
scenario queue IDs remain in the receipts. The Coliseum and Edge of Reality
crops use exact placed model bounds. These physical worlds have no player
UI map assignment in Retail 12.1.7.71586.
[The Battle of Thunder Pass](https://www.wowhead.com/quest=34124/the-battle-of-thunder-pass),
[The Defense of Karabor](https://www.wowhead.com/quest=33256/the-defense-of-karabor),
[And Justice for Thrall](https://www.wowhead.com/quest=35169/and-justice-for-thrall),
[Strike While the Iron is Hot](https://www.wowhead.com/quest=36576/strike-while-the-iron-is-hot),
[The Bloodshed Never Ends](https://www.wowhead.com/quest=37286/the-bloodshed-never-ends),
[Edge of Reality](https://www.wowhead.com/guide/voidtalon-of-the-dark-star-mount).


Suramar offers four views from separate Retail 12.1.7.71586 physical
worlds. The Fangs of Ashamane and Withered Army Training views show the
Falanaar exterior for each scenario. Their underground minimap inventory
has missing tiles, so the previews are labelled exterior. Siege of
Suramar shows the city from the world shared with Breaching the Sanctum
and retains both scenario records. Nightborne shows the starting area.
All four keep Suramar as the geographic map. The producer uses the pinned
`suramar-reviewed-scenarios.json` review with `--phase-overviews`.
[The Fangs of Ashamane](https://www.wowhead.com/quest=42430/the-fangs-of-ashamane),
[WoW-Pro's Falanaar approach](https://www.wow-pro.com/druid-artifact-and-class-hall/),
[Building an Army](https://www.wowhead.com/quest=44636/building-an-army),
[Breaching the Sanctum](https://www.wowhead.com/quest=44719/breaching-the-sanctum),
[Nightborne starting area](https://warcraft.wiki.gg/wiki/Nightborne_%28playable%29).


The Eye of Eternity can open the **Closing the Eye** platform and the
**Essence of Eternity** scenario from the same geographic map. The two
views use the original minimap tile of their respective Retail worlds,
verified against each world's placed platform. The Hall of the Guardian
offers **Akazamzarak's Hat**. Its scenario tile identifies area 8709,
which the client records under the Hall of the Guardian's physical world.
The preview uses a crop around the playable island. Each view is
display-only because the scenario has no assigned user map.
[Closing the Eye](https://worldofwarcraft.blizzard.com/en-us/news/23736141/shadowlands-the-mage-tower-returns-permanently),
[Essence of Eternity](https://www.wowhead.com/zone=10526/the-eye-of-eternity),
[Down the Rabbit Hole](https://www.wowhead.com/quest=46723/down-the-rabbit-hole).


The Forbidden Reach records 2026 and 2107 retain their historical display
identities. Mainline 10.0.2.46479 assigned both the art ID 1709 and the same
viewport used by map 2118. In 12.1.7.71586, map 2118 retains that art, all 150
base tile identities, all four exploration rectangles and all 286 exploration
tile records. The map bar shows The Forbidden Reach for all three records.
Map version lists the two archived illustrations with their historical
source build and separate map IDs. The historical art link supplies no current
coordinate transform. Run `python -B scripts/Prepare-RetailArchivedArt.py <historical-csv-directory> <current-map-art-csv-directory>`
to reproduce the manifest in the phase artwork archive.
[Historical art assignments](https://wago.tools/db2/UiMapXMapArt?build=10.0.2.46479),
[historical viewports](https://wago.tools/db2/UiMapAssignment?build=10.0.2.46479).

The Ardenweald scenario is searchable under its physical scenario name, which
belongs to a single UI map in this build. The retained model minimap uses 21 of its 60
group assignments across 20 verified placements. Group 64247 has two
assignments to a placed model whose complete group index lacks that group.
Both assignments remain in the receipt. The image leaves missing model detail
and unresolved sections empty.

Dark Citadel (1611) opens its complete floor illustration. The exact Retail
tile table retains the twelve tiles for unlinked art 1368. Both circular rooms
share the placed minimap's positions and scale. The full illustration also
shows the connecting passage. Dark Citadel keeps its own floor ID.
**Map version → Minimap details**
can open each of the two separate 512 × 512 views for WMO groups 61801 and
61807. The separate views also supply the map surface if the positioned frame
is missing. The client assignments 48083 and
48084 identify both groups on the same placed Mainline model. Each group needs
independent scale validation. The previews crop and centre each group
without placing either image in the floor frame. The previews preserve the
selected floor identity and omit geographic overlays and hit targets.

The **Floor artwork (partial)** preview places groups 61801 and
61807 inside Dark Citadel's published UI extent. Their reviewed texture
footprints agree with 97.2% and 95.7% of the respective model footprints at
two pixels per world unit. The derived rotation fits the original placement
bounds with an error below 0.01 world units. Group 61807 uses only tile
2965268 in the floor frame. The other tiles do not align with the physical
room footprint and remain visible in the standalone detail. Three assignments
lack published minimap textures.

The positioned image also shows the shared outer platform of group 61797.
Both Dark Citadel (1611) and Terrace of Reanimation (1610) assign that group
to placement 27720521 on physical map 2236. The producer projects the exact
Retail art 1367 into the target frame and masks it to the shared group's
silhouette. It excludes the other shared tower and the three adjoining
groups of this model from the donor artwork. The remaining platform pixels
appear under the existing room imagery. Gaps without verified artwork
remain empty in the partial preview. The positioned frame supplies a fallback
when the full illustration is unavailable.
[Terrace of Reanimation](https://warcraft.wiki.gg/wiki/Terrace_of_Reanimation).

The map surface and preview menu also show WMO group 63572 for Vortrexxis and groups
63739 and 63740 for The Runecarver. The exact-build WMOAreaTable identifies
each assigned group with a single root model. The producer checks the native
root, group headers and minimap texture records. Vortrexxis has no placement
ID in its assignment or readable WDT in the source snapshot. The Runecarver's
placement was absent from the source snapshot's WDT and ADT objects. The
previews use local group imagery with independent crops. The atlas exposes
each preview on its own UI map without a floor transform. The public CASC index
names Vortrexxis WDT 3074450 but has no content records for it. The same
provider serves the parent Shadowlands WDT for the selected build. The parent
terrain frame and the assignment to physical map 2277 are distinct.
[Public WDT record](https://wago.tools/api/info/3074450).

The installed Retail 12.1.7.71586 archive also has no readable file 3074450.
All visible pixels from the four chamber tiles fit the reviewed preview.
A top-down render of 22 original opaque model materials adds no pixels to the
visible chamber footprint. Of the 87 readable object files indexed by the
four related Maldraxxus worlds (2362, 2368, 2370 and 2509), only world 2362
places this root model. That record identifies Exoramas through name set 7
and scenario area 13545. The ordinary Maldraxxus placement uses name set 5.

**Map version → Assault on the House of Rituals** opens map 1689 while the
map bar shows Maldraxxus. Its published assignment 50731 preserves the exact
scenario map ID for quest links and uses the same authored illustration (1323)
as map 1536. Both versions also offer **Terrain details → Assault on the
House of Rituals · Terrain**. This view displays all 20 original minimap tiles
from scenario world 2362 in a 960 × 768 image. The source WDT verifies the
five-by-four grid. The corresponding 5,120 terrain chunks include 1,440 tagged
with the scenario's Maldraxxus area 13313. The preview has no position overlay.
Reproduce it with `Prepare-RetailMinimapFrames.py <source-directory> --maldraxxus-finale-overview`.
[The Third Fall of Kel’Thuzad](https://warcraft.wiki.gg/wiki/The_Third_Fall_of_Kel%27Thuzad).

Ardenweald (1565) offers **Battle for Tirna Glayn** and **Battle of
Ardenweald** under **Map version**. The two versions preserve their own
UI maps (1603 and 2005), assignments (48064 and 65697) and coordinates.
All three maps share authored art 1338, and Tirna Glayn has the smaller
published viewport. The ordinary map offers both scenario previews under
**Terrain details**. Each scenario offers its own preview.
The original six tiles from world 2303 give Tirna Glayn a 576 × 384 view.
The original nine tiles from world 2464 give the Battle of Ardenweald a
576 × 576 view. These previews display the native terrain at its own
aspect ratio. Reproduce both with
`Prepare-RetailMinimapFrames.py <source-directory> --assigned-scenario-overviews 1603 2005`.
[Battle for Tirna Glayn area 12924](https://www.wowhead.com/de/zone=12924/ardenwald),
[Battle of Ardenweald area 13619](https://www.wowhead.com/zone=13619/ardenweald).

Wintergrasp (123) and Ashran (588) offer **Battle for Wintergrasp** and
**Epic Battleground** under their respective **Map version** menus. The
battlegrounds retain their published UI maps (1334 and 1478), assignments
(45906 and 46798) and coordinates. Each uses the same authored illustration
as its own outdoor map. Both versions of each location can open the original
battleground terrain under **Terrain details**. Wintergrasp uses all 24 tiles
from world 2118 in a 1002 × 668 image. Ashran uses all 28 tiles from world
1191 in a 573 × 1002 image. The Ashran terrain chunks identify the playable
areas using child records of area 8485, including 435 chunks in Ashran
subarea 7444. The previews include the terrain outside the battlefield as
published by the client. Reproduce both terrain images with
`Prepare-RetailMinimapFrames.py <source-directory> --assigned-variant-overviews 1334 1478`.
[Wintergrasp battleground](https://www.wowhead.com/zone=10176/wintergrasp),
[Blizzard's Ashran update notes](https://worldofwarcraft.blizzard.com/en-us/news/23014436/rise-of-azshara-content-update-notes).

Maldraxxus offers **Map version → Terrain details → Exoramas · Exterior**.
Maldraxxus WDT 2852007 indexes object file 2863652, which contains
placement 28138588 of root 3041317. Its doodad set is 1 and its name set
is 5. The latter resolves to Exoramas (area 13505), and its position
agrees with the House of Rituals. Original minimap tiles 2853794 and
2853795 supply the preview. Vortrexxis uses the same root model but its
named area is in the southwest, over the House of the Chosen. The native
tiles there depict the ground below the necropolis. The Vortrexxis UI map
(1724) retains its separately verified interior group 63572.
[Exoramas quest location](https://warcraft.wiki.gg/wiki/You_Can_Only_Die),
[Vortrexxis](https://warcraft.wiki.gg/wiki/Vortrexxis),
[MODF placement fields](https://warcraft-rs.readthedocs.io/en/latest/formats/graphics/adt-file-references.html).

Maldraxxus (1536) also offers **Nurakkir · Crash site** and **Ossein
Foundry · Terrain** under **Map version → Terrain details**. The first
preview uses four original tiles covering all 71 tagged Nurakkir chunks.
The second uses nine original tiles covering all 259 tagged chunks of
Ossein Foundry area 12777. Both crop the same current source world as the
standard map (2222), using parent assignment 47601. Reproduce the previews
with `Prepare-RetailMinimapFrames.py <source-directory> --maldraxxus-terrain-details`
and the pinned `maldraxxus-terrain-details` source files.
[Nurakkir](https://warcraft.wiki.gg/wiki/Nurakkir),
[Ossein Foundry area 12777](https://wago.tools/db2/AreaTable?build=12.1.7.71586).

The same menu opens **Etheric Vault · Interior**. Ten original model tiles
show the underground rooms and connecting passages. The placed model
13403 uses name set 3, which identifies the Etheric Vault. Its indexed
object tile verifies placement 26343933, and its bounds contain the
published Forgotten Mementos location. The original tiles cover 93.3%
to 97.3% of the ten rendered room footprints. The preview has no
player-position transform. Reproduce it with the same command and the
`maldraxxus-terrain-details/etheric-vault` source files.
[Forgotten Mementos](https://warcraft.wiki.gg/wiki/Forgotten_Mementos).

Maldraxxus (1536) and Vortrexxis (1724) each offer **Map version → Terrain
details → Vortrexxis · Exterior model**. The preview projects the opaque
faces of exterior group 63571 using their original Retail 12.1.7.71586
base color textures and model UV coordinates. The group shares root file
3041317 with the assigned chamber, and name set 1 identifies Vortrexxis
(area 12820). The model projection omits place-specific decorations and
lighting and supplies no world transform. Reproduce it with
`Prepare-RetailModelMinimaps.py` and the checked `wmo-1724-root/exact-exterior-model`
source files.
[Vortrexxis](https://warcraft.wiki.gg/wiki/Vortrexxis).

A silhouette comparison at two pixels per local yard covers 99.2% of the
assigned Vortrexxis group (63572) before any preview crop. At that scale the
group's original opaque model materials add zero pixels outside the four
published room tiles. The Runecarver group
63740 reaches 98.0% at that scale. Group 63739's tiles cover 93.8% of its render
faces, including the central platform and chains. The wider mesh includes
faces without the render flag, which account for the earlier 1.2% overlap
against all geometry. Both groups share root model 13726. The default Runecarver
view now aligns the full tile grids in that model's local axes at two pixels
per yard. The central platform and the six outer structures keep their
relative positions and scale. The two individual crops remain available in
the map version menu. The combined image supplies no game-map placement,
position overlay or navigation evidence. The map version menu also opens
**Oubliette illustration** on its own UI map (1912) and art 1444. Its WDT
3777022 and ADT 3777336 verify the placed root model 3313849 for that
variant. The two maps share their group identities and published viewport;
the model-local minimap and the illustration use The Runecarver's
Oubliette in the map bar and keep their distinct positions
and displays.

Another 34 Torghast UI maps have a link but every tile in the published base
grid is the same black image. The base archives retain their receipts and omit
the empty JPEG. The exploration archives supply separate room artwork for all
34. These IDs are 1716, 1834, 1835, 1837, 1839, 1841, 1842, 1844, 1848,
1849, 1858, 1859, 1861, 1863–1865, 1880, 1881, 1887, 1889, 1891, 1894–1896,
1899–1901, 1909, 1910, 1914 and 2009–2012. Each keeps its own UI map ID,
full canvas and published overlay positions. The room artwork establishes no
terrain links and does not identify which layout a player rolled.
Map following can open a sourced minimap layout when the selected Retail build
matches, the observed minimap ID is at least as recent as the mapped location,
and the observed map is the layout's published parent. Coordinates from that
parent remain in their original frame.
[Mapster](https://github.com/Nevcairiel/Mapster) illustrates the use of exploration
textures for map coverage. The inputs here are the pinned client tables and tiles.
Another 49 Retail micro maps have readable but partially or fully unpainted
base canvases. Their exploration layers fill in the same authored UI frames,
including 35 Torghast layouts and the separate Revendreth, Helmouth Shallows
and Gnoll War frames. Torghast minimap 1888 also has three exploration layers.
Overlay 4430 on map 1804 and overlay 4578 on map 1888 each declare 5,050 pixels
of height. The renderer verifies the full tile grid and uses the native edge
tiles to find 2,080 painted rows. Each layer retains its published offset.
The final row of UI map 2016 uses 128-pixel-high source tiles. Its uncovered
margin stays empty to preserve the positions of the other rows.

The six standard Torghast frames with more than 93% black background
(UI maps 1836, 1838, 1840, 1855, 1871 and 1882) show the corridors and
rooms supplied by the client. Each artwork receipt includes 150 base tiles.
The exact-build WorldMapOverlay table has no exploration layers for their six
art IDs. The atlas preserves the published black margins and room positions.

**Map version** offers **Client minimap** and **Illustrated floor** for 82
Torghast pairs, including 19 mostly black minimaps. Each pair uses the
client minimap's floor name in the map bar. Selecting that floor from the
map bar opens its verified illustration when the original image can be
decoded. Task, coordinate and map version links open their own UI map IDs.
For 34 pairs, the exploration images supply
both versions where the bare client frames are unpainted. The community
listfile names the two complete 150-tile grids for each floor, and the Retail
tables agree on the placed models, groups and assignment frames. Both drawings
retain their own assignment order and viewport. The comparison accounts for
rounding within 0.005 world units and 0.000005 UI units. Layouts 1716 and 1843
have different model assignments from their similarly named illustrations and
remain separate. Run `python -B scripts/Prepare-RetailTorghastVersions.py <listfile> <UiMapArtTile.csv>`
to reproduce the pair index in `phase-art.zip`.
[Community file list revision](https://github.com/wowdev/wow-listfile/releases/tag/202612280032).

The atlas also composites 72 Retail adventure-map variants with published
exploration layers. This includes Azsuna 1187, Eversong Woods 1267 and
Crystalsong Forest 1405. Each variant keeps its own UI map ID, art ID and
canvas. Azshara 1317 has one additional overlay (858) with no published tiles.

**Map version → Adventure Map** groups 105 zone and continent views with their
geographic maps in Retail 12.1.7.71586. Each pair has a unique shared name,
physical world, area and complete assignment rectangle, including the height
range. Horizontal edges may differ by up to 0.005 world units, as in the
published Bastion, Revendreth and Ohn'ahran Plains records. Each view must
match exactly one geographic map within that tolerance. Bastion (1813),
Maldraxxus (1814) and Ardenweald (1739) are
display-only Adventure Map records with matching outdoor zones and original
illustrations. Where a zone has more than one verified adventure version, the
menu numbers the views in display order. Each record keeps its own artwork link.
The ordinary map is the geographic entry. Quest markers and direct map links
use their sourced map ID.
[Retail UI map types and IDs](https://warcraft.wiki.gg/wiki/UiMapID),
[Retail map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).

Five other Adventure Map records have independently authored viewport edges.
Silvermoon City (1269), Zandalar (1011), Kul Tiras (1014), Dragon Isles (2057)
and Zul'Aman (2568) use their reviewed exact-build assignment IDs to join
110, 875, 876, 1978 and 2437. Each record retains its own viewport and art
link, including Silvermoon's shared art 115. Dragon Isles retains the wider
minimap view on 2063 alongside the Adventure Map.
[Retail artwork links](https://wago.tools/db2/UiMapXMapArt?build=12.1.7.71586).

Ohn'ahran Plains additionally offers **The Nokhud Offensive** (UI map 2093,
art 1756) and its **Adventure Map** (2149, art 1767). The client identifies
physical map 2516 as the dungeon copy of Dragon Isles world 2444 and gives
the instance the same viewport as the Ohn'ahran Plains zone within published
rounding. Both views keep their individual assignments. The dungeon and
its quest locations retain the existing instance identity and frame.
[Dungeon and zone](https://warcraft.wiki.gg/wiki/Nokhud_Offensive),
[Mythic Dungeon Tools map ID](https://github.com/Nnoggie/MythicDungeonTools/blob/c25c3b7a21da8eb527cbd93201bb06f4b92bc15a/Dragonflight/TheNokhudOffensive.lua).

Both Isle of Thunder frames (504 and 516) show the original artwork for the
Violet Rise and Dawnseeker Promontory. Art 521 uses overlays 3564 and 3565.
Art 533 uses its own overlays 3580 and 3574. The conditions (20788 and 20789)
remain in each receipt. Their visible pixels do not overlap. The revealed
reference presents both camps, with stage-specific fog excluded. The map
artwork does not indicate the player's phase or eligibility to use a camp.
[Violet Rise](https://warcraft.wiki.gg/wiki/Violet_Rise),
[Dawnseeker Promontory](https://warcraft.wiki.gg/wiki/Dawnseeker_Promontory).

Both Isle of Thunder frames also offer **Map version → Terrain details →
Isle of Thunder · Campaign terrain**. The preview shows the original
scenario island in world 1126 and matches the published campaign
assignment 42903 on UI map 516. The same-named zone frame 504 has the
same bounds within client rounding and keeps its own map ID. The
producer verifies the original Dungeon Finder queues for Tear Down This
Wall!, Stormsea Landing, The Thunder Forge and The Fall of Shan Bu.
The source contains all 64 minimap tiles in WDT 844121. The image uses
49 tiles around the island, including the native terrain chunks for
the Emperor's Gate, the Thunder Forges, Stormsea Landing and the Foot
of Lei Shen. A brightness adjustment makes the terrain readable.
Reproduce the preview with `--phase-overviews` and
`scenario-1126-native-source.zip`.
[Isle of Thunder campaign](https://warcraft.wiki.gg/wiki/Isle_of_Thunder_storyline).

**Lightning Vein Mine** offers an interior preview under **Map version →
Terrain details** on UI map 517. The standard illustration (art 534)
remains the map used for positions. The preview uses seven original minimap
tiles across five model groups and opaque client materials for the three
entrance groups that have no minimap tiles. The source verifies the portal
connection from each entrance, all eight map assignments, and the placement
in world 1126. Reproduce the preview with `--lightning-vein-overview`,
the reviewed model inputs and `scenario-1126-native-source.zip`.
[Lightning Vein Mine](https://warcraft.wiki.gg/wiki/Lightning_Vein_Mine).

The map version menu uses the [physical map's expansion](https://wago.tools/db2/Map?build=12.1.7.71586)
to distinguish repeated names such as Horrific Vision of Stormwind. The names
follow [ExpansionLevel](https://warcraft.wiki.gg/wiki/Enum.ExpansionLevel).
Shared or missing assignments, unknown expansions and patch-prefixed internal
labels do not establish an expansion. Use the map type or a relative view label
when the available names are identical. Selection and projection use the original IDs.

The map version menu includes the Forbidden Reach world map 2118, the
client-grouped alternate 2131 and the same-named Dragon Isles sibling 2151.
Each opens with its own artwork and assignment. The menu does not infer a
character's phase or project a point from one variant into another.

The Dragon Isles frame 2151 (art 1781) has 22 zero tile IDs in two native
exploration grids. Leatrix Maps identifies the original textures, and the
numbered client filenames identify their original cells. The producer replaces
only those cells in the Morqut Islet and Caldera of the Menders layers (4811
and 4814). It verifies the 12.1.7.71586 native tile hashes and preserves the
original frame and declared overlay rectangles. Reproduce this frame with
`Prepare-RetailRevealedMaps.py` and `--map-id 2151`.
[Leatrix Maps 12.1.26](https://www.curseforge.com/wow/addons/leatrix-maps/files/10395847).

K'aresh (2371, art 1923) restores eleven tile IDs in the Oasis, Tazavesh
and Overlook Zo'Shuul exploration grids. The numbered native filenames
identify the original cells. The producer verifies their 12.1.7.71586
texture hashes and leaves the original overlay rectangles in place. Six
tiles are transparent; the visible additions restore small edges of the
painted terrain. Reproduce this frame with `Prepare-RetailRevealedMaps.py`
and `--map-id 2371`.
[Reviewed filename index](https://github.com/wowdev/wow-listfile/releases/tag/202612280032).

Ten display-only sibling pairs now use the same menu, including rated and
standard Eye of the Storm, both Theramore's Fall scenarios, and the two
Krasarang Wilds scenario frames. Without an explicit alternate group or a
geographic primary, siblings must share their map name and parent and have distinct
physical map assignments and distinct unphased art IDs. This uses the pinned
[UiMap](https://wago.tools/db2/UiMap?build=12.1.7.71586),
[UiMapAssignment](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586) and
[UiMapXMapArt](https://wago.tools/db2/UiMapXMapArt?build=12.1.7.71586) rows.
Dungeon floors and terrain frames keep their existing map identities.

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
The same command with `--alternate` prepares `phase-art.zip` from the exact Mainline
base-layer tiles for the alternate art IDs. This uses the same tile decoder and
retains a separate receipt for each UI map and artwork pair.
These use the UI map ID modulo 16. Each frame has a receipt with its build, map and
art IDs, grid positions, source identifiers, timestamps and hashes. The 3840 × 2560
frames are reduced to 1920 × 1280 after assembly, retaining the entire frame.
The executable indexes the archives by digest for the Retail first-use download.
Browsing remains offline. Maps with a verified exploration composite use it for the
companion's browse view. Community and base images remain available as fallbacks.

The exploration composites use the unconditional layer-zero rows from
[WorldMapOverlay](https://wago.tools/db2/WorldMapOverlay?build=12.1.7.71586)
and [WorldMapOverlayTile](https://wago.tools/db2/WorldMapOverlayTile?build=12.1.7.71586).
Retain the original tile table as `WorldMapOverlayTile.csv` in the same source archive.
Run `python -B scripts/Prepare-RetailRevealedMaps.py <library> <_retail_> <source-archive>`
with Pillow installed to prepare the four revealed artwork archives. The receipt
retains the base frame, overlay identities, and original tile hashes and timestamps.
Run the same command with `--alternate` after preparing the alternate base
frames to add the matching exploration composites to `phase-art.zip`.
Run the same command with `--conditional` to prepare the separate
[Jan'alai's Refuge](https://www.wowhead.com/guide/midnight/delves/labyrinth-of-kindojan-megadelve-rewards)
preview for the Labyrinth of Kindo'jan. Overlay 5552 and player condition 162891
belong to art 2123 and UI map 2647. The **Map version** menu exposes the
preview on that exact Retail map and build. The same producer retains the
Frozen Seas artwork (overlay 4072, art 1184) on the Battle of Dazar'alor
floor with UI map 1364 and the Siren Isle inset (overlay 4887, art 1833) on
the two Isle of Dorn frames 2248 and 2271. Each preview uses its frame's
standard exploration layers and native conditional tile placements. The default
frames keep their own artwork and a preview establishes no progression state.
[Battle of Dazar'alor](https://warcraft.wiki.gg/wiki/Lady_Jaina_Proudmoore_(tactics)),
[Siren Isle](https://www.wowhead.com/guide/the-war-within/siren-isle-guide).

Frostfire Ridge (525) and Shadowmoon Valley (539) fill the unpainted
garrison sites with the native unbuilt terrain from overlays 3753 and 3752.
The two other unbuilt overlays (3608 and 3647) render the same terrain.
Each zone also exposes separate garrison and shipyard illustrations through
**Map version**, using only the overlay for that choice and the standard
exploration layers. The selected character's progression remains independent
of these illustrations.
[Frostwall](https://warcraft.wiki.gg/wiki/Frostwall),
[Lunarfall](https://warcraft.wiki.gg/wiki/Lunarfall),
[Garrison shipyards](https://www.wowhead.com/building=207/lunarfall-shipyard).

Niskara (714, art 738) offers **Marksmanship Hunter scenario** and
**Death Knight scenario**. The client links overlays 3771 and 3772 to
distinct conditions and the community file list identifies the corresponding
`marksman` and `deathknight` textures. Assault on the Dark Portal (577,
art 594) offers **Iron Worldbreaker** using its native `tank1.blp` texture
from overlay 3607. Each preview uses the geometry and exploration layers
of its own scenario frame.
[Niskara](https://warcraft.wiki.gg/wiki/Niskara),
[Assault on the Dark Portal](https://warcraft.wiki.gg/wiki/Tanaan_Invasion),
[Community file list revision](https://github.com/wowdev/wow-listfile/releases/tag/202612280032).

Both Revendreth frames (1525 and 1688) offer **After The Master of Lies**
as a map version. Art 1306 links both frames to conditional overlay 4301.
The nine exact-build tiles show the changes around the Menagerie of the
Master. Each preview composites the overlay over its own revealed map.
The campaign scenario **The Master of Lies** opens map 1688 under the
Revendreth breadcrumb. Both frames offer **The Master of Lies · Terrain**.
The receipt checks all 27 tiles indexed by world 2278 and shows the original
12 tiles that cover the finale. They include the Court of the Harvesters,
Dominance Gate, the Menagerie of the Master and Castle Nathria. The
scenario's UI assignment (50730) preserves its own coordinates. It has no
area field, and the original terrain and area table identify Revendreth
finale area 13556 and its named subareas. Reproduce the 768 × 576 preview
with `Prepare-RetailMinimapFrames.py <source-directory> --assigned-variant-overviews 1688`.
[The Master of Lies](https://warcraft.wiki.gg/wiki/The_Master_of_Lies),
[Revendreth map phases](https://warcraft.wiki.gg/wiki/Revendreth#Maps_and_subregions).

The Visions of N'Zoth versions of Uldum (1527) and the Vale of Eternal
Blossoms (1530) each offer three assault artwork previews under **Map
version**. Uldum uses Aqir, Black Empire and Amathet overlays 4103–4105
on art 1343. The Vale uses Mantid, Black Empire and Mogu overlays 4100–4102
on art 1342. The producer validates each native tile grid, original offset
and client condition. Each preview opens on the selected zone version
with the same geographic map bar. The artwork represents the published
assault extent. The player's current assault state comes from game evidence.
[Blizzard's Visions of N'Zoth notes](https://worldofwarcraft.blizzard.com/en-us/news/23227147/visions-of-nzoth-content-update-notes),
[Wowhead assault reference](https://www.wowhead.com/guide/visions-of-nzoth-assaults).

The Battle for Stromgarde maps 943 and 1044 offer the Horde and Alliance
artwork for Circle of Elements, Newstead and High Perch. Overlays 3881–3886
share art 968 and retain their individual player conditions. Each preview
shows one foothold on the exact selected Warfront frame. The previews
carry no evidence of current ownership.
Both Warfronts open from **Map version** under Arathi Highlands and keep
their exact IDs for linked tasks. Each also offers **Client terrain map**
from its own Retail world, 1876 or 1943. The previews use all 16 indexed
tiles in each published viewport. Four cells west of the indexed terrain
remain empty. The Alliance terrain includes the airship next to Stromgarde.
Reproduce the two terrain previews with `Prepare-RetailMinimapFrames.py
<source-directory> --terrain-versions 943 1044` and the verified
`stromgarde-warfront-terrain` source files.
[Warfront footholds](https://warcraft.wiki.gg/wiki/Battle_for_Stromgarde),
[Community filename index](https://github.com/wowdev/wow-listfile/releases/tag/202612280032).

Darkshore (62) offers four campaign versions under **Map version**:
**Battle for Darkshore · Alliance** (1203), **Battle for Darkshore · Horde**
(1332), **Warfront introduction · Horde** (1333) and **In Darkest Night**
(1338). The maps retain their own assignments on worlds 2105, 2111, 2129
and 2115 respectively. Their **Client terrain map** previews each use the
16 original tiles in the published viewport and retain the 14 cells with
no indexed terrain. Tasks keep their original map IDs. Reproduce the four
previews with `Prepare-RetailMinimapFrames.py <source-directory>
--terrain-versions 1203 1332 1333 1338` and the verified
`darkshore-warfront-terrain` source files.
[Battle for Darkshore](https://warcraft.wiki.gg/wiki/Battle_for_Darkshore),
[Horde introduction](https://www.wowhead.com/guide/story-of-battle-for-darkshore),
[In Darkest Night](https://www.wowhead.com/quest=53990/in-darkest-night).

The Retail **Client terrain map** action also opens seven verified
battleground and scenario frames. Alterac Valley (91), **Korrak's Revenge**
(1537) and **The Old Frostwolf** (2162) each use 35 tiles from their own
physical world. The Old Frostwolf is queue 2387 and scenario 2137, with its
own Alterac Valley assignment and no cosmetic parent. Eye of the Storm
(112) and **Rated Eye of the Storm** (397) each use 20 tiles. Deepwind Gorge
(1576) and its **Original battleground** version (519) each use 12 tiles,
including the original frame's 256-pixel textures. Every version retains its
own UI map ID and opens under the established geographic name. Reproduce
with `Prepare-RetailMinimapFrames.py <source-directory> --terrain-versions
91 1537 2162 112 397 519 1576` and the `alterac-variants-terrain` source files.
[Korrak's Revenge](https://worldofwarcraft.blizzard.com/en-us/news/24147266),
[The Old Frostwolf](https://www.wowhead.com/zone=14525/alterac-valley),
[Deepwind Gorge and Eye of the Storm](https://news.blizzard.com/en-gb/article/24010909/get-ready-for-the-battleground-blitz-brawl).

The original (92) and remastered (1339) Warsong Gulch each use nine
indexed Retail terrain tiles. Arathi Basin's original (93), remastered
(1366), **Arathi Blizzard** (837) and **Legacy Comp Stomp** (1383) use
twelve each. The current Arathi Basin Training Grounds queue 1147 points
to the remastered world 2107. The Comp Stomp frame belongs to world 2177.
**Southshore vs. Tarren Mill** opens under Hillsbrad Foothills on map 623
and uses all twenty 256-pixel tiles in its own published viewport. Each
linked task keeps its exact UI map ID. Reproduce the seven **Client terrain
map** previews with `Prepare-RetailMinimapFrames.py <source-directory>
--terrain-versions 92 93 623 837 1339 1366 1383` and the verified
`brawl-variants-terrain` source files.
[Battleground queue assignments](https://wago.tools/db2/BattlemasterListXMap?build=12.1.7.71586),
[Blizzard's PvP brawl guide](https://news.blizzard.com/en-us/article/20564524/jump-into-this-week-s-pvp-brawl).

Silvershard Mines (423) offers **North to West Track**, **North Track**,
**East Track** and **East to North Track** under **Map version**. Overlays
3511–3514 use seven original tiles on art 435. Each opens the selected
published track condition on the original battleground frame. These
previews do not represent a running match or change the map selection.
[Silvershard Mines track names](https://warcraft.wiki.gg/wiki/Mine_Cart_Courier),
[Blizzard's battleground description](https://worldofwarcraft.blizzard.com/en-us/news/6176110/the-future-of-pvp-in-mists-of-pandaria).

The Coiled Isle (2512) offers 26 views under **Map version → Terrain
details**. They use 10,073 original chunks from Retail 12.1.7.71586 and
the published assignment 69193. The crops include the complete tagged
footprints of the 26 areas. The original island illustration contains all
176 textures from the ten exploration rectangles listed by Leatrix Maps.
The delves and seven crypt or tomb maps keep their own illustrations.
Reproduce the previews with
`Prepare-RetailMinimapFrames.py <source-directory> --coiled-isle-terrain-details`
and the pinned `coiled-isle-terrain-review` files.
[The Coiled Isle](https://www.wowhead.com/guide/midnight/patch-12-1-overview-features-activities-rewards),
[Leatrix Maps 12.1.26](https://www.curseforge.com/wow/addons/leatrix-maps/files/10395847),
[Retail map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).

The Ringing Deeps Coreway minimap (2431) offers **Lower Coreway** from
overlay 4898 on art 1957. The preview retains all twelve native texture
tiles and condition 136072. In Darkshore (62), **Darkshore platform
(phase 12608)** draws overlay 4073 from tile 2481586 onto alternate art
1176. The receipt retains phase 12608 and condition 66907. The preview
keeps the original art dimensions and offset. Both choices open as
artwork previews without supplying player phase or map position.
[Coreway](https://warcraft.wiki.gg/wiki/Coreway),
[Darkshore](https://warcraft.wiki.gg/wiki/Darkshore).
The unphased Darkshore frames (62 and 1309) offer **Teldrassil shown**
with overlay 4070 from art 67. The phase with art 1176 keeps its own
artwork. Castle Nathria's Grand Walk (1735) offers **Passage open**
with overlay 4353 from art 1453. The native tile depicts the opening
from the circular room in the south of that floor.
Nerub-ar Palace (2292) offers **After the platform falls** using overlay
4882, condition 127592 and art 1867. The authored tile shows the Grand
Rampart after the central platform is gone.
[Nerub-ar Palace](https://warcraft.wiki.gg/wiki/Nerub-ar_Palace).
[Darkshore](https://warcraft.wiki.gg/wiki/Darkshore),
[Castle Nathria](https://warcraft.wiki.gg/wiki/Castle_Nathria).

Unverified patches are omitted. The Retail 12.1.7 reveal data from
[Leatrix Maps 12.1.26](https://www.curseforge.com/wow/addons/leatrix-maps/files/10395847)
corroborates additional Highmountain and Maw exploration layers. The producer uses the
native tile files after checking their frame and tile IDs. All three Maw views keep
separate art IDs and their native Beastwarrens tile grids. The legacy Maw
frame 1648 uses all twelve authored discovery layers on art 1329. Six
additional layers share their complete tile grids, rectangle, hit bounds,
flags and conditions with reviewed discovery layers on art 1649. The
producer checks those matches before composing art 1329's own layers.
The AreaTable IDs and coordinates of the two maps remain independent.
The receipts retain the review source separately from the native tile evidence.
These are display resources and do not
establish player exploration, quest progress, terrain access or route connectivity.

[MapUtils](https://www.curseforge.com/wow/addons/maputils/files/10196942/additional-files)
shows how native minimap tiles can supplement missing map artwork. For the six
unlinked Retail frames, use the exact Mainline assignment, WDT tile index and
BLP files in `RetailMinimapFrames-12.1.7.71586`. Retain one JSON receipt per UI ID
with its original assignment, WDT FileDataID and digest, and the complete row-major
tile coordinates, FileDataIDs and digests. The [MAID layout](https://skarndev.github.io/wowlib/python/wdt/chunks/)
identifies each minimap texture independently. Run
`python -B scripts/Prepare-RetailMinimapFrames.py <source-archive>` to verify these
inputs against the pinned Retail reference tables and produce `minimap-frames.zip`.
Pass `--darkshore-overview` with the directory containing the pinned
`darkshore-2131-native-sources.zip` to update the Darkshore phase entry in the
existing archive.
The `nazjatar-terrain-details` folder supplies `source-files.json` and the
named FileDataID `.casc` payloads for WDT 1574136, its indexed ADTs and
original minimap tiles. The terrain detail renderer is shared with Forever.
All 2,835 overview tile placements use imagery from the pinned Mainline product. The
`overview-2063` source folder retains 1,505 tiles and the 350 cells outside
the WDT's indexed terrain coverage. The latter stay unpainted in the image.
The `great-sea-2668` folder retains all 1,159 indexed minimap tiles, 2,233
cells outside indexed terrain coverage within the WDT, and 795 cells
beyond its grid. The last two groups retain the same neutral background.
Dragon Isles (2063) and The Great Sea (2668) render at 3006 × 2004 directly
from their original tiles. The larger images preserve coastal and terrain
detail at higher zoom while keeping the exact fractional crop of each
published assignment. Reproduce the two images in an existing archive with
`Prepare-RetailMinimapFrames.py <source-directory> --minimap-overviews 2063 2668`.

Run `python -B scripts/Prepare-RetailModelMinimaps.py <source-archive>` after
the terrain frames are prepared. The `wmo-1009` and `wmo-1705` folders contain
the pinned placement snapshots and native WDT, ADT, WMO and BLP source files.
The `wmo-1724-root` and `wmo-1728-root` folders contain the pinned root-model
snapshots, group models and texture tiles. The producer uses the matching
`WMOAreaTable.csv` in the same source archive to verify those group identities.
The source archive retains the texture table and placement snapshots from
26 December 2026.
The renderer checks the exact placement and group identities, the pinned
texture table and the reviewed bottom-up tile scale. It draws seven groups for
Atul'Aman and fourteen for Torghast Entrance. The Atul'Aman room in group 57059
matches native tile 1895552. The alpha silhouette overlaps 94.1% of the model
union at two pixels per local yard. The unavailable tile 1895554 starts at
pixel 256, to the right of the room's 159-pixel footprint. The receipt retains
the unavailable tile. The two other Atul'Aman groups and six Torghast Entrance
groups still lack suitable minimap artwork.
[Model minimap texture table](https://wago.tools/db2/WmoMinimapTexture?build=12.1.7.71586),
[World of MapCraft's model-group method](https://www.iamcal.com/world-of-mapcraft/).

The community file list identifies the twelve legacy Atul'Aman world-map
tiles. The exact Retail archive contains all twelve. The producer pins the
tile digests and checks their dimensions. The published illustration and the
placed minimap agree on the northern stairs, triangular eastern chamber and
curved southwest entrance in the same 1002 × 668 frame. The illustration
opens by default on UI map 1009. **Map version → Client minimap (partial)**
opens the retained model minimap.
[Community file list](https://github.com/wowdev/wow-listfile),
[Atul'Aman illustration](https://warcraft.wiki.gg/wiki/Zandalar_micro_dungeon_maps#Atul%27Aman).

The same native tile sequence identifies the Ardenweald scenario
illustration under `covenant_ard_torghast`. The current Retail archive
supplies all twelve tiles. The illustration agrees with the circular
western hall, north-eastern terminal and connecting corridors in the
placed model minimap. UI map 1720 retains that minimap as a preview.

The two selectable legacy Torghast floors 1616 and 1617 open their original
illustrations from unlinked art 1372 and 1373. The 150 tiles per floor are
present in the pinned Retail archive. The producer verifies the tile grid,
physical map and two separate object placements. The illustrations' central
rooms and corridors align within their own map edges. The current model
extends beyond the eastern end of the drawings. The atlas retains the
client's deprecated floor names. Store the pinned `UiMapArtTile.csv`, object
tile 2461799 and the original artwork tiles in the source archive's
`legacy-torghast` directory.

Torghast test floor JT_New_A (1614) opens a partial client minimap within
its own 825 by 550 yard frame. All 87 rows identify placements in the pinned
Torghast object grid. Nine assignments name groups absent from the model
currently at their placement. The model layer uses 26 groups and retains
the reason and source identity for the other 61. Six exact WDT minimap tiles
supply additional floor pixels. Those tiles agree with 90.3% of the opaque
model layer, with a median maximum channel difference of 17. The source receipt
retains the WMO group headers, placement records, unpainted portions and the
terrain tile digests. The view stays on its original test-floor identity and
supplies no geographic overlays.
[Retail UI map inventory](https://warcraft.wiki.gg/wiki/UiMapID).

Map Floor 10 (1656) opens the archived Alpha_TG_R01 illustration. The
community file list names its 150 numbered tiles, and all 150 are readable
from the exact Retail CASC archive. Related linked Torghast sets verify the
15 by 10 row-major numbering. The illustrated floor footprint agrees with
the placed minimap in the published 1656 frame. The source receipt retains
the original tile hashes, listfile selection and measured overlap.
**Map version → Client minimap (partial)** opens the 64 placed texture
groups. The other 89 assignments have no minimap texture records in this
build. Store the original files and ordered listfile selection in
`legacy-torghast/alpha-tg-r01` and the model inputs in `wmo-1656`.
[Community file list revision](https://github.com/wowdev/wow-listfile/releases/tag/202612280032).

The two selectable alpha maps (1659 and 1661) now open their native world minimap
composites. Their own WDT indexes two and four original terrain minimap tiles,
respectively. The source tiles show the central rooms and connect to the eight
previously reviewed model groups in each map. The producer places both sources
in the published UI frame. Opaque native world pixels take precedence over
model-only details wherever the sources overlap. About 70% of the opaque model
pixels overlap the world minimap rooms, with a median shared color error of 15
levels per channel maximum. **Map version → Client minimap (partial)** opens
the unchanged model-only image.
A check of all 2,294 object files indexed by the Torghast WDT accounts for 42
of 62 placements on 1659 and 36 of 66 on 1661. Missing placements and groups
appear in the receipts. Keep the pinned object files in
`torghast-remaining-placement-review`, the model sources in `wmo-1659` and
`wmo-1661`, and the six new original BLPs and their WDT in
`alpha-world-minimap-review`.
[Original WDT](https://wago.tools/api/info/2461919),
[original 1659 center tile](https://wago.tools/api/info/3523604),
[original 1661 center tile](https://wago.tools/api/info/3524004).
UI map 1615 has three conflicting assignment frames. Its initial view shows
three model details in their original texture grids. **Map version → Minimap details**
also opens three native floor previews using assignments 48177, 48184 and 48188.
Each world minimap preview is cropped to its own viewport from the original
WDT tile index. None establishes a shared position transform. Keep the model
and placement sources in `wmo-1615`, and the world tiles and WDT in
`legacy-wdt-art-review`.
[Retail map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).

Torghast Entrance offers **Entrance minimap** (1705) and **Illustrated
entrance** (1911) in the map version menu under the same Maw breadcrumb.
The illustrated map has art ID 1371 and physical map 2453. The producer
verifies all twenty group
assignments and the exact positions, rotations, scales and model IDs of the
four placed objects. Three placements use different sets of decorative
objects. Both choices keep their own map IDs, artwork and observation frames.
The exact-build wmo-1705 source directory includes WDT 3777022 and ADT
3777376 for the illustrated variant.

**Entrance minimap** shows the expanded corridor view directly. Both
entrance maps also offer it under **Map version → Terrain details**.
The artwork places the same 14 verified groups on an expanded canvas
before fitting it to the window. It recovers 5,149
painted pixels at the original scale, including the corridor ends beyond the
north and south edges of the client viewport.
The receipt keeps the published viewport, the expanded artwork bounds and the
six groups lacking matching artwork. On map 1705 the display maps the
original viewport into the expanded image at the verified crop and scale.
Player and objective coordinates keep their original map frame. The
standalone preview uses its own frame. If the expanded image digest changes
or the image is unavailable, the map uses the original viewport. Reproduce
the image with `Prepare-RetailModelMinimaps.py` and the same source archive.

The 12.1.7.71586 artwork pack contains 293 revealed composites, including 70 Torghast maps.
Fourteen outdoor rows lack native WorldMapOverlayTile records for Azshara, Terokkar
Forest and Kezan. The native Kezan exploration composite already contains the
populated city shown by the named legacy tiles. Adding those individual
tiles to the existing composite largely repeats the same illustration. The
corresponding public images are visual references with unknown publisher builds. [Azshara](https://wow.zamimg.com/images/wow/maps/enus/original/16-0.jpg),
[Terokkar Forest](https://wow.zamimg.com/images/wow/maps/enus/original/3519-0.jpg),
[Kezan](https://wow.zamimg.com/images/wow/maps/enus/original/4737-0.jpg).

The community listfile names four legacy **The Ruined Reaches** textures under
the Azshara namespace. Its file information reports Classic or Classic Beta
sources for those IDs. All four requests for the exact Retail build returned
empty content. The Retail atlas keeps the native Azshara illustration as its
default. **Map version → Client terrain map** opens the full original minimap
for Azshara (76) and its adventure-map frame (1317), including the Ruined Reaches.
Every cell in each frame is covered by the same 88 tiles indexed by Kalimdor's
exact-build WDT 782779. The views have separate assignment receipts (39829 and
45887). Their shared terrain image is a display preview with its own source
hash, so closing it returns to the selected illustration and its map overlays.
[File list](https://github.com/wowdev/wow-listfile),
[Classic texture record](https://wago.tools/api/info/2212569),
[Classic Beta texture record](https://wago.tools/api/info/2995875).

**Client terrain map** also opens the exact-build minimap for Kezan (194)
and Terokkar Forest (108). Their own WDT indexes cover every cell of their
published viewports. Kezan's nine original 256-pixel tiles show the docks,
offshore structures and the city. Terokkar Forest uses 88 native 512-pixel
tiles. Both previews retain the client-authored illustration as the default.

**Terrain details** offers dedicated native views for all fourteen areas
whose legacy exploration records have no layer-zero tiles. The Ruined Reaches
opens from Azshara (76) and its adventure map (1317). It contains all 1,052
tagged chunks, including 32 beyond their shared viewport. Terokkar Forest
(108) has five views using 1,258 chunks
in assignment 39880. Kezan (194) has eight views using 414 chunks in
assignment 40510. Kezan's original tiles are 256 pixels per side. These
previews use the exact Retail 12.1.7.71586 terrain sources at their original
scale and leave the painted zone frames available. Reproduce the previews
with `Prepare-RetailMinimapFrames.py <source-directory>
--legacy-exploration-terrain-details` and the pinned
`legacy-exploration-terrain-review` files.
[Skettis in Terokkar Forest](https://warcraft.wiki.gg/wiki/Skettis),
[Kezan](https://warcraft.wiki.gg/wiki/Kezan).

Ardenweald (1565) offers the native adventure-map view (1643) through the
same menu. Both assignments identify area 11510 in physical map 2222.
They share 98.8% of the world map's footprint and 92.0% of the adventure
map's footprint. The image preview uses the adventure map's own viewport and
exact-build receipt.
[Retail UI map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).


### Forever exploration artwork

The Prismatic Talus client minimap contains the original tiles for all seven
interior groups. The root and group headers both mark the eighth group (18879)
as exterior. It has no published minimap tile. The bundled floor now draws
4,841 additional pixels of the exterior with its original opaque materials.
The receipt records 96.7% coverage of the interior silhouette and 97.2% of
the whole model after recovery, up from 80.3% for the original tiles alone.

Prismatic Talus opens a verified local diagram from the configured Forever
installation. It checks Leatrix Maps first, followed by Dungeon Maps Navigation.
**Map version → Open local dungeon diagram** accepts a reviewed add-on ZIP or an
unpacked Leatrix atlas and gives the selected file priority over installed sources.
Leatrix Maps 1.60.44 through 1.60.48 for Forever contain identical Prismatic Talus
pixels. Dungeon Maps Navigation 1.11.0 and 2.9.8 contain the same six tiles in
row-major order for the 3 × 2 illustration by Santiago Reyes. The SHA-256 of
the concatenated, ordered tile payloads is
`8F49F8E2C7029E8115669DA772459A8F33CADB94C84B3178CBEF9D722713A1C8`.
The original paths are `DungeonNav/Art` in 1.11.0 and `DungeonNav/Media/Art` in 2.9.8.
The application verifies the atlas or tile digest for Forever build 71619.
It stores the chosen view per character, including a preference for the client
minimap. If the selected file cannot be verified, it uses a verified installed
source or the client minimap. The diagrams are read locally and use their own
frame, separate from geographic overlays and positions.
[Leatrix Maps Forever releases](https://www.curseforge.com/wow/addons/leatrix-maps/files/all),
[Dungeon Maps Navigation 1.11.0](https://www.curseforge.com/wow/addons/dungeon-maps-navigation/files/9955741),
[Dungeon Maps Navigation 2.9.8](https://www.curseforge.com/wow/addons/dungeon-maps-navigation/files/10617373).

The same local artwork reader offers the illustrated **Vor'danaar Prison**
and **The Shadow Expanse** floors of The Barrow Deeps. Dungeon Maps Navigation
2.9.8 associates its six row-major tiles per floor with Forever physical map
3052, floor areas 17181 and 17189. The companion matches those floors against its
Forever 1.60.1.71619 native floor catalogue. The add-on declares compatibility
with 1.60.1. The source archive SHA-256 is
`88B77DCEB549DC1454D7B9BCA4FF414FDFB48A6EDC034E955E739B20C8C3D870`.
The original illustration credit is Santiago Reyes. The existing map version
selector accepts the local add-on ZIP or reads the installed tiles. It retains
the native minimap as a selectable view. The optional illustrations are read
locally and use the illustrator's frame.
[Dungeon Maps Navigation 2.9.8](https://www.curseforge.com/wow/addons/dungeon-maps-navigation/files/10617373),
[Vor'danaar Prison illustration and credit](https://wow.misttrek.com/forever/maps/barrow-deeps/vor-danaar-prison),
[The Shadow Expanse illustration and credit](https://wow.misttrek.com/forever/maps/barrow-deeps/the-shadow-expanse).

The 30 December artwork audit checked both lower Barrow Deeps floors
against all 41 base group headers of the placed Forever model 20443.
Each group belongs to exactly one of the three published minimap floors.
The 45 installed lower-floor tiles cover all groups assigned to those
floors. Six other native texture records reference the same groups.
Tiles 8415455 and 8415491 are transparent. Tile 8111247 adds no opaque
pixels to The Shadow Expanse at its native offset. In the prison, 8111731
would draw part of the floor above or below the prison view. Tiles
8111346 and 8111702 add pixels mostly outside the reviewed room surfaces
when registered against the current floor composition. The original floor
images retain their verified composition.
[Verified floor layout](https://github.com/Checkov23/ForeverDungeonRoutes/blob/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe/ForeverDungeonRoutes/Data/Minimaps.lua),
[Forever tile inventory](https://wago.tools/db2/WmoMinimapTexture?build=1.60.1.71619).

The three Upper Blackrock Spire floor images include every original
texture record for their 29 reviewed groups. Hall of Binding group
84061 has a gap between visible sections in tile 8113911. Rendering the
group's original opaque model materials from above added zero pixels
inside that gap. The published tile keeps the visible surfaces at both ends.
[Upper Blackrock Spire floor layout](https://github.com/Checkov23/ForeverDungeonRoutes/blob/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe/ForeverDungeonRoutes/Data/Minimaps.lua).

**Map version → Cave and interior minimaps** opens placed model imagery for
141 placements across 39 parent zones in Forever 1.60.1.71619. It includes Frostmane Hold in Dun Morogh, both mines in
Elwynn Forest, several barrow dens, Timbermaw Hold in Felwood and Uldaman's
outdoor approach in the Badlands. The archive lists the areas and their parent zones.
The parent zone's normal map stays visible behind the preview. The cave
images have no player-coordinate transform and supply no route evidence.
The optional cave archive can be loaded independently of the Forever base maps.

The same selector opens four more placed interiors in Forever 1.60.1.71619.
**The Mountain Den · Outer chamber** opens from Dun Morogh, where Call of
Fire brings players to the cave. **Twilight's Run · Cave interior** opens
from Silithus. Deadwind Pass offers distinct eastern and western views of
**The Master's Cellar**. Their verified placements are on opposite sides
of the road. Smooth Map identified the four models. The companion verifies
their placements against the original WDT and ADT and draws only the
client's matching original floor tiles. The four previews cover 95.7% to
98.9% of their reviewed model footprints.
[Smooth Map Assets](https://www.curseforge.com/wow/addons/smooth-map-assets/files/10690970),
[Call of Fire](https://www.wowhead.com/forever/quest=94468/call-of-fire),
[Vyral the Vile](https://wow.gamerstogether.cz/en/forever/quest/8321/),
[Deadwind Pass map](https://wowfdb.com/zones/deadwind-pass/map/).

Westfall's **Interior fragments** menu also offers **The Deadmines · Exit
tunnel**. The Dagger Hills placement (76922) contains the documented
Westfall exit near 38.8, 84.2 and is separate from the Moonbrook approach.
The map uses eight native floor tiles. Seven model groups passed the
standard check. The remaining group (253) supplies 544 verified texture
pixels after registering the original tile, for 94.2% total footprint coverage.
[Forever Deadmines exit and quest location](https://gamer-guides.com/warcraft-forever/deadmines-guide/).

Loch Modan's **Stonesplinter Valley · Upper tunnel** preview uses the two
native groups of placement 566969, including the group containing Mountaineer
Ylva's published location at 31.8, 86.3. The captured tiles cover 95.1% of the
reviewed footprint. The exact placement is tilted, so the preview retains
its model orientation and is labeled accordingly.
[Banner of the Fallen](https://zephras.com/forever/enUS/quest/86585/).

Feralas's **The Writhing Deep · Eastern hive** uses ten original floor
tiles from placement 337630. One of its seven groups contains the recorded
Tyrant of the Hive location at 77.8, 62.2. The preview retains model
orientation and covers 98.3% of the reviewed footprint. The western hive
(337629) has its own existing preview and contains the Zukk'ash Pod.
[Eastern hive encounter](https://azeroth.wiki/forever/map/feralas/tyrant-of-the-hive),
[western hive quest location](https://forg.gg/en/forever/quest/4135).

Update the current approach archive with the pinned Smooth Map
`Places.lua` inventory and the matching Forever installation.

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --smooth-map-interiors <Places.lua>
```

Mulgore (1412) offers **Map version → Cave and interior minimaps → Seer
Wiserunner's cave**. Forever 1.60.1.71619 places the original cave model at
placement 175997 in Kalimdor object tile 784651. The documented Rite of
Vision turn-in falls inside the silhouette of the original interior group
1650. The source group and placement use name set 24 under Mulgore area
215. The preview uses original minimap tile 214406. The receipt includes
the assignment, original placement, texture and quest references.
[Seer Wiserunner](https://azeroth.wiki/forever/creatures/seer-wiserunner),
[Rite of Vision](https://www.wowhead.com/forever/quest=772/rite-of-vision).

Eastern Plaguelands (1423) offers **Terrain details → Stratholme · Main
gate**. The original terrain image shows the front gate, its bridge and
the approach from Plaguewood. The receipt verifies 91 chunks of Stratholme
area 2279 inside the exact Forever frame and preserves both original tile
identities (204672 and 204712).
[Stratholme entrance map](https://wowhandbook.com/zones/dungeons/stratholme/).

The same map offers **Stratholme · Service gate**. Four native tiles show the
eastern entrance and the surrounding road. The crop includes all 21 Eastwall
Gate chunks (area 2625) on those tiles, in the same Eastern Plaguelands
assignment (46733). Reproduce both views with the Forever approach artwork
producer.
[Stratholme Service Entrance](https://foreverbase.org/en/db/instance/stratholme-service-entrance/).

Tanaris (1446) offers three original outdoor images in **Terrain details**:
**Caverns of Time · Approach**, **Gates of Uldum**, and **Steamwheedle Port ·
Dock**. The first two show the exterior approaches. The Steamwheedle image
shows its ferry pier, and Riverglades (2548) offers **Powderfuse Port · Dock**
for the other harbor. The exact Forever client verifies 111, 21, 143 and 119
terrain chunks respectively in areas 2300, 989, 977 and 16727. The images use
the four original tiles in each Tanaris frame and two original tiles for
Powderfuse Port.
[Explore Tanaris](https://azeroth.wiki/forever/achievements/explore-tanaris),
[Seeing What Happens](https://www.wowhead.com/forever/quest=2946/seeing-what-happens),
[Riverglades zone overview](https://www.wowhead.com/forever/guide/riverglades-zone-overview),
[Riverglades docks](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/riverglades-travel/).

Badlands (1418) offers separate **Uldaman · Main entrance approach** and
**Uldaman · Back entrance approach** views under **Terrain details**. They
show the outdoor excavation at The Maker's Terrace and the ravine at
Dustwind Gulch, using 60 and 72 verified terrain chunks from areas 1897 and
1898. The original underground previews now identify the two entrances by
name, based on the verified outdoor model placements 180253 and 355584.
[Uldaman entrance coordinates](https://questing.wiki/wow-forever/dungeons/uldaman/).

Forever 1.60.1.71619 offers four native encounter previews under
**Map version → Terrain details**. Blasted Lands shows **The Tainted
Scar** (world 2789), Azshara shows **Storm Cliffs** (2791), Silithus
shows **The Crystal Vale** (2804), and Mount Hyjal shows **Archimonde's
Fall** (3049). Their native grids contain 9, 20, 9 and 9 original tiles,
respectively. Every terrain chunk matches the encounter's exact area ID.
The previews keep their native proportions and carry no coordinates or
entrance claims. Archimonde's Fall uses the exact-build public WDT and
ADT records since the local archive could only read its nine textures.
The sources associate the encounters with their geographic zones.
The preview establishes the map artwork present in this client build.
To add the terrain to a prepared approach archive, run
`Prepare-ForeverEncounterTerrain.py <source-directory> <exact-tables> <approach-art.zip> <output>`.
Each encounter source folder contains its original WDT, ADTs and BLPs
and a pinned `files.json` of SHA-256 digests.
[The Tainted Scar](https://foreverbase.org/en/db/instance/the-tainted-scar/),
[Storm Cliffs and The Crystal Vale](https://foreverdb.net/dungeons/overview),
[Archimonde's Fall in the Taldramir questline](https://www.zockify.com/forever/taldramir/),
[Exact Archimonde's Fall terrain index](https://wago.tools/api/casc/7580104?version=1.60.1.71619).

The producer verifies each WDT object tile and model placement against the
parent zone assignment, the area's name set, and the original minimap grid.
Unpublished or misaligned groups are omitted in the preview. The receipts
retain their omissions and the measured coverage of available model geometry
(80.2% to 99.3%). Skull Rock and Burning Blade Coven use the same model
with distinct placements, name sets, and north orientations. The producer
reads the original `wowf` files from the exact game build. The pinned
[OpenMap cave reference](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/CaveMinimap.lua)
provides source context. The expanded review checked 102 named model placements
whose bounds intersect the addon cave ranges. It excludes unresolved multiple
placements and insufficient coverage. Drywhisker Gorge, Jintha'Alor and Fungal
Rock share native minimap tile 215101. [OpenMap's documented tile repair](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/tools/map-caves/minimap.py)
identifies a white block baked over the cave mouth. The producer pins the
source tile hash and makes only the block's original RGBA color transparent
inside the reviewed rectangle. The receipt records the rectangle and source.
Serpent's Coil and Boulder Lode Mine use two placements of the same model.
Their coverage check uses rendered triangles from the native MOPY flags and
omits collision-only geometry from the comparison. The receipts identify that
coverage basis and preserve the original art and placement sources.
[WMO polygon material and render flags](https://skarndev.github.io/wowlib/python/wmo/group-chunks/).
For the interior-only previews, the producer checks groups marked as interior
in both the root MOGI listing and the corresponding MOGP header. Exterior
geometry is outside the preview scope. The receipts identify the geometry
basis and list the omitted exterior groups. The Den in Durotar also excludes collision-only
faces from its interior coverage comparison. A broader scan of the current
Forever outdoor WDT object tiles yielded 22 more reviewed named interiors,
including Brill Town Hall, Thunderbrew Distillery and Razor Hill Barracks.
Their native placement, parent zone and interior images pass the same checks.
For five models with more than one detail level, the producer follows the
root group count and uses only the primary block of group file IDs. For
25 additional placements with shared area names, the atlas keeps each
placement and original rotation separate. This includes the two Alterac
Valley passages on the Alterac Mountains map and three Aerie Peak
interiors. Their names and parent-zone bindings come from the current
Forever tables. [WMO group file IDs](https://www.getmangos.eu/wiki/referenceinfo/clientfiles/wmo-file-r20030/#gfid-legion).
[OpenMap group format](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/tools/map-caves/wmo.py).
The initial group of 16 interior fragments covered 63.3% to 79.8% of each
placed model's footprint. Original tiles with verified world positions now
supply more complete views for Shadow Grave, The Undercroft and The Sepulcher.
CloudeMap's building data reveals the original tile positions for nine of
the remaining fragments, including Mardenholde Keep, Fenris Keep, Quel'Danil
Lodge, Menethil Keep, Blackrock Stronghold, Westbrook Garrison, Kargathia Keep,
Foothold Citadel and the larger interior at Thunder Axe Fortress. The producer
reads the pinned Lua data as text and verifies the tiles against each placed
model. Both named Thunder Axe Fortress placements have complete interior
previews under Desolace. [CloudeMap 0.23.1](https://www.curseforge.com/wow/addons/cloudemap/files/10520618).

The Shadowbreak Ravine tower in Desolace and the Thandol Span tower in the
Wetlands also have their own previews under the surrounding zone. The
first model's name set identifies Shadowbreak Ravine. Native terrain at
the base of the second model identifies the Thandol Span.
[Shadowbreak Ravine tower](https://warcraft.wiki.gg/wiki/Notes_on_Draenethyst).
[Thandol Span tower](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/thandol-span-rustlocke-explosives-refuge-pointe/).


The same preview menu includes six interior minimaps on the Forever
battlegrounds. Alterac Valley has two distinct Dun Baldar placements and
Stonehearth Outpost. Warsong Gulch has the interior approaches of
Silverwing Hold and Warsong Lumber Mill. Arathi Basin has Trollbane Hall.
OpenMap's battleground work points to the native detail. The producer
checks each current Forever battleground assignment, ADT placement and named
WMO. The six previews cover 90.4% to 98.0% of their verified interior group
footprints.
[OpenMap battleground notes](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/CHANGELOG.md#v0814-2026-11-27).

**Map version → Terrain details → Dalaran** shows the outdoor city on
the Forever Alterac Mountains map. The crop uses nine native minimap tiles
from Eastern Kingdoms WDT 775971. The terrain chunks contain all 263
reviewed cells of Dalaran's AreaTable 279 within Alterac Mountains assignment
46726. The archive preserves the crop, native tile coordinates and source
hashes. The separate City of Dalaran dungeon retains its own floor artwork.
[Blizzard's Forever dungeon overview](https://worldofwarcraft.blizzard.com/en-us/news/24301455),
[City of Dalaran at launch](https://raiddex.com/en/wow-forever/guides/city-of-dalaran).

From the same **Alterac Mountains** map, **Cave and interior minimaps**
contains 24 named Dalaran city interiors, including the Merchant's Bank,
the Violet Gate and Talismanic Textiles. **Interior fragments** contains
the visible portions of the Sky Enclave and the Violet Citadel. BetterMaps
1.36.3 identifies the Dalaran model through 95 matching tile IDs and its
published position. Each preview uses named world-model groups and
textures from the matching outdoor placement (65105198) in Forever
1.60.1.71619. The parent map uses the original Alterac Mountains artwork.
[BetterMaps 1.36.3](https://www.curseforge.com/wow/addons/bettermaps/files/9616272),
[Dalaran trainer locations](https://wowforeverinfo.com/guides/where-is-it/).

Update an existing approach archive with the matching client and exact tables:

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --dalaran-interiors <BetterMaps-1.36.3.zip>
```

Pass `--dalaran-interior-reference <BetterMaps-1.36.3.zip>` when rebuilding
the approach archive with `--approach-map`.

**Map version → Terrain details → Client terrain overview** opens the
instance's original minimap overview for City of Dalaran, Excavation Site:
Wetlands, Ruins of Lordaeron and The Hall of Thanes. These previews use
physical maps 2959, 2998, 2999 and 3065 on Forever 1.60.1.71619. Existing
dungeon floors remain independently selectable. The terrain is an overview
and has no floor-marker transform.

ForeverDungeonMap supplies the reviewed tile inventory for the latter three
instances. The producer matches their FileDataIDs to the exact Forever WDT
grid and verifies the terrain chunk areas. The City of Dalaran preview uses
the original Forever instance tiles and the named city terrain; the archived
Retail diagrams mentioned by the add-on belong to other UI maps. The Hall
of Thanes crop retains the visible structure inside the add-on's reviewed
tile window. The receipts preserve the crop, WDT, area counts and tile hashes.
[ForeverDungeonMap source release](https://www.curseforge.com/wow/addons/foreverdungeonmap/files/9853306),
[Blizzard's dungeon overview](https://worldofwarcraft.blizzard.com/en-us/news/24301455).

The Drowned City exposes **Atal'Byzal** and its instance **Sunken Hollow**
under **Map version → Cave and interior minimaps**. Client WMO name sets
bind them to AreaTable 17046 and 17037 in the dungeon (physical map 2970).
The artwork retains model orientation. The renderer verifies 97.4% and
97.3% of the reviewed interior footprints. The similarly named entrance
caves on the Stranglethorn map keep their separate outdoor placements.

**Blackmaw Grove cave** uses the original interior tiles for physical map
2974. The exact client's name sets 18 and 19 each bind model 714's same
eight groups to AreaTable 17311 and name the model The Cave. The preview
shows 97.3% of the reviewed interior footprint in model orientation. The
client uses this model in Sunken Hollow as well. The exterior grove and the
six illustrated dungeon floors keep their own views. Dungeon Map independently
indexes the same native cave textures on Blackmaw Hold.
[Blackmaw Hold](https://foreverbase.org/en/db/instance/blackmaw-hold/),
[Dungeon Map 0.6.8](https://www.curseforge.com/wow/addons/dungeon-map/files/10601667).

Five other Blackmaw Hold views use floor-specific groups of native minimap
tiles. Dungeon Map's published tile lists distinguish Festering Grotto,
the entrance, lower paths and central chamber of the Great Cave, and the
space below the pool. The producer matches the lists against the original
Forever group textures for models 19121 and 19081. The views show 98.2–99.5%
of the reviewed groups' model contours. Festering Grotto is an **Interior
fragments** preview because its source view splits two model groups.
Only the matching selected floor exposes each view. The images use model
orientation and have no floor position transform.
[Dungeon Map 0.6.8](https://www.curseforge.com/wow/addons/dungeon-map/files/10601667),
[Blackmaw Hold floor references](https://wofwforever.com/en/dungeons/blackmaw-hold/).

The same menu opens two Hall of Thanes interior views, four Scholomance
floors, the Detention Block and Shadowforge City in Blackrock Depths, and
six Dire Maul sections scoped to the North, West and East wings. The
producer verifies the original model placements in each exact Forever
world. Dungeon Map's published lists define the tiles for each section.
The two Hall of Thanes sections open from its one atlas map. Each Dire Maul
preview stays with its own wing and floor within the shared physical game map.
Five Blackrock Depths and Dire Maul previews recover 14 previously omitted
rooms using the original tiles assigned to each section. The images preserve
the model orientation.
[Dungeon Map 0.6.8](https://www.curseforge.com/wow/addons/dungeon-map/files/10601667),
[Hall of Thanes](https://www.warcrafttavern.com/forever/guides/hall-of-thanes/),
[Forever dungeon overview](https://www.wowhead.com/forever/guide/dungeons-overview-locations-details).

A separate bounded native artwork archive adds twenty interior views
for Shadowfang Keep, Blackfathom Deeps, Uldaman, Gnomeregan, Sunken Temple,
Scarlet Monastery and Maraudon. The source sections are matched to original
group tiles in the same client and to the exact browse map. Where the atlas
combines sections, their previews remain separately selectable on that atlas
map. Scarlet Monastery's three verified views are confined to their Graveyard,
Armory and Cathedral maps. Fourteen views now use published tile positions
checked against the original client rooms. Ten clear the reviewed 93%
section and 85% per-room thresholds. The Maraudon previews recover seven
rooms across two levels. Gnomeregan's Launch Bay and Engineering Labs
preview retains its fragment label. **Engineering Labs · Lower level** opens
from the same atlas floor under **Map version → Cave and interior minimaps**.
Its three original tiles come from source floor 4. They cover 99.6% of the
lower chamber and its connecting passage, in native groups 1141, 1142 and
1153. The lower room sits beneath group 1161 of the upper preview.
The archive records the source build, original floor
tile lists, and the recovered room IDs. The existing cave artwork remains available when only the extra
archive is absent.
[Dungeon Map 0.6.8](https://www.curseforge.com/wow/addons/dungeon-map/files/10601667),
[Shadowfang Keep floor references](https://efficient.games/wowf/dungeons/id33),
[Uldaman floor references](https://endgametools.com/en/wow-forever/dungeons/uldaman).

**The Underbelly** opens under **Map version → Interior fragments** in
Alterac Mountains and City of Dalaran. Outdoor Dalaran (area 279) uses
placement 65105198 in ADT 777743, indexed by Eastern Kingdoms WDT 775971.
The dungeon (area 16560) uses placement 69298959 in ADT 6983026, indexed
by WDT 6982267. The two placements have the same model, transform and
named sewer groups. The preview shares one image built from 15 original
tiles at their published positions, with missing floor details filled from
original model textures. The same image can open alongside either exact
map selection.
[Atal'Byzal](https://wow.misttrek.com/forever/maps/the-drowned-city/atal-byzal),
[The Drowned City areas](https://foreverbase.org/en/db/instance/the-drowned-city/),
[The Underbelly at launch](https://www.wow-pro.com/city-of-dalaran-guide-wow-forever/),
[Forever Simple World Map 0.89.0 tile positions](https://www.curseforge.com/wow/addons/forever-simple-world-map/files/10649678).

**Map version → Cave maps** opens 39 original painted cave maps. The
pinned OpenMap and Maps Forever cave inventories supply names, original tile
lists and bounds. For 24 maps, the full grid agrees with one unlinked art record in
the exact Forever client tables. For the other 15, including Night Web's
Hollow and Echo Ridge Mine, all twelve original filenames identify one
micro-map directory and numbered tile grid. The textures are readable from
the exact Forever client. The reviewed parent assignment must contain the
complete source bounds. Five dungeon approaches use the exact client's
dungeon area records and published exterior reference points to verify
identity. Maraudon has two approach illustrations. The Frostmane Hovel
illustration uses the current Coldridge Valley area and the documented
Dun Morogh location. Blackrock Mountain
opens from Burning Steppes, whose assignment contains all three frames.
Tiragarde Keep, Fargodeep Mine and Blackrock Mountain retain their
distinct illustrations. The receipts preserve their original art IDs,
parent assignments, tile coordinates and hashes.
[OpenMap painted cave inventory](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/Caves.lua),
[community file list](https://github.com/wowdev/wow-listfile/releases/tag/202612280032),
[Lore Forever: Frostmane Hovel](https://loreforeverwow.com/lore/subzone/frostmane-hovel).

**Gnomeregan Approach** opens from Dun Morogh as a painted 12-tile map
from unlinked art 1217. The published bounds are inside native assignment
46736 and contain the client reference point for dungeon world 90. The
elevator hall, curved southern passage and two branches match the existing
Forever model preview from outdoor placement 324550. The painted view
has no position transform. [Maps Forever 1.0.4](https://www.curseforge.com/wow/addons/maps-forever/files/10720967),
[Forever Gnomeregan exterior](https://www.method.gg/wow-forever/dungeons/gnomeregan).

Reproduce `vendor/maps/cave-art.zip` using the pinned CSV tables and
OpenMap and Maps Forever inventories.

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <output.zip> --illustration-tables <exact-art-csv-directory> --openmap-caves <Caves.lua> --maps-forever <MapsForever-v1.0.4-forever.zip> --openmap-minimap <CaveMinimap.lua> --cloudemap <CloudeMap-0.23.1.zip> --listfile <community-listfile.csv> --dungeon-map <ForeverDungeonMap-v0.8.0-forever.zip> --dungeon-floor-map <DungeonMap-0.6.8.zip> --dungeon-positions <ForeverWorldMap-0.89.0-minimal.zip> --palimpsest-interiors <Palimpsest_RealMapTerrain_Forever_Interiors-0.8.1.zip> --cave-materials <native-material-directory>
```

Dawning Wood Catacombs (2098) shows the lower passage between native
groups 17614 and 17621. The original tile of group 17616 depicts the
dark upper cap. The exact client's geometry, texture coordinates and
five pinned diffuse textures recover the floor beneath it. The producer
checks both native portals and draws the passage into the existing map.
Place exact-build files 127090, 127730, 127809, 127704 and 130239 in
the materials directory as `<file-id>.blp`. The archive records their
source hashes.
[Build-specific material example](https://wago.tools/api/casc/127809?version=1.60.1.71619),
[WMO texture coordinates](https://skarndev.github.io/wowlib/python/wmo/root-chunks/),
[Forever connecting passage observation](https://zephras.com/forever/enUS/npc/503/).

Reproduce `vendor/maps/dungeon-sections.zip` by passing the same CASC library,
exact Forever installation and CSV directory to
`Prepare-ForeverCaveArtwork.py` with that output path and
`--dungeon-floor-map <DungeonMap-0.6.8.zip> --dungeon-positions <ForeverWorldMap-0.89.0-minimal.zip> --extra-dungeon-sections`.
Append the Lower Blackrock Spire client floors and Blackrock Stadium with the preparation
command in [the Forever map catalogue](../vendor/maps/README.md).

The Forever approach archive adds eight native WMO minimaps and two outdoor
terrain details for 1.60.1.71619. HiddenMaps supplied public location evidence.
The generator verifies the outdoor WDT placement and its overlap with the parent
zone for each model, and the exact native area chunks for Dire Maul and Razorfen
Downs. The installed client supplies all pixels. Receipts retain the pinned
addon release and entry hashes, native file digests, model groups and placement
or terrain bounds. HiddenMaps source files and images are excluded from the
archive. Five interiors appear under Interior fragments because some group
tiles were omitted. The one-degree tilt in the Maraudon placement is preserved
in the receipt and approximated as a level plan view.
[HiddenMaps 1.2.2](https://www.curseforge.com/wow/addons/hiddenmaps/files/9496110).

The same archive supplies Gilneas and Gilneas City terrain previews on the
Forever Eastern Kingdoms map (1415). Seamless World Map identifies Gilneas as
a gap in the atlas. The current Forever terrain supplies the city and peninsula
from the same outdoor world. The native chunk receipts identify 2,270 chunks
for Gilneas (17065) and 229 for Gilneas City (16757). Both crops lie within
continent assignment 46725. They open as previews from the continent without
creating a separate geographic frame or identifying player access.

[Seamless World Map 1.0.9](https://www.curseforge.com/wow/addons/seamless-world-map/files/10559458).

OpenMap's terrain inventory identifies the Razorfen Kraul and Onyxia's Lair
entrance minimaps. The outdoor object grids bind them to placements 270107
and 384954 and the existing Barrens and Dustwallow Marsh map frames. Razorfen
Kraul adds an adjacent interior group from the same exact-client WMO. The
receipt distinguishes the tile named by OpenMap from the two rendered tiles.
Onyxia's Lair retains all four reviewed tiles. Dun Algaz has separate terrain
crops on Wetlands (173 chunks) and Loch Modan (23 chunks). Its Loch Modan
tunnel uses placement 73025 and appears under Interior fragments. Thunder Ridge
uses 100 Durotar terrain chunks. Each source area and parent is verified using
the current Forever tables and world grid.
[OpenMap cave inventory](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/CaveMinimap.lua),
[Lore Forever: Dun Algaz](https://loreforeverwow.com/lore/subzone/dun-algaz),
[Lore Forever: Thunder Ridge](https://loreforeverwow.com/lore/subzone/thunder-ridge).

Wetlands also offers **The Drunken Dwarf** under **Terrain details**. Its
outdoor area 17738 occupies four native chunks and uses original minimap
tiles 204647 and 204687. The crop shows the tavern exterior and nearby
terrain. Feralas offers **Ruins of Isildien · Vault temple** under **Cave
and interior minimaps**. Placement 338524 binds the two original interior
tiles to area 2522. The published vault position falls within native
group 153. The tiles cover groups 151 and 153 and leave the intervening
exterior outside the preview.
[The Drunken Dwarf](https://foreverbase.org/en/db/zone/17738/),
[Shen'dralar Vault](https://www.wowhead.com/forever/object=676838/shendralar-vault).

The Badlands mountain crypt and the Felstone Field farmhouse use original
interior textures from placements 183551 and 127324. The pinned Palimpsest
floor positions improve the verified footprint coverage from 76.7% to
95.7% for the crypt and from 73.8% to 95.1% for the farmhouse. The
producer requires the pose comparison to pass before including either
preview. CloudeMap's published tile positions match placements 200881
and 146160 for Light's Hope Chapel and Ambermill Town Hall. The original
chapel tile covers 98.6% of the interior footprint. Ambermill's four
original tiles include room 752 and cover 97.1% of the interior footprint.
[Badlands crypt](https://www.wowhead.com/forever/item=215820/mummies-a-guide-to-the-unsavory-undead),
[Felstone Field farmhouse](https://www.wowhead.com/forever/item=228132/undead-potatoes),
[Ambermill and Light's Hope Chapel](https://www.zockify.com/forever/library-books/).

**Cave and interior minimaps** shows **Tower of Azora** in Elwynn Forest
and **Moonbrook house** in Westfall. CloudeMap's published tile positions
match native placements 71434 and 35496. The original Tower of Azora
tiles for groups 1451 and 1456 cover 99.2% of its interior footprint.
The original Moonbrook house tile for group 1888 covers 95.4%.
Both published book coordinates fall inside the corresponding native room.
[CloudeMap 0.23.1](https://www.curseforge.com/wow/addons/cloudemap/files/10520618),
[Tower of Azora and Moonbrook house](https://www.zockify.com/forever/library-books/).

The Barrens, Thousand Needles, Tanaris and Winterspring offer five more
**Cave and interior minimaps**. Kalimdor WDT 782779 identifies placements
252579 for the Sludge Fen oil platform, 274287 for Ratchet's engineering
building, 483488 for the Darkcloud Pinnacle hut, 386619 for the Lost
Rigger Cove pirate building and 474621 for Everlook's alchemy shop.
CloudeMap's published positions match the original tiles for each model.
The images cover 97.0%, 98.5%, 99.1%, 98.7% and 98.3% of the respective
interior footprints. Each book coordinate falls within a native room
on its published map.
[CloudeMap 0.23.1](https://www.curseforge.com/wow/addons/cloudemap/files/10520618),
[Forever book locations](https://www.zockify.com/forever/library-books/).

The same build exposes ten more named interiors on their parent world maps.
The outdoor model and its exact WMO name set identify each AreaTable entry.
For each placed model, the pinned OpenMap inventory also names native textures
in the same outdoor world and bounding box. The verified set includes the
Blackmaw Hold entrance in Azshara, Forlorn Pit in Riverglades and the main
Stormrage Barrow Dens cave in Moonglade. Stormrage Barrow Dens and the
Barrow Deeps raid are separate locations. Stonewrought Pass appears on
its AreaTable parent, Searing Gorge. The receipts retain omitted-group evidence
and the native world placement.
[OpenMap cave inventory](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/CaveMinimap.lua).

The same pinned inventory supplies the placement of the Jintha'Alor tunnel
in the Hinterlands, the southeast and northwest Mo'grosh Stronghold caves in
Loch Modan, and the Brambleblade Ravine cave in Mulgore. For the Stromgarde
Keep crypt in Arathi Highlands and Forlorn Pit in Riverglades, the producer
assembles the original tiles using their world positions and rotations and
checks the result against the placed model's room footprints.
Forlorn Pit also includes the entrance tile from the native model. Its original
image covers 98.9% of the visible model footprint across twelve interior groups.

The same process improves the existing previews for Shadow Grave, The Sepulcher,
The Undercroft, Crystalvein Mine, the Slag Pit, Garrison Armory, the Uldaman
approach, Brambleblade Ravine, Mazthoril, Mosh'Ogg Ogre Mound, Sorrow Hill,
Mo'grosh Stronghold and the main Stormrage Barrow Dens. Shared OpenMap overlays
can include several nearby models. Each preview uses the original numeric
texture IDs belonging to the exact model and checks their positions against
its room geometry.

The additional Sunnyglade, New Avalon, Thunder Axe Fortress and Silithus
interiors use the native named terrain underneath each model to establish
the surface zone. The Hive'Regal southwest tunnels cover 99.4% of the visible
interior footprint.
[Sunnyglade caves in Forever](https://www.wowhead.com/forever/quest=95417/the-purple-ones).

The same geometric checks extend positioned artwork to 74 other published
Forever interiors. The producer preserves the original review and texture
lists when Leatrix Maps establishes the location and OpenMap establishes the
tile positions. The main Stormrage Barrow Dens and the Dor'Danil Barrow Den
use an extra original room tile checked against the exact placed model.
The three additional views are the Farholde Keep crypt in Riverglades,
the Darkwhisper Gorge cave in Winterspring and the Lariss Pavilion approach
to Dire Maul in Feralas. Each is listed under its surface zone.
[Darkwhisper Gorge cave](https://zephras.com/forever/enUS/quest/8928/),
[Lariss Pavilion approach](https://wow-forever-guide.com/leveling/dungeons/dire-maul/).

Feralas also offers **Dire Maul · Courtyard and passages** under
**Terrain details**. Six original terrain tiles frame The Maul, Eldreth
Row and the approaches to the wings. All 31 texture-bearing interior groups
of exterior placement 552535 use original textures from Forever
1.60.1.71619. Palimpsest's two published levels verify their positions with
96.2% footprint coverage and 99.6% texture precision. The separate Dire
Maul exterior and Lariss Pavilion previews remain available. World Map Pro's
1.60.1.71542 inventory identified the placement, which was checked against
the newer client before rendering.
[World Map Pro inventory](https://www.curseforge.com/wow/addons/world-map-pro/files/10641035),
[Dire Maul in Forever](https://wowforever.be/guides/dungeons/dire-maul-east/guide/),
[Palimpsest interiors pack](https://www.curseforge.com/wow/addons/palimpsest-realmapterrain-forever-interiors-pack/files/9945540).

Update an existing approach archive with the matching client and pinned
floor comparison pack:

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --dire-maul-passages <Palimpsest_RealMapTerrain_Forever_Interiors-0.8.1.zip>
```

The **Cave and interior minimaps** menu in Silithus includes **Hive'Zora ·
Southeastern tunnels** alongside both existing Hive'Zora previews. OpenMap
places the 12 original tiles for this entrance across nine interior groups
with 99.0% footprint coverage and 99.6% texture precision. Riverglades
includes **Bristle Hills · Snargl's cave** in the same menu. World Map Pro
identified the placement, and the published Horde objective lies inside
the original room footprint. Its source tile covers 96.4% of that footprint.
Both views use original textures from Forever 1.60.1.71619.
[Glyph Chasing](https://zephras.com/forever/enUS/quest/8309/),
[World Map Pro inventory](https://www.curseforge.com/wow/addons/world-map-pro/files/10641035),
[Snargl's Snout in Riverglades](https://questing.wiki/wow-forever/zones/16591/).

The same menu opens **Sootfur's den** in Riverglades and **Dae'gun ·
Bunker** in Mount Hyjal. The Sootfur position in QuestieDB's published
Forever observations lies inside the native den footprint. The recorded
Blademaster's Bonfires walkthrough identifies the bunker at the reviewed
position. Their original room tiles cover 95.7% and 96.8% of the respective
footprints. The bunker preview shows the original room tile at the placed
model's heading.
[QuestieDB Forever observations](https://github.com/Questie/QuestieDB/blob/v1.1.19/src/corrections/Forever/traces/foreverNpcTraces.lua),
[Sootfur](https://www.wowhead.com/forever/npc=258522/sootfur),
[Blademaster's Bonfires recording](https://www.youtube.com/watch?v=uaU_Ex5Wx3I).

The same menu opens **Executor Asharell's cave** in Burning Steppes,
**Saegrund waterfall cave** in Wetlands, **Gordunni Outpost · Ohk'zi's
cave** in Feralas and **Forlorn Ridge · Kajind's cave** in Azshara.
QuestieDB observations identify the specific rooms inside the native
placements. The original Forever 1.60.1.71619 tiles cover 98.1%, 96.4%,
97.2% and 95.7% of the respective reviewed footprints. The Wetlands,
Feralas and Azshara previews retain their model-local axes for their
tilted placements.
[Executor Asharell](https://www.wowhead.com/forever/npc=270451/executor-asharell),
[Hervdana Saegrund](https://www.wowhead.com/forever/de/npc=258203/hervdana-saegrund),
[WANTED: Ohk'zi](https://zephras.com/forever/enUS/quest/92858/),
[Kajind](https://www.wowhead.com/forever/npc=221400/kajind).

Riverglades also opens **Twilight's Shroud · Eastern burrow** and
**Rog'mar · Neza's burrow** from that menu. QuestieDB's observed Twilight
Champion and Neza Bloodsnout positions fall inside the exact-build
burrow groups. The original Forever 1.60.1.71619 tiles cover 95.7% and
96.2% of their respective reviewed footprints. The existing Forlorn Pit
and Rog'mar inn previews cover separate placements.
[Twilight Champion](https://wowhelm.com/forever/npc/256799/twilight-champion),
[Neza Bloodsnout](https://azeroth.wiki/forever/creatures/neza-bloodsnout).

Update an existing approach archive with the matching client and pinned
OpenMap tile positions:

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --reviewed-quest-caves <CaveMinimap.lua>
```

**Terrain details** shows the original Forever 1.60.1.71619 terrain at
**Stonewrought Dam** in Loch Modan and **Morgan's Vigil** in Burning
Steppes, covering all 77 and 52 tagged terrain chunks respectively.
**Shadowfang Keep · Exterior** opens from Silverpine Forest and covers
all 59 tagged terrain chunks around the keep and its gate.
**Thandol Span** opens from both Arathi Highlands and Wetlands with the
same crop across both banks and independent receipts for the 23 and 30
tagged chunks. **Thoradin's Wall** opens from Hillsbrad Foothills and
Arathi Highlands with each zone's own crop and covers the 59 and 61
tagged chunks respectively.
[Stonewrought Dam quest](https://zephras.com/forever/enUS/quest/79974/),
[Shadowfang Keep in Silverpine Forest](https://azeroth.wiki/forever/map/silverpine-forest/shadowfang-keep),
[The Thandol Span](https://wowforever.gg/en/atlas/knowledge/quests/the-thandol-span-q633/),
[Thoradin's Wall quest](https://www.wowbuddyguides.com/forever/guides/cozy-sleeping-bag),
[Morgan's Vigil](https://www.warcraftforever.wiki/wiki/Morgan%27s_Vigil).

**Wetlands → Terrain details** includes 17 outdoor previews from the same
Forever build. Each crop contains every terrain chunk tagged to its named
area within Wetlands assignment 46747. Menethil Harbor, Dun Modr,
Whelgar's Excavation Site, Dragonmaw Retreat and The Lost Fleet are among
the additions. Whelgar's Excavation Site, Raptor Ridge and Thelgen Rock
label their new views **Surface** to distinguish them from the cave maps.
The outdoor Excavation Site and the separate dungeon use their own artwork.
The Forever data in Yatlas 2.1.0 independently matches the Wetlands
assignment and places its Dun Modr and Menethil Harbor references inside
their respective crops.
[Yatlas 2.1.0](https://www.curseforge.com/wow/addons/yatlas/files/10384468),
[Wetlands area inventory](https://wowfdb.com/zones/wetlands/),
[Outdoor excavation and nearby areas](https://forever-codex.com/map/wetlands/).

**Hillsbrad Foothills → Terrain details** includes 12 outdoor previews,
including Southshore, Tarren Mill, Durnholde Keep and Purgation Isle.
A scan of all 736 indexed terrain tiles in the Forever Eastern Kingdoms
WDT verified the 2,055 tagged chunks in the new views. The Eastern Strand
image includes all 476 tagged chunks, including the 115 coastal chunks
south of the published Hillsbrad viewport. The producer verifies that
count for this display-only crop. The ordinary Hillsbrad map keeps its
published frame and coordinates. Azurelode Mine, Dun Garok and Darrow Hill
label their new views **Surface** to distinguish them from interior artwork.
[Hillsbrad exploration areas](https://raiddex.com/en/wow-forever/zones/hillsbrad-foothills),
[Eastern Strand quest area](https://wowforeverinfo.com/guides/hillsbrad-foothills-alliance-28-35/).

**Dun Morogh** and **Loch Modan** offer 31 outdoor previews under **Terrain
details** for Forever 1.60.1.71619. The producer uses the matching
Eastern Kingdoms WDT and separate zone assignments. A scan of all 736
indexed terrain tiles verified the complete tagged extent of every
included area. The Dun Morogh sides of North and South Gate Pass use
their own area IDs and terrain. Loch Modan already has separate views
for its sides of the passes. The Gnomeregan exterior and the surfaces
of places with interior artwork carry a **Surface** label.
[Dun Morogh area inventory](https://wowfdb.com/zones/dun-morogh/),
[Loch Modan area inventory](https://wowfdb.com/zones/loch-modan/).

**Elwynn Forest** and **Westfall** offer 37 outdoor previews under **Terrain
details** for Forever 1.60.1.71619. Separate zone assignments place Goldshire,
Northshire Valley, Moonbrook, Sentinel Hill and the other areas on their
parent maps. A scan of all 736 indexed terrain tiles verified the tagged
extent of each new frame. The Longshore crop covers all 1,859 tagged chunks,
including 249 beyond the published Westfall viewport. The native Westfall
map and its geographic bounds are retained.
[Elwynn Forest area inventory](https://wowfdb.com/zones/elwynn-forest/),
[Westfall area inventory](https://wowfdb.com/zones/westfall/).

The same menu opens eight coastal areas whose tagged terrain extends beyond
the zone illustrations. **Stormwind Harbor** covers all 989 tagged chunks,
including 384 beyond the Stormwind viewport. **Baradin Bay**, **Echo Isles**,
**Bladefist Bay**, **The Zoram Strand**, **Jagged Reef**, **The Ruined Reaches**
and **Land's End Beach** use their own exact Forever zone assignments. Each
receipt verifies how many tagged chunks lie beyond its parent viewport.
[Blizzard's Forever recap](https://worldofwarcraft.blizzard.com/en-gb/news/24304071/world-of-warcraft-forever-found-photos-panel-recap),
[Azshara area inventory](https://wowfdb.com/zones/azshara/).

**Zephras Isle** and **Riverglades** offer 37 outdoor previews under **Terrain
details** for Forever 1.60.1.71619. The 22 Zephras Isle frames cover all 3,971
tagged chunks in the selected areas on physical map 2991. The 15 Riverglades
frames cover all 3,216 tagged chunks in the selected areas on Eastern
Kingdoms map 0. Valanaar Skydocks and Eastwind Shore use their own parent
assignments. The Krol'dok Stronghold exterior is labelled **Surface** and
the dungeon retains its separate interior maps.
[Zephras Isle area inventory](https://wowfdb.com/zones/zephras-isle/),
[Riverglades area inventory](https://wowfdb.com/zones/riverglades/).

**Tirisfal Glades** and **Silverpine Forest** offer 45 additional outdoor
previews under **Terrain details**. The first 25 cover all 3,531 recorded terrain
chunks in their selected areas. The 20 Silverpine views cover all 2,129 chunks,
including one chunk of the Greymane Wall beyond the Silverpine viewport.
Whispering Forest and the Ruins of Lordaeron use the Forever Eastern Kingdoms
assignment.
[Tirisfal Glades area inventory](https://wowfdb.com/zones/tirisfal-glades/),
[Silverpine Forest area inventory](https://wowfdb.com/zones/silverpine-forest/).

Update an existing approach archive with the matching client and exact
tables:

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --landmark-terrain
```

**Dun Morogh → Cave and interior minimaps → Anvilmar** shows the five original
room tiles of placement 158740 in the Coldridge Valley terrain. The native
name set identifies Anvilmar. The placement agrees with the published location
and the model 752 entry for world 0 in MapUtils 1.10.100. The entry and the native
placement agree to within 0.1 yard. The verified one-block registration for the
two side rooms reveals
all five room groups and covers 96.4% of the reviewed model silhouette.
Update this preview with the same producer and `--settlement-interior 158740`.
[Anvilmar location](https://azeroth.wiki/forever/map/dun-morogh/anvilmar),
[MapUtils Forever](https://www.curseforge.com/wow/addons/maputils/files/all).

**Tirisfal Glades → Cave and interior minimaps** also opens the lower and
upper rooms of Bandarion Keep. Fifteen original room tiles are split into
two views so the upper hall leaves the lower rooms visible in their own
view. The audited room silhouettes are 93.6% and 97.3% covered. The model
anchor falls inside the exact-build Bandarion Keep terrain area, and the
placement agrees with MapUtils 1.10.100 to within 0.1 yard. Run the same
producer with `--settlement-interior 65678505` to update both views.
[Bandarion Keep location](https://wowfdb.com/zones/tirisfal-glades/),
[Upper floor quest location](https://www.wowhead.com/forever/quest=91282/a-second-home).

Ashenvale (1440) and Durotar (1411) offer 38 and 19 additional **Map version
→ Terrain details** previews from Forever 1.60.1.71619. The crops include
all 6,283 and 2,045 tagged chunks for the added areas, respectively. Previews
that share a name with an existing interior use a surface label. Tiragarde
Keep keeps both original interior illustrations. The existing Talondeep Path interior, Zoram Strand,
Bladefist Bay and Echo Isles artwork stays available through the same map
versions. Reproduce the terrain with the same `--landmark-terrain` command.
[Ashenvale areas](https://wowfdb.com/zones/ashenvale/),
[Durotar areas](https://wowfdb.com/zones/durotar/).


**Darkwhisper Gorge · Tunnel overview** opens from Winterspring under
**Terrain details**. The frame covers all 1,169 identified native Darkwhisper
Gorge terrain chunks and shows eight separately placed tunnels plus the
volcanic den. The original Forever 1.60.1.71619 room textures are positioned
over the original surface tiles. The pinned Palimpsest layouts are used as
independent position checks. Each of the nine placed interiors covers
94.6% to 97.0% of its reviewed footprint. The den is also available on its
own in the cave preview menu. The composite opens as a display-only preview.
[Forever Darkwhisper Gorge and Hyjal](https://conquestcapped.com/guides/wow-forever/how-to-get-to-mount-hyjal/),
[Palimpsest interiors pack](https://www.curseforge.com/wow/addons/palimpsest-realmapterrain-forever-interiors-pack/files/9945540).

Update an existing approach archive with the pinned pack and matching
installed client:

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --darkwhisper-tunnels <Palimpsest_RealMapTerrain_Forever_Interiors-0.8.1.zip>
```

Original room tiles also improve 19 existing interior views. Stonewrought
Pass, both Dun Morogh gate passages and the northern Stormrage Barrow Dens
passage now meet the complete interior threshold. Boulder Lode Mine, Serpent's
Coil, Splintertree Post, Forlorn Pit and the Hive'Regal southwest tunnels open
under **Cave and interior minimaps**. Their existing images cover 98.8–99.4%
of the visible interior footprint. The producer checks the exact render flags
in MOPY and MPY2, requires at least 96% coverage in every visible group, and
retains the comparison against the full geometry in each receipt. Fungal Rock
uses the reviewed native correction for tile 215101 to remove its baked opaque
block.

Scalding Ridge in Thousand Needles and Farholde Keep in Riverglades offer
terrain previews that cover all 410 and 133 verified area chunks,
respectively. Scalding Ridge also offers a separate interior preview under
Thousand Needles. Its placed model and the named terrain underneath
identify the cave. [Scalding Ridge](https://forever-codex.com/map/thousand-needles/),
[Farholde Keep](https://www.wowhead.com/forever/quest=95613/keeping-the-light-on).

The Farholde Keep oratory and library preview uses the placed model 20805
(placement 67711142) in Forever 1.60.1.71619. It now fills gaps between the
existing room tiles with the original opaque floor materials from the 11
verified model groups. The restoration adds 142 native raster pixels and
increases coverage of the reviewed footprint from 94.8% to 96.2%. The
preview remains an interior fragment under Riverglades. The chart receipt
records the original material hashes and both footprint counts.
[Farholde Keep](https://azeroth.wiki/forever/quests/news-to-farholde).

To refresh only this entry in an existing approach archive, save the
19 exact-build textures from `scripts/ForeverFarholdeMaterials.json` as
`<fileDataId>.bin` in the material directory. Use the installed matching
Forever archive for the verified model and tile sources.

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --farholde-materials <material-directory>
```



Eleven additional previews use the outdoor model placements reported by
the same OpenMap source and verified in 1.60.1.71619. Azurelode Mine,
Slaughter Hollow, Eastwall Gate and Scarlet Base Camp use the area ID of
the native terrain chunk at the WMO anchor. The ADT and chunk remain in the
receipt because these WMO name sets lack their own area IDs. North Gate
Pass and South Gate Pass use the distinct Dun Morogh placements and area
IDs 807 and 805. Loch Modan has separate passes with IDs 838 and 839. The
Stormrage Barrow Dens northern and southern passages have separate
placements, alongside the main cave image. The Scholomance entrance
preview preserves the one verified outdoor staircase at Caer Darrow.
The Scholomance staircase remains an Interior fragment. The exact client
supplies every displayed texture.
[OpenMap cave inventory](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/CaveMinimap.lua),
[Azurelode Mine](https://www.warcraftforever.wiki/wiki/Azurelode_Mine).

Ironforge and Undercity also offer city interior previews from their own maps
(1455 and 1458). CloudeMap identifies 108 and 217 original minimap textures,
respectively. The Forever 1.60.1.71619 producer matches the complete lists to
interior groups of the placed city models and verifies their native city area
IDs. The rendered images cover 98.5% and 98.1% of the reviewed group footprints
after omitting misaligned tiles. The Ironforge preview restores part of
room 83304 by aligning native tile 8113410 one pixel north in the model's
tile grid. The receipt retains its offset and the clip to the verified
footprint. Both open under **Interior fragments** with the city map active.
[CloudeMap 0.23.1](https://www.curseforge.com/wow/addons/cloudemap/files/10520618).

Ironforge (1455) also offers **Map version → Interior fragments → Old
Ironforge**. The descent and lava chamber by the Hall of Thanes entrance
use groups 83346, 83347 and 83348 from the same Ironforge placement 7706.
The Forever 1.60.1.71619 textures match CloudeMap's published city tile
inventory. The separate overview uses the placement's orientation and
covers 98.7% of the reviewed group silhouettes. It preserves the city
breadcrumb and has no position transform.
[Hall of Thanes entrance guide](https://www.warcrafttavern.com/forever/news/how-to-find-the-hall-of-thanes-dungeon-quests/).

**Cave and interior minimaps** opens **Champion's Hall** from Stormwind City
and **Hall of Legends** from Orgrimmar in Forever. The city placements identify named
groups in the current client. Champion's Hall uses group 84853. Hall of
Legends uses all three named groups, 85060 through 85062. CloudeMap's
published tile positions cover 98.3% and 99.6% of the respective rendered
footprints. Both previews keep the city's
orientation and have no player-position transform.
[CloudeMap 0.23.1](https://www.curseforge.com/wow/addons/cloudemap/files/10520618),
[Forever PvP vendor rooms](https://www.warcrafttavern.com/forever/guides/pvp-vendors/).

The Deeprun Tram opens through **Cave and interior minimaps** from Ironforge
and Stormwind City. Its separate physical world (369, area 2257) has no
Forever world-map frame. High Fidelity World Map identifies the zone. The
Forever 1.60.1.71619 producer verifies the global WMO placement in the
original world definition and uses its native minimap tiles. The preview
shows both stations and the tunnel, covering 99.7% of the reviewed model
footprint. It keeps the selected city active and supplies no map transform.
[High Fidelity World Map 1.4.15](https://www.curseforge.com/wow/addons/hfwm/files/9958461),
[Deeprun Tram in Forever](https://www.warcrafttavern.com/forever/guides/how-to-get-to-ironforge-from-stormwind/).

Teldrassil (1438) and Darkshore (1439) offer 13 and 16 original terrain
previews under **Map version → Terrain details**. They include the complete
1,544 and 4,861 tagged chunks for the added areas. The crop for Rut'theran
Village includes four chunks outside the published Teldrassil frame. Mist's
Edge includes 29 beyond the Darkshore frame. Reproduce the terrain with
the same `--landmark-terrain` command.
[Teldrassil areas](https://forever-codex.com/map/teldrassil/),
[Darkshore areas](https://forever-codex.com/map/darkshore/).

Darkshore also opens seven separate interiors in the Moonkin Caves.
Each published Cavegrinder entrance matches its original placement and
portal to within 0.1 yard in Forever 1.60.1.71619. The live zone guide names
the caves east of Auberdine. The original southern Blackwood Den remains
independently available. Reproduce the interior images with
`--cavegrinder-rooms` and the same pinned release.
[Moonkin Caves and Blackwood Den](https://visit-azeroth.com/en/atlas/kalimdor/darkshore/),
[Cavegrinder 0.9.5 Forever](https://www.curseforge.com/wow/addons/cavegrinder/files/10589287).

The Barrens (1413) and Stranglethorn Vale (1434) offer 32 terrain previews
each. Southfury River includes all 12 tagged chunks beyond the Barrens
map frame. The terrain previews use Forever 1.60.1.71619 and can be
reproduced with `--landmark-terrain`. Six coastal areas keep their authored
overview art. Their original terrain minimap tiles contain opaque dark
sections across the named areas. The original Vile Reef map overlay (5248)
shows the reef on the overview and uses a different scale and presentation
from the terrain previews.
[The Barrens areas](https://wowfdb.com/zones/the-barrens/map/),
[Stranglethorn Vale areas](https://forever-codex.com/map/stranglethorn-vale/).

Mor'shan Base Camp in the Barrens and Silverwing Grove in Ashenvale (1440)
open the two outdoor entrance interiors for Warsong Gulch. The producer
validates each Forever placement, terrain area, room artwork and proximity
to a published point on the correct exterior map. The original room
textures cover 95.2% and 90.2% of their rendered footprints respectively.
Reproduce these two previews with `--warsong-entrances`.
[Warsong Gulch faction entrances](https://www.icy-veins.com/wow-forever/warsong-gulch-pvp-reputations),
[Mor'shan Rampart](https://visit-azeroth.com/en/atlas/kalimdor/the-barrens/mor-shan-rampart/).

Eastern Plaguelands (1423), Feralas (1444) and Azshara (1447) add 23, 24
and 23 local terrain previews under **Map version → Terrain details**.
The Forever 1.60.1.71619 terrain archive retains the exact parent assignment
and original client tile hashes for each preview. Use `--regional-terrain`
to generate `regional-terrain.zip`. The current Bay of Storms minimap obscures
part of the playable water. New Avalon needs separate confirmation of an
applicable live phase. Both retain their zone overview.
[Eastern Plaguelands](https://wowfdb.com/zones/eastern-plaguelands/map/),
[Feralas](https://wowfdb.com/zones/feralas/map/),
[Azshara](https://wowfdb.com/zones/azshara/map/).

Mulgore (1412), The Hinterlands (1425) and Dustwallow Marsh (1445)
add 21, 20 and 21 original terrain previews to the same regional archive.
They cover 9,968 tagged Forever terrain chunks. The Alcaz Island preview
shows the surface settlement and preserves the original water colors.
Its separate dungeon artwork remains under the instance map.
[Mulgore](https://wowfdb.com/zones/mulgore/map/),
[The Hinterlands](https://wowfdb.com/zones/the-hinterlands/map/),
[Dustwallow Marsh](https://wowfdb.com/zones/dustwallow-marsh/map/).

The Vile Reef · Tablet ruins uses original tile 204419 from the Forever
Stranglethorn Vale map. The two published tablet positions sit inside the
same named terrain near the original placed ruin models. A display-only
gamma adjustment reveals the existing walls within this crop. The source
minimap leaves the deeper parts of the reef dark.
[Tablet positions](https://wowforever.gg/en/atlas/knowledge/quests/the-vile-reef-q629/).

A recent Forever report shows the New Avalon gate closed. The zone overview
keeps its original artwork.
[New Avalon, December 27](https://wow.misttrek.com/forever/stories/the-road-to-new-avalon).

Stonetalon Mountains (1442), Desolace (1443), Tanaris (1446) and
Silithus (1451) add 15, 17, 18 and 17 regional terrain previews. The
Talondeep Path surface remains on Stonetalon Mountains and the tunnel
continues to open from both sides. The Crystal Vale surface uses physical
world 1 and the existing encounter image uses its own world 2804. Zul'Farrak
and the three Silithid hives keep their separate interior artwork. The
Tanaris shore previews preserve the coastline and the original deep water.
[Stonetalon Mountains](https://wowfdb.com/zones/stonetalon-mountains/map/),
[Desolace](https://wowfdb.com/zones/desolace/map/),
[Tanaris](https://wowfdb.com/zones/tanaris/map/),
[Silithus](https://wowfdb.com/zones/silithus/map/).

Thousand Needles (1441), Felwood (1448), Un'Goro Crater (1449) and
Winterspring (1452) add 15, 15, 9 and 14 original terrain previews.
Twelve further previews keep the full named terrain footprints that cross
their authored map frames. These show terrain landmarks such as Three
Corners, Stonetalon Peak and the outdoor Shaper's Terrace. The source
receipts retain the exact number of tagged chunks beyond the viewport.
Four Darnassus district previews show the terrain around their existing
building interiors. The Shaper's Terrace instance retains its own maps.
[Thousand Needles](https://wowfdb.com/zones/thousand-needles/map/),
[Felwood](https://wowfdb.com/zones/felwood/map/),
[Un'Goro Crater](https://wowfdb.com/zones/un-goro-crater/map/),
[Winterspring](https://wowfdb.com/zones/winterspring/map/),
[Shaper's Terrace entrance](https://bytetavern.com/wow-forever-shapers-terrace-guide/).

Alterac Mountains (1416), Arathi Highlands (1417), Badlands (1418) and
Western Plaguelands (1422) add 18, 16, 14 and 15 original terrain previews.
The Drowned Reef brightens the original shadow tones across the reef so the
wrecks are visible. Both published ship locations match the same named
Forever terrain. The surrounding deeper water keeps the detail available
in its original texture. Caer Darrow and the Scholomance dungeon keep their
own artwork.
[Alterac Mountains](https://wowfdb.com/zones/alterac-mountains/map/),
[Arathi Highlands](https://wowfdb.com/zones/arathi-highlands/map/),
[Badlands](https://wowfdb.com/zones/badlands/map/),
[Western Plaguelands](https://wowfdb.com/zones/western-plaguelands/map/),
[The Drowned Reef](https://visit-azeroth.com/en/atlas/eastern-kingdoms/arathi-highlands/the-drowned-reef/).

The regional terrain archive adds a further 103 map details across the
Eastern Kingdoms and Kalimdor. The display includes the Valley of Heroes
in Stormwind, all six named Shen'dralas areas and nine Mount Hyjal areas.
Render's Camp and Terror Wing Path retain their original aspect ratios.
Their native chunk centres sit inside the respective geographic maps, with
source pixels from the shared edge chunks. Six shore and reef views retain
the visible land, wrecks and shallow features from the original terrain
textures. The deep water remains dark where the source has no usable detail.
[Stormwind City](https://wowfdb.com/zones/stormwind-city/map/),
[Shen'dralas](https://wowfdb.com/zones/shen-dralas/map/),
[Mount Hyjal](https://wowfdb.com/zones/mount-hyjal/map/),
[Redridge Mountains](https://wowfdb.com/zones/redridge-mountains/map/),
[Burning Steppes](https://wowfdb.com/zones/burning-steppes/map/).

The Leatrix Maps cave inventory adds fourteen previews, including four on
Zephras Isle. The producer compares each published world, model origin and
room list with the Forever 1.60.1.71619 outdoor placement, its native
minimap textures and the area ID of the terrain chunk at the model origin.
Silithus retains separate views for three different Hive'Ashi placements,
plus Hive'Regal and Hive'Zora. The Ruins of Kel'Theril view retains its
interior fragment label. The previews preserve
the selected outdoor map and use only textures from the installed client.
[Leatrix Maps 1.60.48](https://www.curseforge.com/wow/addons/leatrix-maps/files/10657441).

Eleven more previews show outdoor caves and tunnels, including Deadwood Den,
the Krol'dok Stronghold entrance and the separate Hammerfall and Refuge
Pointe tunnels. Ravenholdt Manor's tunnel uses its native WMO name set
because the model anchor lies in a Hillsbrad Foothills terrain chunk.
Gol'Bolar Quarry Mine has a native minimap alongside the quarry illustration.
The Shaper's Terrace outdoor cave belongs to Un'Goro Crater. Its preview and
the dungeon's Prismatic Talus image retain their individual world identities.
The Demon Fall Ridge cave opens from the Ashenvale map.

Itharius's Cave (Swamp of Sorrows) and the cave at Gloomrise (Mulgore)
appear under **Map version** on their respective Forever maps. Leatrix
room lists 10 and 11 identify the individual native tiles. Each preview
retains its own area, outdoor placement and original orientation.
[Itharius's Cave](https://warcraft.wiki.gg/wiki/Itharius%27s_Cave),
[Gloomrise](https://wowfwiki.com/wiki/The_Broodmother).
[Deadwood Den](https://www.curseforge.com/wow/addons/polestar-guides/files/10509077),
[Krol'dok Stronghold entrance](https://wowfwiki.com/wiki/Krol%27dok_Stronghold).

Hearthglen mine (Western Plaguelands) and Whelgar's Excavation Site cave
(Wetlands) use the Forever 1.60.1.71619 outdoor placements 153834 and
68442679. OpenMap locates their native model textures. The client WMO
name sets bind the previews to areas 190 and 118, respectively. The
Wetlands preview opens from the outdoor zone through **Map version**.
[OpenMap cave data](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/CaveMinimap.lua),
[Whelgar's excavation site](https://www.wowhead.com/forever/quest=95810/lost-relic-carry).

Barkskin Burrow and Hermit's Abode open from Mount Hyjal's **Map version**
menu. Both use the Forever 1.60.1.71619 outdoor area 616. The root WMO name
sets distinguish the two placements (65876790 and 68204033). OpenMap's
location records match seven native texture tiles for each interior.
[Barkskin Burrow](https://www.icy-veins.com/wow-forever/barkskin-burrow-reputation-guide),
[Hermit's Abode](https://zephras.com/forever/enUS/npc/256222/).

Five other Forever cave previews open from **Map version**: Render's Valley
in Redridge Mountains, Amberstill Ranch and Chill Breeze Valley in Dun
Morogh, Lake Al'Ameth in Teldrassil, and Winterfall Village in Winterspring.
Each Leatrix Maps room list matches an original minimap tile and its outdoor
placement in Forever 1.60.1.71619. Chill Breeze Valley uses the cave beside
Old Icebeard's observed location.
[Render's Valley cave](https://bindonforever.com/zones/redridge-mountains),
[Old Icebeard](https://bindonforever.com/npc/1271),
[Vagash](https://guide.wow4ever.se/en/npc/1388).

Thorn Hill in The Barrens and five caves at Owl Wing Thicket in Winterspring
also open through **Map version**. Leatrix Maps identifies the individual
Forever 1.60.1.71619 placements and texture inventories. Thorn Hill uses
seven native tiles. Each Owl Wing Thicket cave uses the native single-room
texture at its own position and orientation.
[Thorn Hill cave](https://forever.watefu.com/en/us/quest/97003),
[Owl Wing Thicket caves](https://urgametips.com/wow-forever/quest-guides/wild-guardians-moontouched-owlbeasts/).

Bolder'ok, Bael Modan and Brackenwall Village have their own Forever
cave previews. Each preview matches a Leatrix Maps cave placement to a
single native interior tile and keeps the original build and placement
in its receipt. Bolder'ok and Brackenwall Village reuse the same native
model at separate placements.
[Leatrix Maps for Forever](https://www.curseforge.com/wow/addons/leatrix-maps/files/10657441).

The same Leatrix Maps inventory identifies eleven further native
placements in Chill Breeze Valley, Grizzlepaw Ridge, Iceflow Lake,
Shimmer Ridge, the Cauldron, Bristle Hills, Galardell Valley, outside
Zul'Farrak and at Hive'Regal. The three Bristle Hills caves are separate
placements. Each uses its exact Forever 1.60.1.71619 interior tile.

Zephras Isle shows the exact native names Shriekling Den, Nightclaw Cavern
and Bandit Hideout on the placements identified by Leatrix Maps. Thendal
Cave and Farholde Iron Mine add new interior views under Zephras Isle and
Riverglades respectively. The artwork comes from the same Forever build.
The receipts bind the caves to their native area records and the mine to
the name set of its placed world model.
[Zephras Isle walkthrough](https://www.warcrafttavern.com/forever/guides/zephras-isle-walkthrough/),
[Farholde Miner observations](https://zephras.com/forever/enUS/npc/275980/).

Zephras Isle also shows the Shrine of Akir interior. The exact Forever
terrain chunk beneath placement 65420576 identifies area 16629. Both
native interior groups have minimap tiles. The receipt retains the
placement, area chunk and their file hashes.
[Shrine of Akir quest location](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/confront-lorthuna/).

Loch Modan shows North Gate Pass and South Gate Pass from the Loch Modan
side (areas 838 and 839). The Dun Morogh-side tunnel previews retain their
separate identities. Duskwood shows terrain details for Beggar's Haunt,
Manor Mistmantle and Forlorn Rowe. All five views use the exact outdoor
WDT tiles and native area chunks. The Manor Mistmantle terrain detail is
bound to Duskwood's surface area 1098.
[Loch Modan areas](https://warcraftforever.games/maps/loch-modan),
[Duskwood areas](https://foreverchanges.pro/map/eastern-kingdoms/duskwood).

Stormwind City (1453) opens Stormwind Keep, Cathedral of Light, Dwarven
District and Mage Quarter. Orgrimmar (1454) opens Cleft of Shadow, The Drag
and Valley of Wisdom. In Forever
1.60.1.71619 their native map assignments bind the city placements 10047
and 165042 to their respective maps and original orientations. Only
WMOAreaTable groups with the same model, name set, city area and district
name supply each preview. The receipt records missing or rejected
groups within the preview. Each archive entry identifies its native
placement and the lowest matching group ID. Both city overviews and
the Deeprun Tram keep their existing map entries.
[Stormwind districts](https://theforeverguides.com/zones/stormwind/),
[Orgrimmar districts](https://allthings.how/ragefire-chasm-entrance-location-in-orgrimmar-world-of-warcraft/),
[Forever model areas](https://wago.tools/db2/WMOAreaTable?build=1.60.1.71619).

Darnassus (1457) opens five named interiors from placement 352798 and
model 1079. The original model groups distinguish Tradesmen's Terrace,
Craftsmen's Terrace, the Temple of the Moon, The Temple Gardens and
Cenarion Enclave. Warrior's Terrace uses its own 19 outdoor area chunks.
Thunder Bluff (1456) shows native terrain details for Elder Rise, Spirit
Rise and Hunter Rise. The previously available Pools of Vision minimap uses placement
179682 of model 789, name set 1 and area 2197 beneath Spirit Rise.
Both cities use native Kalimdor WDT 782779 from Forever 1.60.1.71619.
[Darnassus areas](https://forever.warcraftdb.com/data/zone/1457),
[Thunder Bluff areas](https://wowhandbook.com/zones/kalimdor/thunder-bluff/).

Stormwind Keep, Dwarven District, Cleft of Shadow, The Drag, Valley of Wisdom and the five
Darnassus interiors open under **Cave and interior minimaps**. Every reviewed
interior group has visible coverage, and the original tiles cover 98.4% to
99.8% of the respective rendered footprints. The receipt records coverage
of each section and its least-covered group separately from the original
geometry measurement. Existing artwork covers 99.4% of the five visible
groups in Valley of Wisdom. Cathedral of Light and Mage Quarter remain
under **Interior fragments**.
[CloudeMap 0.23.1](https://www.curseforge.com/wow/addons/cloudemap/files/10520618).

Eighteen Forever caves and tunnels use verified outdoor entrances from
Cavegrinder 0.9.5. Each published entrance is within 0.07 yard of the
matching interior-to-exterior portal in the 1.60.1.71619 model. The backdrop
uses original room tiles from the local Forever client. The archive retains
the older entrance evidence, native portal index, placement and source hashes.
The previews open from the existing zone's map version menu. Reproduce
these entries with `Prepare-ForeverCaveArtwork.py <library> <_forever_>
<exact-csv-directory> <approach-art.zip> --cavegrinder-rooms <Cavegrinder-0.9.5.zip>`.
[Cavegrinder 0.9.5 Forever](https://www.curseforge.com/wow/addons/cavegrinder/files/10589287).

Palimpsest RealMapTerrain Forever Interiors 0.8.1 publishes room positions for
the 1.60.1.70790 client. Four cave previews and eight approaches were first
aligned by matching the old published frames against the original
1.60.1.71619 model textures and room geometry. The archive uses current client
textures for all rendered pixels. Receipts retain both source builds, the
pinned metadata entry hashes, the room positions and the verified footprint
coverage. Each preview stays on its existing parent map.
[Palimpsest RealMapTerrain Forever Interiors 0.8.1](https://www.curseforge.com/wow/addons/palimpsest-realmapterrain-forever-interiors-pack/files/9945540).

Riverglades offers separate **Interior floor plans** for Farholde Keep's
chapel (67711075) and infirmary (67711047) and the mining trainer's
workshop in Powderfuse Port (69547476). Sister Rowland, Brother Lowley
and Melbin fall within the corresponding verified native rooms. Their
original client tiles cover 96.4%, 94.9% and 96.9% of the reviewed
footprints. The chapel's own placement distinguishes it from the
existing Farholde oratory and library view.
[Clerical Quarantine](https://questing.wiki/wow-forever/quests/96083/),
[Wound Dressings](https://zephras.com/forever/enUS/quest/96081/),
[Powderfuse Port mining trainer](https://www.magicgameworld.com/wow-forever-where-to-train-mining-before-an-iron-run-in-riverglades/).

The Farholde command rooms (70145046) open as separate lower and upper
halls. The upper room contains Ashe Amberhall and Demar Brant. Its tile
covers 96.4% of the reviewed footprint. The lower hall tile covers 95.1%.
The original tile for Overlord Kilgar's hall in Twilight's Shroud
(68528002) covers 96.6% of the reviewed footprint. These three views
retain their original floor geometry and exact Riverglades placements.
[Frazzlespark's Crate](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/frazzlesparks-crate/),
[Farholde command room and Kilgar's hall](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/overlord-kilgar-head-farholde-tabard/).

The Eastsea ship deck at Eastwind Shore uses original opaque materials
and surfaces from group 16995 in the anchored ship model (placement
66894552). The published positions of both captains fall on the
verified deck. This group has no original minimap tile. The deck view
keeps model orientation and supplies no player marker transform.
[Smuggler's Special](https://www.wowhead.com/forever/quest=95293/smugglers-special),
[Deck and captain locations](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/smugglers-special-and-bargain/).

Save the build-pinned deck textures from `scripts/ForeverEastwindDeckMaterials.json`
as `<fileDataId>.blp` and update an existing approach archive with the
Forever 1.60.1.71619 installation and tables.

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --riverglades-floor-materials <material-directory>
```

The Forever Krol'dok Stronghold dungeon offers **Stronghold overview · Open
interiors** and **Overlord Mugg's hall** under **Cave and interior minimaps**.
The overview places 14 original room groups from 11 buildings over their
roofs on the existing native terrain crop. Each tile covers 93.3% to 98.8%
of its native room footprint. Buildings without a verified floor retain
their exterior. The separate hall enlarges the tile at placement 74159444,
with 98.7% footprint coverage. Its name is corroborated by the published
dungeon map and encounter description. Both views apply to Forever build
1.60.1.71619, world 3039, floor 1, under Riverglades 2548.
[ForeverBase dungeon map](https://foreverbase.org/en/db/instance/kroldok-stronghold/),
[Warcraft Tavern encounter guide](https://www.warcrafttavern.com/forever/guides/kroldok-stronghold),
[MapUtils terrain layout](https://www.curseforge.com/wow/addons/maputils/files/10292604).

Use the pinned Krol'dok terrain inputs for the existing dungeon preview
and save the room inputs in `scripts/ForeverKroldokRoomSources.json` as
`<fileDataId>.bin`. The WDT comes from the terrain inputs. The build-pinned
object ADTs are available at `https://wago.tools/api/casc/<fileDataId>?version=1.60.1.71619`.
The original room models and textures come from the matching Forever client.
The map generator checks the room placement, native area, group bounds,
footprint coverage and output digests.

```text
python -B scripts/Prepare-ForeverKroldokRooms.py <exact-csv-directory> <kroldok-terrain-directory> <room-directory> <baseline-cave-art.zip> <output-cave-art.zip>
```

OpenMap tile positions improve eight existing Forever previews while
preserving each preview's original room set. Sunken Temple approach,
Dun Algaz tunnel, the Stormrage Barrow Dens southern passage, Eastwall
Gate tunnel, New Avalon interior, Starfall Village cave and Demon Fall
Ridge cave now open under **Cave and interior minimaps**. Scholomance's
entrance staircase stays under **Interior fragments** because the view
covers that staircase alone. The verified coverage ranges from 97.6% to
99.1% against the original 1.60.1.71619 footprints. The receipt retains
the previous coverage alongside the OpenMap tile inventory.
[OpenMap positions](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/CaveMinimap.lua).

Seven Forever settlement interiors use verified building positions from
CloudeMap and native terrain identities from build 1.60.1.71619. Riverglades
contains Elk's Horn Inn in Farholde Keep (16724), the Rog'mar inn (16743),
and the Powderfuse Port inn (16727). Duskwood contains Darkshire Town Hall
(42), Elwynn Forest contains the Goldshire blacksmith (87), and Durotar and
The Barrens contain the Razor Hill (362) and Ratchet (392) inns. The
published NPC coordinates fall inside the corresponding native room
bounds. The positioned artwork covers 97.2% to 99.2% of the reviewed
interior footprint and opens from each zone's existing details menu.
[CloudeMap 0.23.1](https://www.curseforge.com/wow/addons/cloudemap/files/10520618),
[Forever innkeepers](https://outof.games/realms/forever/npcs/innkeepers/),
[Riverglades NPC locations](https://azeroth.wiki/forever/map/riverglades),
[Clerk Daltry](https://wowfah.com/npc/clerk-daltry-267),
[Smith Argus](https://bindonforever.com/npc/514).

CloudeMap publishes separate tile positions for the upper rooms and
cellars of Lion's Pride Inn (Goldshire), Scarlet Raven Tavern (Darkshire)
and Lakeshire Inn. The six previews retain their native model, placement,
verified tile sets and section group IDs. The source matches at least 96.2%
of each section's native geometry. The two levels open independently under
the building's geographic zone so a cellar does not obscure the upper rooms.
[Goldshire inn quest](https://bindonforever.com/quest/69),
[Darkshire inn quest](https://bindonforever.com/quest/266),
[Lakeshire innkeeper](https://outof.games/realms/forever/npcs/innkeepers/).

The Talondeep Path (Ashenvale and Stonetalon Mountains), Terrorweb Tunnel
(Eastern Plaguelands), Spirit Den cave (Stranglethorn Vale), and Faldir's
Cove passage (Arathi Highlands) use exact native Forever floor tiles.
Smooth Map provided the placement references. The Talondeep Path's native
name set also identifies area 1277 in Stonetalon Mountains, so the same
verified preview opens under both geographic maps.
[Talondeep Path quest](https://www.wowhead.com/forever/quest=1056/journey-to-stonetalon-peak),
[Eastern Plaguelands landmark](https://wowfdb.com/zones/eastern-plaguelands/map/),
[Spirit Den observation](https://foreverdb.net/npc/1449-witch-doctor-unbagwa),
[Faldir's Cove approach](https://www.wowhead.com/forever/quest=79677).

Four more Forever interiors use native floor tiles and Smooth Map placements.
The Ruins of Zul'Mamwe cave (117280) contains the recorded Ana'thek location.
Boulderfist Outpost (194844) and the Gordunni cave at the Ruins of Isildien
(338567) use the same root model with independent placements in Arathi
Highlands and Feralas. Sunnyglade underground halls (66781436) shows the
larger cave beneath the quest area in Riverglades, alongside previews of the
other two models in the same area.

OpenMap's published tile positions align the seven tilted placements with
their respective footprints in a north-up preview. All seven now match
97.5% to 99.0% of their native model silhouettes. Both ogre caves recover
native room 1556 with 98.5% and 99.0% coverage in their respective positions.
The source compares each placed room against the original tile geometry.
[OpenMap positions](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/CaveMinimap.lua).
[Ana'thek occurrence](https://foreverdb.net/npc/1059-anathek-the-cruel),
[Boulderfist Outpost quest](https://urgametips.com/wow-forever/quest-guides/hammer-may-fall-boulderfist-ogres-enforcers-drum-fel/),
[Ruins of Isildien locations](https://forever-tavern.com/quests/world/2980-the-ogres-of-feralas/),
[Sunnyglade mine quest](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/sunnyglade-mine-clubtoe/).

Reproduce `vendor/maps/approach-art.zip` with the exact library, installation
and tables using `--approach-map <HiddenMaps_v1.2.2.zip> --frontier-map <SeamlessWorldMap-1.0.9.zip> --openmap-minimap <CaveMinimap.lua> --capital-map <CloudeMap-0.23.1.zip> --tram-map <HighFidelityWorldMap-v1.4.15-forever.zip> --leatrix-cave-map <Leatrix_Maps-1.60.48-forever.zip> --palimpsest-interiors <Palimpsest_RealMapTerrain_Forever_Interiors-0.8.1.zip>`.

Shen'dralas (2652) offers **Shen'dralas temple · Ground floor** and
**Shen'dralas temple · Upper floor** under **Map version → Interior floor
plans**. The cutaways render the original materials and surfaces of
group 28117 in the temple model placed on Forever build 1.60.1.71619.
MapUtils lists the temple's two native minimap tiles under model 5829.
The named pylon and the Mana Sieve fall on the verified lower and upper
surfaces respectively. The views have model orientation and no marker
transform. Update the existing approach archive with
`Prepare-ForeverCaveArtwork.py <library> <_forever_> <table-directory>
<approach-art.zip> --shendralas-temple-materials <floor-sources>`.
The source directory retains the pinned
`temple-floor-textures.json` inventory and the original BLP files.
[MapUtils 1.10.100 Forever](https://www.curseforge.com/wow/addons/maputils/files/10708285),
[Meeting the Magister](https://www.wowhead.com/forever/quest=93394/meeting-the-magister),
[Pylon and Mana Sieve locations](https://wow.gg/guides/wow-forever-spectral-magisters-commission).

On Zephras Isle (2521), **Map version → Interior floor plans** opens the
two levels of Falaath Village's northern inn and the main floor of its
riverside hall. Among the Faithful uses the inn's upper floor. Havoc in the
Highlands places Commander Cyclas inside the hall. The distinct placements
65475317 and 65638215 come from the same verified Forever 1.60.1.71619
object tile. The two models have no native minimap tiles. The floor plans
cut away the roofs and use original opaque materials on the model geometry.
The images preserve model orientation and provide no player marker
transform. The published quest coordinates identify the buildings. The
receipts retain each elevation range and original material hashes.
[Among the Faithful](https://utils.im/en/wowforever/quests/92528),
[northern inn upper floor](https://wowhandbook.com/news/among-the-faithful-quest-guide/),
[Havoc in the Highlands](https://www.playermanual.com/games/world-of-warcraft/forever/leveling-quests/havoc-in-the-highlands/).

To add or reproduce these three entries in an existing approach archive,
save the build-pinned materials from `scripts/ForeverFalaathFloorMaterials.json`
as `<fileDataId>.blp` and use the matching Forever installation for the
placement and model files.

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --falaath-materials <material-directory>
```

Zephras Isle also offers seven quest-building views from the original
Forever 1.60.1.71619 models and opaque textures. The West Pylon
Watchtower (placement 65794198) opens the ground floor, spiral stairs
and upper platform visited during A Last Request. The East Pylon
Watchtower (65794208) opens the separately verified ground floor used
in Tower Defense. They share the same model but have distinct local
placements and areas. The Gustberry Lowlands villa (65794201) opens
the main floor where Commander Belguilos waits. The client has no
minimap tiles for the two building models. Their cutaways keep model
orientation and open as **Interior floor plans** with Zephras Isle
still selected.
[A Last Request](https://www.wowhead.com/forever/quest=93927/a-last-request),
[West watchtower levels](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/a-last-request-watchtower/),
[Tower Defense](https://bindonforever.com/quest/93320),
[Breaking the Breaker](https://www.playermanual.com/games/world-of-warcraft/forever/leveling-quests/breaking-the-breaker/).

Valanaar's council tree (66141812) opens its lower rooms and the upper
chamber containing Valennia Stormfist. The native tiles for groups 82243
and 82244 cover 96.3% and 95.9% of their respective reviewed footprints.
The current Forever client supplies the tiles and placement. MapUtils
1.10.100 independently lists the same building position and heading.
[Return to Valanaar](https://bindonforever.com/quest/92880),
[MapUtils 1.10.100 Forever](https://www.curseforge.com/wow/addons/maputils/files/10708285).

Save the build-pinned materials from `scripts/ForeverZephrasWatchMaterials.json`
as `<fileDataId>.blp` and update an existing approach archive with the
matching Forever installation and tables.

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --zephras-watch-materials <material-directory>
```

Zephras Isle opens the Shen'dar Village quest hall (placement 65861728)
and the secluded house in Shen'dar Highlands (66629247) under **Interior
floor plans**. The first map includes the entrance, wings and quest room
shared by Constable Aonda and Sania Silverstream. The other shows the
floor and entrance where players find the Dead Cultist during The Turncoat.
The cutaways use the original opaque textures and surfaces of two and
three native model groups, respectively. Their receipts retain the matching
Forever 1.60.1.71619 ADTs, terrain areas, placement and material hashes.
The house receipt also records its two original minimap tile IDs. The
textures on the model geometry cover the entrances as well as the rooms.
[Infiltrating the Cult](https://playermanual.com/games/world-of-warcraft/forever/leveling-quests/infiltrating-the-cult/),
[The Turncoat](https://www.playermanual.com/games/world-of-warcraft/forever/leveling-quests/the-turncoat-secluded-house/).

Save the build-pinned materials from `scripts/ForeverShendarFloorMaterials.json`
as `<fileDataId>.blp` and update an existing approach archive with the
matching Forever installation and tables.

```text
python -B scripts/Prepare-ForeverCaveArtwork.py <library> <_forever_> <exact-csv-directory> <approach-art.zip> --shendar-materials <material-directory>
```

The Forever 1.60.1.71619 catalogue resolves all 57 native world-system
UI map IDs. The other three native entries (1463, 1464 and 2665) belong
to the flight map system.
[Forever map system enumeration](https://wowaddons.gg/forever-api/MapConstants).

The 1.60.1.71619 audit compared the 53 world catalogue images with the
native base and exploration layers. Nine have no authored exploration
layers. Leatrix Maps 1.60.48 independently lists 572 positioned overlays
on the 44 world maps and Alterac Valley. Their rectangles and ordered
tile IDs agree with the exact Forever tables. All 44 maps with
exploration rows resemble their native composites more closely than
their bare frames. The Stranglethorn Vale
overlay 5252 has a rectangle but no layer-zero tile record. The community
listfile names native tile 2213196 in the Stranglethorn namespace. The exact
Forever archive contains the tile, and its Zul'Gurub outline aligns with the
published rectangle. The similarly named StranglethornJungle texture belongs
to another frame. The producer pins the recovered tile's native digest and
the two reviewed Stranglethorn base images. The companion displays this layer
only on those bases and keeps the original map dimensions and references.
Run `python -B scripts/Prepare-ForeverExploration.py <library> <_forever_> <source-archive> <output>`
to reproduce `vendor/maps/exploration-art.zip`.
[Leatrix Maps 1.60.48 Forever](https://www.curseforge.com/wow/addons/leatrix-maps/files/10657441).

Alterac Valley uses the authored image for UI map 1459 and art 2186,
including all three native exploration overlays. The battleground receipt
retains source table and tile hashes. Warsong Gulch, Arathi Basin and
Darkspear Islands have no exploration rows in this build and use their
reviewed native minimap frames. Run
`python -B scripts/Prepare-ForeverBattlegroundMaps.py <library> <_forever_> <new-tile-archive> <source-archive> [output]`
to reproduce these images. The source archive contains the pinned Forever
CSV tables. The command keeps native tile payloads in the new archive.

The public Dragon Isles image matches overview 1978. The Map version menu
links it to minimap overview 2063, which has its own wider assignment on
physical map 2444. The link requires a unique same-named authored overview
on the same physical map, contained by the alternate assignment. Both use
Dragon Isles in the map bar and keep their original coordinates. Dragon Isles UI map 2252 has background atlas 5350.
The pinned texture tables identify Adventure Map framing and background tiles
for this identifier. The geographic coverage audit uses map artwork and
terrain sources. [Atlas members](https://wago.tools/db2/UiTextureAtlasMember?build=12.1.7.71586),
[atlas elements](https://wago.tools/db2/UiTextureAtlasElement?build=12.1.7.71586).

**Map version → House Finder** on Founder's Point and Razorwind Shores opens
the original House Finder maps, UI IDs 2401 and 2402. The Founder's Point
version shares the normal map's bounds on physical world 2735. The Razorwind
version uses a wider frame on world 2736. The maps preserve their own
assignments and exact IDs when opened from a sourced location. The standard
maps 2351 and 2352 render all 150 original tiles each from art 1903 and 1904
at 1920 × 1280. Reproduce the standard maps with
`Prepare-RetailFlightMaps.ps1 -Native -MapId 2351,2352` and the pinned
Retail 12.1.7.71586 source archive.
[Retail UI map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586),
[Founder's Point housing maps](https://www.wowhead.com/guide/player-housing/alliance-neighborhood-plots-biomes-maps-founders-point).

Tazavesh (2472), Vaults of Atal'Utek (2509), Val (2599) and Naigtal (2600) use
their full Retail 12.1.7.71586 source grids. The receipts identify all 186
original tiles and their positions. The standard Val picture includes the
client's place-name labels. The Val and Naigtal Adventure Maps retain their
separate artwork. Reproduce the standard pictures with
`Prepare-RetailFlightMaps.ps1 -Native -MapId 2472,2509,2599,2600` and the
pinned source archive.
[Retail UI artwork tiles](https://wago.tools/db2/UiMapArtTile?build=12.1.7.71586).

The Midnight exploration
layers for Isle of Quel'Danas match the complete public illustration at the
same landmarks. Verify identity and geometry before adopting any community image.
[Isle of Quel'Danas map](https://wow.zamimg.com/images/wow/maps/enus/original/16215-0.jpg),
[Dragon Isles map](https://wow.zamimg.com/images/wow/maps/enus/original/13642-0.jpg),
[Retail map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586).

The contributor suite decodes the indexed images with the application reader,
checks for blank frames and compares the missing IDs against the explicit list.
Check redistribution rights, public availability at the indexed revision, live
alignment and player positions separately before release.

**Map version → Interior maps** opens an illustrated Retail micro map from
its exact client-supplied parent. There are 256 such frames in this build.
The choice requires the original area art receipt. The preview stays on the
parent map and supplies no coordinate transform. Alternate zones keep their
own sets of interiors.

Two Nazjatar frames have empty UiMap titles. The exact Retail Nazjatar WDT
1574136 binds object tile 1573915 to placement 25430962 of model 2575951
and name set 1. Its WMOAreaTable groups resolve to AreaTable 10506
(Chitterspine Grotto), with art 1303 on map 1500. Object tile 1573990 binds
placement 25570929 of model 2622619 and name set 2 to AreaTable 10338
(Deepsea Slave Pen), with art 1317 on map 1524. The preview uses those
verified labels. Untitled map 1829 in Ardenweald retains its original map ID
as its label.
[Retail WMOAreaTable](https://wago.tools/db2/WMOAreaTable?build=12.1.7.71586),
[Chitterspine Grotto](https://warcraft.wiki.gg/wiki/Chitterspine_Grotto),
[Deepsea Slave Pen](https://warcraft.wiki.gg/wiki/Deepsea_Slave_Pen).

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

In both editions, players open the flight chart only from a flight point's
details. Choose “Show me where I can fly.” in Forever or “Show flight
connections.” in Retail. Flight charts never appear in the map version menu.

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

### Terrain in the standard zone map

The default Retail maps of Azshara (76 and 1317), Terokkar Forest (108)
and Kezan (194) blend the original outdoor pixels for the fourteen areas
whose authored discovery tiles are unavailable. Forever adds the reviewed
surface details to Mulgore, The Barrens, Arathi Highlands, Stranglethorn
Vale, Azshara, Zephras Isle and Riverglades, including the readable parts
of The Drowned Reef and The Vile Reef. The selected illustration remains
visible beneath the terrain.

`Prepare-WorldMapTerrainOverlays.py` uses the pinned terrain-detail receipts
for each edition, verifies their source-file hashes, and projects the original
pixels through the outdoor assignment into the authored canvas. Native area
chunks bound the transparent layer. The source receipt binds the placement
to the exact client build and hash of the underlying artwork. Use the script's
`retail` and `forever` subcommands with `--stage-packs` to produce the reviewed
archives. The map frame and point coordinates stay the same when terrain is
blended. Phased artwork, interior previews and independently fitted crops
have their own presentation.
