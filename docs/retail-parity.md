# Retail and Forever functional coverage

Offline comparison for Retail 12.1.7.71586 and the Forever 1.60.1 reference set.
These results describe the source checkout. They do not measure installed data,
player access, successful journeys or the quality of authenticated advice.

## What a player can do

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
quest requirement. Each directed edge checks for quest completion even if the player can use another service at the same
departure. An active quest alone grants no access. Unrecognized conditions
including class restrictions and phase switches remain excluded from automatic routing.

The local lookup orders comparable sources before pagination in both editions.
It compares rows with the same dataset, name, map, instance and category.
Unexpired evidence comes first, then evidence that needs no build recheck,
then the most recent observation at or before snapshot capture. Download dates
do not establish content age. Ties keep the stable ID order. Other subjects
retain their result positions. Repeated provenance on a page points to the
first row with identical evidence metadata.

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
| Direct cell path | 31 (62.0%) | 95 (40.4%) |
| Additional partial path | 5 (10.0%) | 16 (6.8%) |
| Either path, all zones | 36 (72.0%) | 111 (47.2%) |

For a separate objective-area scenario, retry only the misses using each
edition's quest approach rules. The same 200-yard sample produces these
additional paths. The original objective stays open in every additional case.

| Quest objective scenario | Forever | Retail |
|---|---:|---:|
| Additional path with final approach open | 7 | 9 |
| Additional path with both approaches open | 0 | 4 |
| Any path including the ordinary results | 43/50 (86.0%) | 124/235 (52.8%) |
| Of these, paths including swimming | 7 | 21 |

Retail checks the quest ID and Objective phase before allowing either
additional path. The probe exercises the terrain capability directly.
SharedRoutingTests checks the planner's phase and stop handling separately.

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
Of the 124 ordinary misses, 11 lack a common frame and 113 have a frame
but no accepted path. Within the framed sample 111/224 (49.6%) return an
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
| Zones and cities with a static point | 47/50 (94.0%) | 148/235 (63.0%) |
| All world catalogue entries with a static point | 47/53 (88.7%) | 157/398 (39.4%) |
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
| Direct walk | 49 | 311 |
| Additional walk with unresolved start | 15 | 134 |
| Either walk | 64/67 (95.5%) | 445/819 (54.3%) |
| Additional path ending near the station | 0 | 25 |
| Walks with at most one open end | 64/67 (95.5%) | 470/819 (57.4%) |
| Additional middle sections with both ends open | 0 | 19 |
| Any connected section | 64/67 (95.5%) | 489/819 (59.7%) |

The additional paths end within 40 yards of the flight point and meet
the same height tolerance as direct paths. These counts measure geometry
before character access checks. If no route reaches the first stop, the
planner can check the two closest eligible flight departures between
80 and 1,200 yards away. A departure must have an onward route starting
with a flight that can serve the itinerary. Only the walk is shown.
The partial path never enters the transport graph or completes a stop.

If a station approach cannot start at the observed position, the Retail
grid can supply a connected middle section. The origin search radius is
at most 80 yards and shrinks to leave at least 20 yards between the
two search discs. In the 100-yard sample both radii are 40 yards.
Existing connected patches cannot be abandoned unless the entire patch
is confined to its search disc. Height checks still apply to both ends
when elevations are known. Both approaches stay unresolved and the
displayed time covers only the connected section. The 19 additional
sections do not increase the count of complete walks.

When no itinerary can start at the player and the player's elevation is
unknown, a unique eligible flight master within 24 yards can anchor the
onward route. Forever checks for ambiguous floors. Retail checks for a
missing origin surface or a missing height-compatible station surface in
a shared frame. The first leg must be an eligible flight from that station.
The approach remains open, with no line or assumed boarding. This fallback
does not increase the walk counts above.

`RetailTaxiHeightAuditKeepsUnsupportedSurfacesOutOfWalkingRoutes` checks
824 projected flight nodes with source elevations. Of these, 767 have a
horizontal candidate and 683 (82.9% of 824) have one at a compatible height.
Eight use a different cell after checking the elevation. For 84 the horizontal
match alone would attach a walking path to an unsupported surface. The other
57 lack a unique nearby horizontal candidate in that view. These checks cover
endpoint placement only. They cannot establish a connected walk or access.

All 63,656,773 candidate cells have quarter-yard elevation bands. Adding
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

With interior maps, search now covers 6,141 names on 185 zone maps.
Of those, 4,059 (66.1%) focus the view and 2,082 open the zone only.
The 80 interior extents in 36 zones include 12 new names and 68 results
that previously opened the whole zone. An interior needs a unique type-5
child name within its zone, unphased artwork, unconditional visibility,
one full UI frame on each side and a shared game map. The complete child
rectangle must fit inside the parent. Existing overlay and terrain focus
take priority. These rectangles describe the interior map's extent.
They establish neither an entrance nor the player's floor or access.
The number of zones with static points remains unchanged.

The 5,437 candidate terrain regions
were checked against 2,820,028 original chunks across 70 worlds. Preserving
gaps between strips added 273 focused results to the former 3,706.
The search regions supply no route
coordinates. Across 235 zone maps, 190 (80.9%) have a static point or a
searchable subarea. The 45 others need additional sources. The searchable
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
zone associations covers 204/235 (86.8%) distinct zones before filtering.
Search accepts item, node and pool names. These associations
cannot establish skill gain, an exact location or current availability.
MatFinder separately supplies 32 unambiguous gathering positions on five maps
when joined to build-specific skill data. Sources may overlap. These optional
figures are excluded from bundled coverage. Geographic parity remains unproven.

With both optional sources, the offline skill fixture at rank 1 and cap 100
produced 57 item-to-site search results across 14 zones. Each result reuses
the eligible GatherMate2 positions of a named MatFinder object on that map.
These results add no new coordinates. For multiple gathering sites, search
marks the individual positions and clears on proximity to a reported site.
The centre of the group is used only to frame the view. Zone-only entries
remain available when the required position evidence is absent.

When the skill-up threshold is unknown, the same fixture also finds named
areas for mining on 39 maps and herbalism on 54. Combining those areas with the full
site catalogue before character filtering gives 60/235 mining maps (25.5%) and 63/235
herbalism maps (26.8%). These are optional search results. The area layer
adds no gathering pins and makes no claim about skill gains.
