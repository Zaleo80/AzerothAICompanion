# Retail and Forever functional coverage

Offline comparison for Retail 12.1.7.71586 and the Forever 1.60.1 reference set.
These results describe the source checkout. They do not measure installed data,
player access, successful journeys or the quality of authenticated advice.

## Where coverage differs

Compare each workflow against its own eligible population. A journal entry,
a zone and a flight position measure different things. A single average
would hide incomplete routes behind a large encounter catalogue.

| Offline measure | Forever | Retail |
|---|---:|---:|
| Confirmed instance names with positions | 307/358 (85.8%) | 1,066/1,068 (99.8%) |
| Flight positions with a direct walk from 100 yards west | 49/67 (73.1%) | 330/819 (40.3%) |
| Same test including partial geometry | 64/67 (95.5%) | 611/819 (74.6%) |

The final terrain pass added 131,621 candidate cells and 219,480 links
across 69 of 70 worlds. All prior links, terrain flags, water masks,
elevations and source hashes survived the comparison across 7,825 tiles.
The additional cells include 7,349 with road paint and 12,508 with water.
Map 69 now supports a dry walk in both directions through (3285, 5264).
The [terrain inventory](retail-road-coverage.md) counts local links separately
from the following route tests.

| Connected geometry including partial paths | Forever | Retail |
|---|---:|---:|
| Zone objective at 100 yards | 39/50 (78.0%) | 187/235 (79.6%) |
| Zone objective at 200 yards | 43/50 (86.0%) | 148/235 (63.0%) |
| Flight position at 70 yards | 62/67 (92.5%) | 670/819 (81.8%) |
| Flight position at 200 yards | 65/67 (97.0%) | 472/819 (57.6%) |

The largest measured deficit in this comparison is walking to flight points.
A partial path cannot confirm arrival. Additional supported surface and height
evidence would help distinguish missed paths from genuine obstacles. Measured
Retail fishing coverage also depends on a nonempty publication. Optional
local imports are reported separately below.

## What a player can do

In both editions, a selected quest marker keeps its own location source.
For supplemental guidance the companion considers only the same character,
client build, map, quest and phase. It excludes expired, future and
conflicting edition evidence before picking the most recently researched
notes. Their citation appears before the generic quest page. Research time
does not establish the publication date of the underlying material.

| Workflow | Shared behaviour | Limits and remaining evidence |
|---|---|---|
| Collection and switching | One-way collection, saved baselines, visual changes and character profiles use separate product identities. | [Nine additional Retail sections](retail-collector-audit.md) cover modern progression. Check restricted values, resets and large histories in the client. |
| Planning and Chat | Both use the selected character, goals, evidence, budget and local lookup. Manual Chat stays independent of progression. | Verify actual research and citations in each edition with an authenticated worker. |
| World and instance maps | Browse floors, inspect sourced bosses and follow objectives. A unique Retail instance identity can now select a single floor when the UI map is missing. | Multiple Retail floors require an observed UI map. A selected floor alone never establishes player position. Forever room outlines require their own diagrams. |
| Travel | The solver uses local terrain and directed services. Selected Retail stops now retain their source pin IDs. If a parent transform is missing, a reversible terrain transform can recover a label on its own zone. | Geometry cannot establish phase, collision clearance or service access. Missing links remain gaps. |
| Flights | A learned Retail point without a community zone pin can now use a matching client chart in its original frame. Visible observations take precedence. | Public points do not grant access. Fares and restricted taxi connections still require their own evidence. |
| Landmarks | Additional static Retail AreaPOI coordinates can use a unique zone rectangle when no assigned area owner exists. | Exclude conditional rows, ambiguous locations and phased base maps from this fallback. Preserve the DB2 source and identify the projection in the pin notes. |
| Inventory | Nearby mail reminders use the same selected stop, recipient, fresh character position and 30-yard limit in both games. | Requires compatible coordinates in the same world. No new request or completion event. |
| Gathering and fishing | Local search opens material and fish zones. Both games filter gathering markers by observed rank and training cap. Retail checks the expansion skill line. | [Optional local archives](retail-isolation.md#optional-gathering-and-fishing) add reported sites. Unresolved skill limits, missing expansions and measured catch samples remain gaps. |

Retail transport now includes Mapzeroth Modern connections with a standalone
quest or minimum level, and those requiring both without a faction. Each
directed edge checks its own conditions even if the player can use another
service at the same departure. An active quest alone grants no access.
The three level-gated connections without faction supply six directions.
Both directions were tested through the solver with eligible characters.

Of 24 unnamed portal departures, 18 have matching source and target map
metadata. The atlas resolves 15 labels from available endpoints. Fourteen
of these have usable transforms, adding another 18 directions. This brings the
subtotal to 114 directed portal connections before eligibility checks.

Projecting child maps to their parent adds 15 visible departures. Only
Stormshield and Warspear qualify for the outdoor graph. They add four
Alliance directions and two Horde directions, bringing the total to 120.
The other 13 departures have no verified outdoor approach. Their labels
and public connections remain available for inspection.

The public chart and lookup now expose 40 return directions on 32 maps
from the same direction parser as the planner. Korthia, Silithus and
The Coiled Isle gain their first static point. These returns include
interior references and do not increase the planner count.
A direction in the graph establishes neither current access nor a walk to
the portal. Unrecognized conditions
including class restrictions and phase switches remain excluded from automatic routing.

The local lookup orders comparable sources before pagination in both editions.
It compares rows with the same dataset, name, map, instance and category.
Unexpired evidence comes first, then evidence that needs no build recheck,
then the most recent observation at or before snapshot capture. Download dates
do not establish content age. Ties keep the stable ID order. Other subjects
retain their result positions. Repeated provenance on a page points to the
first row with identical evidence metadata.

Both editions rank map search results by text match first. Equal names
use the latest verified research or map point observation before the
eight-result limit. The source list for a grouped place uses the same
order before displaying up to three distinct references. Undated sources
retain their relative order. Position changes cannot renew a point's
observation time. Grouping preserves the other eligible locations and
does not change itinerary selection, Chat ownership or research expiry.

Map search separates equal names by quest ID and phase. Multiple quest
and flight positions use individual highlights. Polygon and circular
search areas use their own boundaries for drawing and proximity checks.
The surrounding rectangle only frames the view. Clearing a search
highlight does not complete a quest or advance a route.

Character detail queries retain explicit expiry when observations are split
into addressable records. A world quest offer carries its own end time.
Traveler's Log objectives and thresholds inherit the log window. The
earliest positive integer expiry on the path applies, including the row
itself. An unrelated sibling does not inherit that window. Both editions
evaluate expiry at snapshot capture, preserving expired evidence and the
original observation time. No reset interval is inferred for undated data.

Retail also checks the [specialized area POI lists](retail-collector-audit.md#specialized-map-layers)
for events, Delves, dragonriding races and quest hubs. Map display and
search prefer observed landmarks over duplicates in the public catalogue.
The [timed world quest layer](retail-collector-audit.md#timed-map-offers)
adds observed Retail landmarks to the map and local search while offers
remain unexpired. These character observations do not count toward
static coverage or establish a route, acceptance or completion.

### Historical quest lookup

Both editions support exact quest flag queries through the existing
`game_data_query` tool. Use dataset `observations`, category `QuestHistory`
and a decimal ID in `text` or up to eight IDs in `textAny`. This compares
positive integer values in available or partial historical completion
arrays. It never matches an array offset, timestamp, account flag or
longer ID by substring. Original row paths and observation times remain
available. Missing evidence is unknown. A matching historical flag cannot
establish a personal turn-in or a current objective. The regression fixture
checks both editions with 12,000 history entries and malformed values.

### Previously observed flight points

Retail map and search can restore an explicitly undiscovered flight point
after changing zones. The [Mainline taxi map API](https://github.com/Gethe/wow-ui-source/blob/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated/TaxiMapDocumentation.lua)
supplies faction and discovery separately. Require a same-build MapHint,
a neutral or matching observed faction, and a node without taxi condition
or visibility restrictions. Unknown faction and missing discovery flags
cannot enable this fallback. The retained observation carries no coordinates.
Use the same reference positions as learned points, preserving the original
chart frame. Visible game markers take precedence. An undiscovered marker
grants neither flight access nor a fare. These character-specific points
are excluded from static zone counts.

### Flight observation capacity

The former 512-row flight cache covered only 58.2% of the 880 public
Retail map nodes if all were observed. The shared addon and Windows
cache now retain up to 1,024 flight identities. At capacity, preserve
confirmed character unlocks before passive hints, then order retained
rows by newest observation and stable identity. A newer observation
of a different node cannot renew an unlock. Quotes remain bound to the
exact build and capped at 512, and the 2 MB export limit remains in force.

The synthetic capacity test uses each edition's catalogue size, followed
by 1,024 newer hints, a SavedVariables round trip and a second set of
new hints in Windows. These counts measure retention capacity only.
They do not imply every public node is learnable by one character.

## Denominators

Count each UI ID once for artwork. The [art inventory](retail-isolation.md#retail-map-coverage)
covers 1,912 of 1,974 Retail IDs (96.9%), including 354 of 355 dungeon views
and 313 of 314 raid views. The 28 unlinked IDs and 34 blank grids remain schematic.
Forever has art for all 53 base world entries and 82 base floor entries.
The [terrain inventory](retail-road-coverage.md) lists 238 maps with links and 14
without linked terrain. This gives 94.4% of that inventory. Among standard zones,
224/235 (95.3%) have links, up from 194/235 (82.6%). A single connected
pair suffices for inclusion, so this cannot predict route success.
`EveryCoveredWorldAndZoneMapHasAnActualPathOnItsOwnGrid` verified a
straight 100-yard path somewhere on all 238 maps with links, allowing swimming.
This second test selects connected cells, unlike the fixed sample below.

### Drawing a walk across overlapping zones

A solved path can extend past the edge of its origin map. The planner
prefers the shared zone when applicable, then the origin display map,
then the map used by the terrain solver. Every point must project back
to its original world position on the same display map. This applies to
ordinary walks and partial flight approaches. No new terrain link or
transport access follows from a display projection.

The 100-yard regression from map 2215 into map 2214 previously returned
an empty route despite 25 connected cells in world 2601. The planner now
preserves the full walk on map 2214. The geometry probes below measure
the solver before display and cannot count this correction.

### Browsing adjacent zones

The shared map hit test now accepts Retail terrain strips belonging to a
unique neighboring zone. Require a matching build, the same parent and
terrain world and one full frame per zone. The selected map can provide
its base display frame. The destination requires unphased artwork and
unconditional visibility. Clip strips to the destination map only for browsing.
Search still requires a complete extent. No inferred path or player
movement follows from opening another map.

`NeighborBrowsingUsesOwnedLandWithinEachEdition` samples 19 points along
each of four edges at 1002 × 668 and 96 DPI. It finds 421 directed links
from 132/235 Retail zones (56.2%) and 196 from 43/50 Forever zones (86%).
The denominator includes isolated maps and zones without a geographic
sibling. This measures the neighbor hit test before pin and label priority.
Retail previously disabled this type of browsing altogether.

Of the 235 standard Retail zones, 11 lack a terrain frame and 73 have
no other framed standard zone with both the same parent and world ID.
Among the remaining 151, the probe finds a target from 132 (87.4%).
This narrower measure only describes Retail maps with a potential sibling.
The same world ID does not guarantee proximity.

On continent maps the same area strips now take precedence over overlapping
rectangles. The offline hit test finds strips for 97 zone targets. For 64
of these it reproduces at least one click where the rectangle alone selected
a different map. Missing or conflicting ownership keeps the original fallback.

### Equal-length walking probe

`CompareNativeWalksOnEqualLengthZoneSamples` projects the centre of each
standard zone into its own world, then tests a 200-yard west-to-east walk
centred there. Both endpoints must project back onto that zone. A direct
result uses the terrain adapter's normal endpoint snapping. A partial result
leaves the first approach undrawn and cannot complete the itinerary.

| Test result | Forever | Retail |
|---|---:|---:|
| Zones tested | 50 | 235 |
| Both endpoints in frame | 50 | 224 |
| Direct cell path | 31 (62.0%) | 98 (41.7%) |
| Additional partial path | 5 (10.0%) | 24 (10.2%) |
| Either path, all zones | 36 (72.0%) | 122 (51.9%) |

For a separate objective-area scenario, retry only the misses using each
edition's quest approach rules. The same 200-yard sample produces these
additional paths. The original objective stays open in every additional case.

| Quest objective scenario | Forever | Retail |
|---|---:|---:|
| Additional path with final approach open | 7 | 12 |
| Additional path with both approaches open | 0 | 14 |
| Any path including the ordinary results | 43/50 (86.0%) | 148/235 (63.0%) |
| Of these, paths including swimming | 7 | 27 |

Retail checks the quest ID and Objective phase before allowing either
additional path. The probe exercises the terrain capability directly.
SharedRoutingTests checks the planner's phase and stop handling separately.

A second sample uses 100 yards on the same axis. Forever has 31 direct
walks, 5 with an open start and 3 with an open end (39/50, 78%).
Retail has 95 direct walks, 49 with an open start, 25 with an open end
and 18 with both ends open (187/235, 79.6%). Those last 18 were excluded
by the previous 120-yard minimum. For quest objectives and flight points,
the origin search radius now shrinks to keep at least 20 yards between
search discs. At 100 yards the initial radii are 40 yards each. Distances of 80 yards
or less cannot use this two-ended fallback. Exact turn-ins remain excluded.
The original quest pin stays visible and the route cannot complete the stop.

On maps 241 at 200 yards and 634 at 100 yards, a partial walk is
available but two independent sections leave a smaller gap. The planner
prefers these sections for a single objective without an onward ride.
Both maps count once in the geometry probe. The search explores at most 8,192 cells per endpoint. At least
one component must be exhausted away from the map edge. The two dry
ends must be within 12 yards horizontally and four yards vertically
including height uncertainty. Each section needs five or more links.
The unverified gap gets no edge, time, assumed transfer or completion.
This fallback does not apply to a pickup or turn-in.

At 200 yards five further Retail maps support two separate sections with
a nearby start. Map 2404 also has an open end. Maps 85, 194,
588 and 2403 retain the normal final cell. These five are outside
the 148 connected results. Map 84 now has a continuous 425-yard walk
after an open start where the earlier grid required two sections. The test
`SeparateQuestSectionsKeepNearbyEndpointsAndTheMiddleGapOpen` checks
that each plotted step follows a real terrain link, no action completes
at either endpoint and the original objective remains on the map.

An additional edge test checks both directions between grid cells (4705, 4238)
and (4706, 4238) in Retail world 2601. Map 2215 contains both endpoints
but clips the two intermediate cells. The solver can now use map 2214
for all four cells. Overlapping projections share a 750,000-cell search
budget. The centre sample does not exercise this boundary case.

The fixed probe excludes movement recovery. A separate Retail session test
starts without nearby terrain on map 37. After 66.7 yards of movement and
the ten-second settling interval, fresh coordinates recover a partial walk.
The missing initial segment stays unresolved. Both editions can reconsider
a failed origin after more than eight yards of fresh movement. No AI attempt
is created. Ordinary position observations supply no measured height.

This is a fixed geometry probe. A zone centre can be water, a building,
an inaccessible location or an empty part of the map. The probe does not
estimate success for player-selected journeys. Retail lacks the vertical
layers available in Forever. Its terrain filter excludes deep water, uncertain
liquids, steep cells and many structures. With whole-chunk exclusions the
same probe found 44 direct and 12 partial paths in Retail. Cell-level hole
and liquid masks retain 1,615,983 additional candidate cells and 2,688,148
additional links across the 40 world grids. A comparison of all original
grid flags found no lost links. The original 28-tile Elwynn sample includes
931 mixed chunks. All 27,576 excluded cells in those chunks remained blocked
in the dry grid.

After the mask change, Retail returned 48 direct and 11 partial paths.
Refining building bounds and excluding verified visual props from blockers
added 4,389,930 candidate cells and 7,585,900 links across the same 40 worlds.
All previous grid flags were retained. Adding 30 independent zone worlds
preserved the original 40 grids and receipts byte for byte. It raised the
ordinary result from 70 to 81 and the quest result from 83 to 97.
The [freshwater checks](retail-isolation.md#offline-preparation) added
1,480,233 cells and 2,620,743 links while retaining every dry grid flag
across the 70 worlds. Both editions use a threefold travel cost for water.
Coastal cells with explicit depth attributes added another 19,449,639 cells
and 38,006,691 links. The original land and freshwater flags were retained.
The ordinary result rose from 88 to 97 and the quest result from 102 to 112.
Directional slope checks added 4,752,951 land cells and 8,015,164 links
while retaining every previous grid flag. The ordinary result reached
107 zones and the quest result reached 122.
Subdividing structure triangles added 1,278,448 cells and 2,195,061 links
across 70 worlds. A cell-by-cell comparison retained all earlier flags.
The ordinary result rose to 111 and the quest result to 124.
Checking the cardinal walking corridors and refining smaller structures
added 438,568 cells and 713,139 links. Comparing the packed masks across
all 70 worlds found no missing prior cells or links.
The ordinary result rose to 112 and the quest result to 127.
Checking clearance separately on each side of the centre added another
439,879 cells and 732,623 links. Across 7,825 tiles all prior flags,
water masks and 64,095,341 existing elevation bands were unchanged.
On map 37 cell (3813, 6064) now supports an east-west crossing while the
north edge remains blocked in both directions. The 200-yard sample gained
one partial start. The 100-yard sample gained two partial walks.
Testing each arm against the plane of a structure triangle added 447,574
cells and 725,005 links. Comparing all 7,825 tiles in 70 worlds retained
the earlier flags, water classification and 64,535,220 elevation values.
The new cells include 40,851 water cells and 13,321 with road-like paint.
Two previously disconnected dry walks are covered by
`SlantedStructureClearanceRestoresAConnectedWalk`. In Redridge Mountains
the start at (5022, 6448) was confined to 287 cells and could not reach
(5056, 6424). In Westfall the start at (3696, 6821) could reach 55 cells
and excluded (3740, 6853). These are world grid indices, not UI coordinates.

The previous grid search returned 112 ordinary paths and 128 including
objective approaches at 200 yards. At 100 yards the latter count was 157.
After filtering enclosed patches before applying the eight-candidate
limit, the counts reached 115, 134 and 160 respectively. In
`ClosedPatchesDoNotConsumeTheRetailApproachBudget` on map 21, the first
15 patches around (3679, 3981) have no exit. The 24th patch contains
(3693, 3984) and connects to (3727, 3981). The initial gap remains open.
The same test puts the destination inside a small patch and verifies that
its link to the goal keeps it eligible.

Recognizing the newer empty decoration bounds and directly identified
placements restored 510,449 cells and 1,287,282 links in 67 of 70 worlds.
Across 7,825 tiles all earlier flags, water classifications and 64,982,794
elevations were retained. Of the additional cells, 108,747 carry the water
mask and 2,862 have road paint. The area rectangles stayed identical.
Three ten-link crossings on maps 37, 418 and 1525 are checked in both
directions in `ReviewedDecorationsLeaveTheUnderlyingTerrainConnected`.
At 200 yards one additional zone has a direct walk. The total including
quest approaches stayed at 134. At 100 yards the total including quest
approaches fell from 161 to 160, with one fewer unresolved start. Preserving
all previous links does not preserve the nearest cell or chosen approach.

On map 1533 the starting component grew from six to 54 cells. One branch
reaches 89.3 yards from the sampled origin, outside the 80-yard approach
radius. Checking the whole component separately restored a route starting
36.6 yards away without increasing the omitted distance limit. The resulting
100-yard objective total rose from 160 to 184. At 200 yards the ordinary
total rose from 116 to 121 and the objective total rose from 134 to 145.
The regression `IsolatedBranchBeyondTheSearchDiscDoesNotHideTheNearbyRoute`
also checks that a reachable endpoint on the branch prevents substitution.

Of the 113 ordinary misses, 11 lack a common frame and 102 have a frame
but no accepted path. Within the framed sample 122/224 (54.5%) return an
ordinary path.

Run `./scripts/Test-Contributor.ps1` with the public fixtures. The test
`CompareReferenceCoverageWithinEachEdition` reports each edition's public
flight catalogue, world maps with static pins and instances with exactly one
catalogued floor. Count only named Retail flight-map entries. Exclude character
observations and additional research from these reference counts.

| Reference measure | Forever | Retail |
|---|---:|---:|
| Zones with level references | 42/50 (84.0%) | 192/235 (81.7%) |
| Flight points with a position before this change | 65/67 (97.0%) | 682/880 (77.5%) |
| Flight points with a position including outdoor chart fallback | 65/67 (97.0%) | 824/880 (93.6%) |
| Flight points with a position including local floor charts | 65/67 (97.0%) | 838/880 (95.2%) |
| Zones and cities with a static point | 47/50 (94.0%) | 154/235 (65.5%) |
| All world catalogue entries with a static point | 47/53 (88.7%) | 164/398 (41.2%) |
| Instances with exactly one catalogued floor | 16/35 | 75/208 |

Forever shows suggested levels. Retail shows build-specific base ranges
with a scaling caveat. The 145 direct map intervals and 47 full-map area
intervals come from [ContentTuning](https://wago.tools/db2/ContentTuning/csv?build=12.1.7.71586).
The shared query checks both endpoints inclusively. Neither range establishes
actual enemy level, player access or encounter safety.

The 142 additional outdoor and 14 local flight positions require personal
evidence before appearing on the main map. The separate public flight chart
can display them with unknown access. Another 23 entries identify a map but
have no reliable coordinates. These remain unplotted. In total 861/880
(97.8%) have at least a map association and 19 remain unresolved.

### Circular transport approach audit

Run `./scripts/Test-TransportApproaches.ps1` to audit the pinned transport
catalogues for both editions. The test samples 16 compass bearings at 100 yards
from each routed or published flight, boat, portal, tram and zeppelin point.
The origin has unknown elevation. The destination retains any sourced elevation.
The local terrain solver evaluates each sample independently. Shared positions
reuse the result without merging station IDs.

The script writes one CSV per edition in the managed build evidence directory.
The CSVs contain only flight points missing at least one complete approach.
Swimming is counted separately. Missing coordinates, frames and surfaces are
reported separately from searches that found no complete path. The historical
west-only regression below remains useful for tracking changes at a fixed origin.

### Height checks at flight points

`CompareWalksToFlightPointsWithPublishedPositions` tests one origin 100 yards
west of each distinct flight position in the local travel graph. The origin
has no measured elevation. The destination keeps the published elevation.
Both positions must project onto the same map. This test measures terrain
paths and excludes conditional starts at a service.

| Flight approach | Forever | Retail |
|---|---:|---:|
| Distinct positions | 67 | 819 |
| Both positions in frame | 67 | 818 |
| Direct walk | 49 | 330 |
| Additional walk with unresolved start | 15 | 219 |
| Either walk | 64/67 (95.5%) | 549/819 (67.0%) |
| Additional path ending near the station | 0 | 40 |
| Walks with at most one open end | 64/67 (95.5%) | 589/819 (71.9%) |
| Additional middle sections with both ends open | 0 | 22 |
| Any connected section | 64/67 (95.5%) | 611/819 (74.6%) |

The decoration change raised the 100-yard result from 548 to 558,
including eight additional direct walks. Checking complete components
independently of the approach radius raised the result to 611. All 53
additional paths were partial. Finite triangle bounds subsequently raised
direct walks from 328 to 330 with the same overall total.
The 219 open starts have a mean gap of
43.2 yards and a median drawn length of 100 yards. One shows less than
20 yards. Of the 219, 55 omit more distance than they show.

Earlier, plane clearance raised the 100-yard total from 493 to 495. Direct walks
fell from 323 to 320. A newly eligible surface can be closer to a query
point but disconnected from the other endpoint. For example, the nearest
height-compatible cell for taxi node 2097 in world 1643 is now isolated at
(3876, 3377). The older cell at (3878, 3377) still has a path from
(3852, 3377). Do not count this as an uninterrupted walk to the new cell.
At that stage the 200-yard zone objective total stayed at 128.

Excluding enclosed patches before counting candidates raised the 100-yard
flight result from 495 to 547. All 52 additional results have an open start.
Changing the ranking to consider the omitted distance kept those counts
and reduced the mean initial gap from 54.4 to 41.9 yards. Across the 186
open starts the median drawn length rose from 75 to 100 yards. The 15
Forever open starts averaged 16.3 yards missing, with a median drawn length
of 116.7 yards. Lengths sum horizontal segments, without swimming weights.
The route can turn or detour, so drawn length is not straight-line progress.

The additional paths end within 40 yards of the flight point and meet
the same height tolerance as direct paths. These counts measure geometry
before character access checks. If no route reaches the first stop, the
planner can check up to two eligible departures in each range, nearest
first. The short range is over 40 through 80 yards, the longer range
is over 80 through 1,200 yards. A departure must have an onward route starting
with a flight that can serve the itinerary. Only the walk is shown.
The partial path never enters the transport graph or completes a stop.

For the short range, a partial station approach must start at the normal
origin surface. The path must close at least 20 yards of the gap both
from the actual position and from the snapped start. At 70 yards west,
Retail returns 378 direct walks, 248 with unresolved starts and 44 additional
station approaches (670/819, 81.8%). The earlier total was 605. The mean
initial gap is 39.9 yards and the median drawn length is 54.2 yards. Of
these paths, 51 still show less than 20 yards. They are counted as partial
geometry even when the remaining line is short. Forever returns 51 direct walks
and 11 with unresolved starts (62/67, 92.5%). No two-ended station
approach is used at this distance. These are geometry counts. The
planner still requires a learned departure and a usable onward flight.

At longer range, if a station approach cannot start at the observed position, the Retail
grid can supply a connected middle section. The origin search radius is
at most 80 yards and shrinks to leave at least 20 yards between the
two search discs. In the 100-yard sample the initial radii are 40 yards each.
An existing patch can only be left after its full extent has been
checked within the component limit, away from the boundary and the goal. Height checks still apply to both ends
when elevations are known. Both approaches stay unresolved and the
displayed time covers only the connected section. The 22 additional
sections do not increase the count of complete walks.

If the first pair of discs fails, moving ten or twenty yards of the
destination radius to the origin preserves the minimum verified span.
For taxi node 2815 the open sections are 43.8 and 23.4 yards. This added
one flight approach and one zone objective at 100 yards. The 70-yard
flight and 200-yard zone totals did not change. A height difference
within a connected patch no longer consumes an extra candidate slot.
The endpoint itself must still match any published height.

Of 818 in-frame flight probes at 100 yards, 207 have no connected section.
Classifying the first projection in station-first order gives 117 without
a height-compatible station surface, two with an isolated station, eight
without an origin surface and one with an isolated origin. In the other
79 cases both nearest cells have local links. An independent two-sided
traversal exhausted one component in 76 cases. The other three reached
the audit limit of 750,000 cells. One further position is outside the
common frame. Disconnection in the grid does not establish a barrier in game.

Three of those 76 disconnected pairs have two drawable sections ending
within 12 yards horizontally and four yards vertically of one another.
These remain outside the 611 connected results. As with objective routes,
each section is independent. A flight requires learned endpoints, access
and an affordable onward journey through the normal solver. A test with a
123-copper quote excludes the separated approach at a 100-copper balance
and without learned endpoints. Neither section implies boarding.

On the earlier terrain grid the production search was changed to increase its
reverse check as the forward search expands. At 100 yards the number of
forward cell discoveries fell from 3,699,991 to 162,961 across 130 pairs.
At 70 yards the count fell from 2,332,732 to 96,790 across 91 pairs.
Previously four and two searches respectively reached the forward limit.
None did after the change. On the current grid the corresponding counts
are 60,491 across 76 pairs and 23,570 across 25 pairs, again without
exhausting the forward budget. These counts exclude the reverse traversal
and cannot be interpreted as elapsed time or new connected walks.

### Flight approaches from 200 yards

The same probe at twice the distance covers 817 of 819 Retail positions
on the departure map. Forever covers all 67. The results count only
connected geometry in the first two rows.

| Approach | Forever | Retail |
|---|---:|---:|
| Direct walk | 59/67 (88.1%) | 294/819 (35.9%) |
| Direct or partial walk | 65/67 (97.0%) | 472/819 (57.6%) |
| Additional positions with two separate sections | 0 | 12 |

Retail has 124 open starts, 35 open ends and 19 walks open at both ends.
Of the 345 misses within a map, 120 lack a compatible station surface, 27
lack a starting surface, nine have an isolated start and two an isolated
station. The independent connectivity check found 184 disconnected pairs
and two inconclusive cases. Flight point 673 uses different frames on map
13 for the two positions. A shared map ID cannot establish that both
positions use the same inset.

Nine of the twelve separated approaches start nearby. All twelve keep
the height-compatible station endpoint. They supply no connection at the
gap or evidence of boarding. The route and fare tests exercise both types
of approach. Expanding the reverse check incrementally up to 131,072 cells
reduced forward discoveries for the 184 disconnected pairs from 4,348,038
to 333,743. Five searches formerly reached the forward limit, now none.

### Conditional departures

When no itinerary can start at the player and the player's elevation is
unknown, a unique eligible flight master within 24 yards can anchor the
onward route. Forever checks for ambiguous floors. Retail checks for a
missing origin surface or a missing height-compatible station surface in
a shared frame. A cell with no links cannot supply an approach either.
Eight distinct flight positions have such a height-compatible but isolated
cell. Two nearby positions snapping to the same isolated cell cannot
establish a walking path to the measured station. The first leg must be an eligible flight from that station.
The approach remains open, with no line or assumed boarding. This fallback
does not increase the walk counts above.

`RetailTaxiHeightAuditKeepsUnsupportedSurfacesOutOfWalkingRoutes` checks
824 projected flight nodes with source elevations. Of these, 776 have a
horizontal candidate and 694 (84.2% of 824) have one at a compatible height.
Twelve use a different cell after checking the elevation. For 82 the horizontal
match alone would attach a walking path to an unsupported surface. The other
48 lack a unique nearby horizontal candidate in that view. These checks cover
endpoint placement only. They cannot establish a connected walk or access.

All 65,624,864 candidate cells have quarter-yard elevation bands. Adding
height information alone preserved the original connectivity. In the independent
Elwynn fixture, 1,847 shared positions differed by at most 0.12 yards.
The [surface checks](retail-isolation.md#mainline-terrain-preview) apply
when the endpoint supplies an elevation. The player map alone does not.

The shared planner also checks for a long return near the original position
at a different height. The Retail regression on map 37 starts at 22.25 yards
and ends at 41 yards. With a measured start the full walk remains. Without
one, the planner can show an independently connected tail and leave the
start unresolved. This post-selection check changes neither service eligibility
nor the counts in the fixed terrain probe. Stacked surfaces remain unsupported
in the Retail grid.

### Floor and zone coverage

The single-floor count describes where the instance ID alone
can identify a floor. A multi-floor instance can still be resolved from its
observed UI map.

The zone comparison uses Forever Region and City entries and Retail UiMap
System 0, Type 3. The wider Retail catalogue also contains 17 overview maps
and 146 entries in other map systems. These have no direct counterparts in
the Forever zone list. The separate terrain inventory includes overviews.

The original archive after the unique-frame change had 182 AreaPOI markers,
including 15 resolved by frame uniqueness. The four additional DB2 tables
increase the count to 348, including 326 on standard zone maps. Fourteen
maps gained their first AreaPOI. Some already had other types of points.
The full-world count of maps with any marker rose from 148 to 157.

The current reader also resolves 42 named icons without an AreaID across
38 zones. Six use a unique zone rectangle and 36 use a single matching
zone's complete terrain strips. Both require a described icon and the same
static visibility checks. The coordinates come from AreaPOI itself. Terrain
ownership requires matching world and frame bounds on the exact build.
Without the additional DB2 tables the reader now resolves 188 landmarks.
With those tables and terrain it resolves 390, including 368 on standard
zone maps. All 42 additions are in zones that already had at least one
point of some kind, so the zone proportion above stays unchanged.

### Dungeon and raid entrances

Standard zones contain 186 entrance markers on 99 maps. All 186 open
a catalogued floor locally, covering 180 distinct instance game maps.
Of these markers, 46 use AreaPOI coordinates with matching JournalInstance
ID, title and Map type. These require unconditional rows without WMO
restrictions and an eligible zone projection. This raises the AreaPOI
total to 436 across the world catalogue, including 414 in standard zones.
The other 140 entrance markers use Mapzeroth Modern's published positions.
Existing community references remain unconfirmed. Prefer DB2 on the same
map for the same journal identity. Preserve other maps for that instance.
The net result is one additional standard zone with any static point.

[Observed journal entrances](retail-collector-audit.md#observed-instance-entrances)
can supersede a static position during display and search. Selection
resolves by journal ID even when the displayed title is localized.
Neither public nor observed entrances grant travel or instance access.

### Subarea search

Before adding interior maps, local Retail search found 6,129 named subareas on 185 zone maps
with matching terrain installed. The reference tables alone cover 6,042
names on 180 maps.
This includes 221 additional names from shared phase overlays, direct
assignments and zones with several game maps. The original search covered
5,821 names on 171 maps. Of the 6,042 results, 770 have an unambiguous
overlay rectangle. Local terrain adds focused search for 3,122 of these
names and 87 additional names across nine maps. Five maps
gain their first searchable subarea. The combined count was 3,979 focused
results (64.9%), including 3,209 terrain regions across 156 zones.
The remaining 2,150 opened their zone.

With interior maps, search covers 6,141 names on 185 zone maps.
A further 213 names on 14 visibility-conditioned maps bring the total to
6,354 on 191 maps. These require a unique same-world parent assignment
and a single unphased artwork. Search labels the conditional map by ID.
These extra names provide no terrain focus, routing, access or lookup evidence.
Of all 6,354 results, 4,059 (63.9%) focus the view and 2,295 open the zone only.
The 80 interior extents in 36 zones include 12 new names and 68 results
that previously opened the whole zone. An interior needs a unique type-5
child name within its zone, unphased artwork, unconditional visibility,
one full UI frame on each side and a shared game map. The complete child
rectangle must fit inside the parent. Existing overlay and terrain focus
take priority. These rectangles describe the interior map's extent.
They establish neither an entrance nor the player's floor or access.
Interior search rectangles do not count as static points. The separate portal
projection raised static point coverage from 149 to 151 zones. Public
return directions brought that figure to 154.

The 5,437 candidate terrain regions
were checked against 2,820,028 original chunks across 70 worlds. Preserving
gaps between strips added 273 focused results to the former 3,706.
The search regions supply no route
coordinates. Across 235 zone maps, 194 (82.6%) have a static point or a
searchable subarea. The 41 others need additional sources. The searchable
areas do not count as pins. Personal discoveries, observations and research
are separate. See [the source rules](retail-isolation.md#retail-map-coverage).

The [Retail catch publication](https://thesaltybobber.com/data/catch-tables-retail.json)
dated 2026-12-16 still reported zero zones and zero catches on 2026-12-24.
The startup revision check now compares against that empty publication until
the first valid sample is installed. Manual collection remains available.
Both editions use the same local sample record and map search by fish name.
The parser previously stopped at 200 zones, fewer than the 235 standard Retail
zones. A synthetic 235-zone publication exercises the expanded bound. The
first publication, restart, rejection of empty or older data and edition
switches are covered with fake HTTP responses. The live sample gap remains.
The optional [MatFinder archive](https://www.curseforge.com/wow/addons/matfinder/files/10215943)
remains separate from the distributable files. Its fishing percentages cannot
establish measured counts, exact object coordinates or gathering skill thresholds.

The optional MatFinder fishing catalogue contains 2,135 distinct references.
Of these, 1,546 have a usable map. The remaining 589 cover 87 place labels
and can be searched in the catalogue and local fishing lookup. They have
no map action or position. Missing map IDs and publisher IDs absent from
the world atlas are not inferred from names. These entries add no measured
catches and do not increase the geographic coverage figures.

### Optional material vendors

Searching the same reviewed archive by material or seller now finds 1,425
offers for 335 materials from 399 NPCs. Of those offers, 845 list a price
and 1,002 match a zone by ID and name across 91/235 zones (38.7%).
The other 423 remain text only. Cross-checking every entry for the same
NPC leaves 251 consistent positions on 75/235 zones (31.9%), with 635
item search results linked to sites. No additional zone enters the combined
205-zone search coverage below. These are historical listings. The companion
does not use them to spend the travel budget or establish access.
The static Forever zone map catalogue alone contains no vendor markers.
It excludes other Forever reference channels, so that count cannot serve
as a comparison of seller availability.

## Encounter coverage

The Retail tables contain 1,155 named entries with a matching journal.
Of those, 1,080 have 1,094 valid floor positions. Two more have a confirmed
instance without a verified floor. The other 73 are searchable as journal
text only. They include world encounters and informational entries, so the
full journal count is unsuitable as a dungeon boss denominator.

For comparison, count each distinct combination of instance slug and name
once, including unplaced names and excluding entries without a confirmed
instance. On this basis, 307/358 Forever names (85.8%) and 1,066/1,068
Retail names (99.8%) have a position. These proportions measure placement
within the catalogues and cannot establish how complete the catalogues are.
Search offers a single instance overview for a name with no floor.
The test `JournalSearchSeparatesInstanceNamesFromUnmappedEntriesAndPrivatePositions`
reports both catalogues and checks that unplaced names cannot yield coordinates.

## Optional Retail location coverage

The original GatherMate2 archives yield the following counts after checking map
identity and skill metadata, before character filtering and visual sampling.
The denominator includes all 235 standard zone maps. Some have no relevant
resources. These figures measure geographic reach, not resource completeness.

| Reported resource | Source positions | Zone maps |
|---|---:|---:|
| Mining | 33,237 | 24/235 (10.2%) |
| Herbalism | 11,516 | 9/235 (3.8%) |
| Fishing schools | 5,341 | 80/235 (34.0%) |

MatFinder provides searchable zone associations for mining on 140/235 maps
(59.6%), herbs on 141/235 (60.0%) and fishing on 169/235 (71.9%) before
character filters. The union of static pins, searchable areas and MatFinder
zone associations covers 205/235 (87.2%) distinct zones before filtering.
Search accepts item, node and pool names. These associations
cannot establish skill gain, an exact location or current availability.
MatFinder separately supplies 32 unambiguous gathering positions on five maps
when joined to build-specific skill data. The separate fishing object
table supplies 70 reported locations on 33 maps with a single matching
zone label and position. Only characters with observed Fishing can see
the object markers. These are not measured catch records. Combined with GatherMate2,
reported fishing objects cover 82/235 maps (34.9%), up from 80. These optional
figures are excluded from bundled coverage. Geographic parity remains unproven.

With both optional sources, the offline skill fixture at rank 1 and cap 100
produced 57 item-to-site search results across 14 zones. Each result reuses
the eligible GatherMate2 positions of a named MatFinder object on that map.
When the map also lists an unrelated object under the same name,
the item result retains only the linked sites and recalculates its
bounds from those sources. These results add no new coordinates. For multiple gathering sites, search
marks the individual positions and clears on proximity to a reported site.
The centre of the group is used only to frame the view. Zone-only entries
remain available when the required position evidence is absent.

When the skill-up threshold is unknown, the same fixture also finds named
areas for mining on 43 maps and herbalism on 59. Using the terrain strips
under 626 named map overlays on 69 maps added four mining maps and five
herbalism maps. Combining those areas with the full site catalogue before
character filtering gives 64/235 mining maps (27.2%) and 68/235 herbalism
maps (28.9%). These are optional search results. The area layer
adds no gathering pins and makes no claim about skill gains.
