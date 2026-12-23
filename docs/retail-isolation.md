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
are time weights. Unsupported phase, event and other restrictions exclude the service.
The planner does not invent a walk across unconnected terrain. Retail routes retain an
access warning. Validate them in game, especially around buildings, portals and phased areas.

## Mainline terrain preview

Use View → Map → Preview Retail roads on a covered map with Retail 12.1.7.71586.
Shift-click two points in the same map region. Blue marks likely road paint and green marks
other terrain candidates. Gold shows the resulting local path. On a continent map a path can
cross zone boundaries within the same frame. Use a zone map for finer selection. No walking
edge joins different worlds, separate insets, uncertain floors or disconnected components.
Changing the map or character clears the preview and cancels outstanding work.

The [coverage inventory](retail-road-coverage.md) counts each outdoor UI assignment separately.
A cell spans about 4.17 yards. A road-like diffuse texture must dominate the terrain alpha
layers to receive the road preference. Unnamed dirt and rock have no such preference.
The generator excludes liquid and hole chunks, cells with more than 2.5 yards of local relief,
model origins and overlapping structure bounds. Large structures can be refined with transformed
triangle bounds when their position matches the placement. Incomplete model geometry retains
the conservative box. Only cardinal neighbours with a centre height difference of at most
250 cm have an edge. A* scores a road cell at one and other terrain at two, with a limit of
750,000 discovered cells. A missing result can mean a disconnected component or the search limit.
The preview does not verify collision clearance, bridges, interiors, phase, access or walkability.
Terrain beneath a platform can differ from the visible surface. Validate in game before using
these candidates for guidance. This preview is independent of progression, Chat and automatic routing.

### Offline preparation

Use a complete, local Mainline build 12.1.7.71586 with the active product `wow`, Python 3.14,
NumPy 2.4.2, a trusted x64 Unicode build of
[CascLib](https://github.com/ladislav-zezula/CascLib/tree/52f2edcfad3bf8ba5d88154ae6a1b79348fbe779)
configured to reject encrypted frames and the SHA-256 pinned
[community filename index](https://github.com/wowdev/wow-listfile/releases/tag/202612230304).
Only texture names referenced by the Mainline terrain are used for classification.
[Retail DB2](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586) tables in
`vendor/retail/references.zip` supply the outdoor map assignments and world file IDs.
The WDT MAID records specify the tile inputs. Use an existing empty working directory
outside the repository and keep all source assets there.

```text
python scripts/Build-RetailTerrain.py <library> <_retail_> <list.csv> <work>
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

## Journal floors

The 16 added backgrounds cover Windrunner Spire, The Voidspire, March on Quel'Danas,
Altar of Fangs and The Venomous Abyss. Each private floor requires its own unphased
UiMapXMapArt identity and matching build, tile grid and output hash. Each JSON receipt
identifies the [Wago tables](https://wago.tools/db2/UiMapArtTile?build=12.1.7.71586)
and original tile sources. Use the existing preparation script with
`-Instance -MapId 2494,2497,2498,2499,2529,2530,2533,2534,2588,2589,2590,2606,2607,2608,2609,2610`.
Use `-Collect` only for intentional source preparation. Verify floor changes and player
positions in game. Review distribution rights before publication.

## Optional gathering and fishing

View → Map → Retail gathering and fishing imports a local copy of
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
Check the observed expansion skill, availability and actual catches in game. The exact source
build is unknown. A new archive requires review.
