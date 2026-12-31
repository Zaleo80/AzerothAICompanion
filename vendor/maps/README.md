# Map navigation reference

The local selection outlines in `MapSelectionArea.cs` approximate the drawn borders of the bundled
947, 1414 and 1415 artwork. They have no effect on coordinate conversion, routing or observations.

`zone-levels.json` contains suggested questing levels reviewed on 17 December 2026 from the
[Mobalytics Forever zone map](https://mobalytics.gg/wow-forever/guides/zone-map-level-ranges)
(23 November 2026) and [Undying Forever zones](https://undying.app/zones) for Zephras Isle,
Riverglades and Burning Steppes. The latter is provisional. Neither source identifies an exact
client build. Moonglade and Shen'dralas have no listed range. The map tooltip and request-owned
`zoneLevels` lookup share these values. They cannot establish eligibility or progress.

`hierarchy.json` is display-only factual geometry for Forever 1.60.1 build 71139, observed 30 November 2026. Runtime use requires the same imported client key. It is not gameplay strategy or a complete game database. Each source URL and SHA-256 is retained in the manifest; the original `UiMap` and `UiMapAssignment` CSV snapshots are retained alongside it.

Client UiMap parents put cities beside regions. For city → region browsing, preparation selects the same-continent region containing the city center with the greatest city-frame overlap, then the smallest region frame. This display rule currently yields Stormwind → Elwynn, Ironforge → Dun Morogh, Undercity → Tirisfal, Orgrimmar → Durotar, Thunder Bluff → Mulgore and Darnassus → Teldrassil. It does not encode travel advice. Hit regions use client map frames, not exact terrain borders; labeled links disambiguate overlapping frames. World placement uses the world map's per-continent assignments, including their UI subrectangles. Zephras Isle has no matching world assignment in this build and remains selectable through a labeled link without an invented world position.

The catalog retains the original Undying artwork and POIs, except for reviewed artwork replacements in `artwork-overrides.json`. Hillsbrad Foothills uses the unmodified Efficient Games JPEG reviewed on 4 December 2026 against its build-71139 page; the former Undying image has a black patch southeast of Southshore. The replacement has the same 1002×668 frame, and POIs retain their original Undying provenance. Base preparation and offline source download honor these checksum-pinned replacements so regeneration cannot restore the defective image. Five missing maps (Azeroth, both continents, Deadwind Pass and Shen'dralas) also use publicly served client artwork from [Efficient Games](https://efficient.games/wowf/world-map), whose page identifies build 71139. Individual artwork URLs and checksums are in `catalog.json`. Original artwork belongs to Blizzard Entertainment.

The fallback image for The Barrens (1413) uses [Undying's corrected frame](https://undying.app/maps/1413.webp)
retrieved on 26 December 2026. Its northeastern tile contains the coast and
water visible in the exact Forever 1.60.1.71619 client frame. Landmarks outside
the former black tile align with the earlier 1002 × 668 image. The original WebP
is retained with SHA-256 `eab4f5660d3f91d7fcfcc7b69dffc584aa160ee4dd369853e746fa0eb845f375`.
Undying's source build is unknown. The catalog retains the source URL and
the checksum of the JPEG produced by the standard map preparer.

To regenerate after preparing the base catalog, download with `scripts/Download-MapHierarchySources.ps1 -SourceDirectory <temporary-directory>`, set `AZEROTHAICOMPANION_MAP_HIERARCHY_SOURCES` to that directory, then run `python scripts/Prepare-MapHierarchy.py`. This is development tooling only; the portable application uses embedded JPEG/JSON and no network, Python or browser for map browsing. Reverify and update the pinned build before preparing another client's reference.

### Forever flight artwork

`flight-artwork.json` indexes all three taxi map frames in the live
Forever 1.60.1.71619 client. Eastern Kingdoms (1463), Kalimdor (1464)
and Zephras Isle (2665) each have their own 512 × 512 artwork. Their
corresponding world map links use the name, map type and unique physical
map identity from the pinned client tables. The Map version menu offers
Flight map on those three world maps for a matching Forever build.
The preview displays the authored frame without adding taxi stops, routes,
coordinates or access evidence. [OpenMap Flightmap](https://www.curseforge.com/wow/addons/openmap-flightmap)
also distinguishes the standard flight view from its stitched map.

Run `python -B scripts/Prepare-ForeverFlightArtwork.py <source-archive>`
with Pillow to reproduce the frames from the six pinned CSV tables and
three original BLPs. The manifest preserves their exact build, tile
identities and hashes. The original source tables and tile bytes stay in
the release source archive.

Coverage checked against the pinned Forever UiMap table is 57 world and
battleground frames plus these three flight previews. All 60 resolve to
checksum-matched artwork with visible detail. Existing world art retains
its own publisher build, and the separately sourced instance diagrams
are outside this count.

## Retail campaign map versions

Retail 12.1.7.71586 provides the original artwork and map assignments for these campaign floors.
The map bar uses the raid floor. **Map version** and exact location links open the campaign's own map ID.

| Raid floor | Campaign | Retail UI maps |
| --- | --- | --- |
| Firelands and Sulfuron Keep | Dark Iron recruitment | 367 → 1958, 369 → 1959 |
| Molten Core | Dark Iron recruitment | 232 → 1160 |
| Molten Crucible, Onyx Laboratory, Neltharion's Sanctum and Edge of Oblivion | A Flame, Extinguished | 2166 → 2171, 2167 → 2172, 2169 → 2173, 2170 → 2174 |
| Molten Crucible | A Hero's Resolve | 2166 → 2211 |

Firelands terrain uses the native assignments 42177 and 64451. The Sulfuron Keep comparison matches four placed world models across worlds 720 and 2076. The Molten Core scenario uses its own artwork at placement 20966479 in world 1932. The Aberrus raid and campaign place model 4631239 at placements 35526620 and 37657925. The separate A Hero's Resolve instance uses the updated model at placement 44113852 and the original Molten Crucible artwork.

Quest and campaign references are [Firelands](https://www.wowhead.com/quest=53352/firelands), [Molten Core](https://www.wowhead.com/quest=53342/molten-core), [Into the Dark](https://www.wowhead.com/quest=75018/into-the-dark) and [The Power of Temptation](https://www.wowhead.com/quest=77193/the-power-of-temptation). [BtWQuests Dragonflight](https://github.com/Breeni/BtWQuestsDragonflight/blob/217356fc57d744e1258968d3ec05a7efd8a354d2/10.1.0.lua) confirms the quest chain for A Flame, Extinguished.

## Instance atlas

`instance-guides.json` contains reviewed Forever guide links and source instance/physical-map name
aliases for 44 atlas entries. Prepare with `scripts/Prepare-InstanceGuideLinks.ps1 -SourceDirectory
<directory>`; the directory caches reviewed public pages and should be fresh when updating the
observation date. Undying supplies dungeon tactics and current raid notes; Endgame Tools supplies
the earlier raid overviews, and Forever Dungeon Journal supplies The Barrow Deeps and Hyjal Summit.
No tactics text is embedded. Selection and guide display are
local; only activating a guide link opens the browser. Shared names produce a visible list of choices.

`instance-catalog.json` includes 86 floor diagrams and 312 factual boss markers: 69 dungeon floors
and 17 raid floors. Dungeon wings share their physical instance identity where applicable.
Current public Dungeon Journal pages by Exehn supply the dungeon diagrams/positions; they are
publication snapshots observed 4 December 2026, not live sightings. Raid and Blackrock Spire
references retain Forever WoW Map's source build **1.60.1.70938**, with a visible earlier-build
label and current-layout uncertainty. The build 71139 `Map` table verifies physical instance
IDs/types only. It does not certify the older diagrams or establish encounter availability.

Display IDs at or above 1,000,000,000 are private atlas IDs, never game UiMap IDs. Floor coordinates
are diagram-relative. No outdoor projection bounds or player-position transform is provided.
These maps are excluded from strategic/navigation map catalogues and native terrain routing.
Changing floors, selecting a boss, following an already-observed instance identity and source
display are local operations. No addon change, new capture, inference or completion is involved.

Regenerate with `scripts/Download-InstanceMapSources.ps1 -SourceDirectory <directory>`, then
`python scripts/Prepare-InstanceMaps.py <directory>` (development Pillow 12.0.0). The downloader
uses the original public publishers only. Source URLs/SHA-256, observation date and missing
coverage are retained in `instance-sources.json`; runtime loads embedded files offline.
The reserve atlas includes Shadowfang Keep's Lower Observatory, Upper Observatory,
Lord Godfrey's Chamber and The Wall Walk. Each frame uses twelve original
Forever 1.60.1.71619 tiles matched byte for byte to
[Forever Dungeon Routes v1.7.3](https://github.com/Checkov23/ForeverDungeonRoutes/tree/9e8f3b382160c4a702b3152ed41575167cf05c3f).
The add-on supplies the grid order, display names and crop. The original client
tile IDs and hashes are retained in the source manifest. The addon floor IDs
are private, and these images carry no new encounter positions.
After regenerating the base catalogue, run
`python -B scripts/Prepare-ForeverNativeInstanceFloors.py <pinned-source-zip> <Map.csv> <native-tile-directory>`.

`native-instance-floors.json` adds **Prismatic Talus** as the second floor of
The Shaper's Terrace. [OpenMap v0.8.9](https://www.curseforge.com/wow/addons/openmap/files/9606381)
corroborates the floor order. The WDT and ADT bind the cave model to the
dungeon and its native Prismatic Talus name set. Seven original minimap
tiles show the interior. Eleven verified Forever 1.60.1.71619 material
textures show the entrance from its original model geometry, supplying 4,841
previously unpainted silhouette pixels. The image covers 97.2% of the reviewed
model silhouette. The floor retains its private display ID and can supplement
either offline atlas when the matching dungeon lacks that floor.

Reproduce the image with
`python -B scripts/Prepare-ForeverNativeModelFloor.py <native-source-directory> <Map.csv> --exterior-materials <material-directory>`.
Keep the two pinned table exports beside the native source directory.

The main floor of The Shaper's Terrace includes a partial interior preview of
[Regrowth Vestibule](https://www.icy-veins.com/wow-forever/shapers-terrace-quests).
The native placement belongs to instance 3001 and names the room in the client
model table. Two original map tiles and the model's original base textures
cover 83.8% of the reviewed silhouette. The material pass adds 230 pixels.
[OpenMap's pinned layout](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/CaveMinimap.lua#L239)
lists the same two tile IDs.
Prepare the preview with the cave archive producer and
`--regrowth-source <native-source-directory>`. The eight pinned model, placement,
and tile inputs use their file IDs with a `.bin` extension. The nineteen pinned
material textures use their file IDs with a `.blp` extension.

The main floor also has six detail previews tied to separate placements in
the Forever client. OpenMap's pinned layout positions the original tiles for
The Hidden Wash, Roguefeather Den and Fungal Rock. The original model textures
supplement the previews for Maker's Perch and the Tribunal of Ages, Terrace
Overlook, and Hall of Repose. Those three previews remain marked partial.
[ForeverBase's dungeon map](https://foreverbase.org/en/db/instance/the-shapers-terrace/)
corroborates the layout and the major room names.

Pass `--terrace-rooms-source <native-source-directory>` alongside
`--openmap-minimap <pinned-layout-file>` to regenerate the six previews with
the cave archive. `scripts/ForeverTerraceRoomSources.json` pins the inputs,
placements and output hashes for each room. Keep the model and placement inputs
as numbered `.bin` files and the material textures as numbered `.blp` files.
When `--regrowth-source` is provided, the producer reads the shared material
textures from that directory.

The Forever 1.60.1.71619 approach archive includes **The Hidden Wash** artwork.
[Smooth Map Assets](https://www.curseforge.com/wow/addons/smooth-map-assets/files/10690970)
identifies the placement. The client WDT, object ADT and model name set identify the cave;
the original interior tile covers 96.4% of the reviewed silhouette. The same preview is
available on the Thousand Needles and Feralas maps, whose coordinate frames both contain
the placement. The source receipt lists the original file IDs and hashes.

The Wetlands map offers two more **Dun Algaz** passage previews. Native object
placements verify their different positions and orientations; both anchors belong to
Dun Algaz in the terrain tables. The lower and middle passages use original Forever
tiles and cover 99.5% and 95.2% of their reviewed silhouettes respectively. The middle
passage moves one tile up by one source pixel to register it to its original group
outline. Smooth Map Assets lists the same two placement IDs.

Elwynn Forest offers two artwork previews for the revised
[Northshire Abbey](https://azeroth.wiki/forever/map/elwynn-forest/northshire-abbey).
The Forever 1.60.1.71619 object placement and terrain anchor bind the eleven original
tiles to the abbey in Northshire Valley. The main hall and wings cover 93.8% of
their reviewed model silhouette. The tower preview covers 94.4% and is marked
partial because one of its original room tiles supplies only part of that room.
Only the pixels within the native room silhouette from that tile are used.

The Forever 1.60.1.71619 approach archive includes Booty Bay's
[Old Port Authority](https://www.wow-professions.com/forever/npc/kelsey-yance) and
[Salty Sailor Tavern](https://azeroth.wiki/forever/quests/talk-of-the-town),+plus the [Farholde Keep](https://azeroth.wiki/forever/quests/news-to-farholde)
oratory and library and the
[Farholde Blacksmith](https://zephras.com/forever/enUS/npc/259250/).
The original client tiles cover 94.5%, 93.5%, 94.8% and 97.5% of the reviewed
silhouettes respectively. The tavern and the keep are marked partial where
the original tiles cover only part of a room. Both Booty Bay previews share
one native placement with separate, verified room groups.

Blackmaw Hold displays all six distinct published diagrams. On 28 December
2026 the sixth Dungeon Journal image matched the Leatrix Maps 1.60.47-forever
diagram for Depths of Forbidden Magic, the last floor. The six visible images
matched the corresponding Leatrix floor order. The journal's seventh URL still
returned HTTP 404. Routes for DungeonJournal reports the duplicate Blackmaw
Grove level in its seven-level journal listing. The original source receipt
retains that unavailable URL.
[Dungeon Journal](https://foreverjournal.pro/dungeon/blackmaw-hold),
[Leatrix Maps](https://www.curseforge.com/wow/addons/leatrix-maps/files/10508085),
[Routes for DungeonJournal](https://www.curseforge.com/wow/addons/routes-for-dungeonjournal/files/10023722).

**Map version → Client floor artwork** opens the selected Lower Blackrock
Spire floor from the original Forever 1.60.1.71619 tiles. All six 1002 × 668
views use the complete twelve-tile grids published by Forever Dungeon
Routes. The 72 textures match the add-on copies byte for byte. The preview
keeps the active instance selection and the atlas supplies its own encounter
markers. Run `python -B scripts/Prepare-ForeverLowerSpireArtwork.py <pinned-source-zip> <Map.csv> <native-tile-directory> <dungeon-sections.zip>`
after preparing the other dungeon sections. The native source directory
retains the exact client texture receipt.
[Forever Dungeon Routes floor placements](https://github.com/Checkov23/ForeverDungeonRoutes/blob/9e8f3b382160c4a702b3152ed41575167cf05c3f/ForeverDungeonRoutes/Data/Floors.lua).

The same selector offers **Client floor artwork** on the Upper Blackrock
Spire **Blackrock Stadium** floor. The seventh original grid depicts Blackrock
Stadium, Hall of Blackhand, the Furnace and Spire Throne. Its twelve textures
match the pinned add-on copies and the exact Forever 1.60.1.71619 downloads.
Run the same producer with `--stadium-tiles <reviewed-stadium-directory>` to
include this view. The upper wing keeps its own minimap floors and selection.
[Forever Dungeon Routes upper floor sequence](https://github.com/Checkov23/ForeverDungeonRoutes/blob/9e8f3b382160c4a702b3152ed41575167cf05c3f/ForeverDungeonRoutes/Data/Dungeons.lua).

**Client floor artwork** also opens the exact Forever Wailing Caverns
interior, including the rebuilt passages in the east. Forever 1.60.1.71619
WDT 791429 places root 7952328 (model 21066). Its 50 original minimap tiles
cover all 23 interior groups and 98.7% of the combined model silhouette.
Forever Dungeon Routes 1.8.2 lists the same 47 visible tiles. The remaining
three tiles are transparent. The existing atlas and its boss markers retain
their own frame.

Run `python -B scripts/Prepare-ForeverWailingCavernsArtwork.py <native-source-directory> <exact-csv-directory> <dungeon-sections.zip> <output.zip>`
after preparing the other dungeon sections. The source directory retains
`client-interior-review.json`, the pinned `Minimaps-1.8.2.lua`, and the
original WDT, model and tile payloads.
[Forever Dungeon Routes 1.8.2](https://github.com/Checkov23/ForeverDungeonRoutes/blob/27f74e296dd2c2c72550a8aa7b0b1d1288dc7a2a/ForeverDungeonRoutes/Data/Minimaps.lua).

The source receipt records missing boss positions and unpublished raid maps.

The 26 December 2026 review matched The Barrow Deeps (3052) and Hyjal Summit
(2981) against the live 1.60.1.71619 Map table. The raid-floor IDs in
[Forever Dungeon Routes](https://github.com/Checkov23/ForeverDungeonRoutes/tree/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe/ForeverDungeonRoutes/Data)
are private to that add-on. Its native minimap placement tables and
[MapUtils 1.10.33 Forever](https://www.curseforge.com/wow/addons/maputils/files/10209073)
identified candidate textures. The locally cached client lacked readable copies
for complete raid frames during that review.

`raid-diagrams.json` supplies one Barrow Deeps overview and four Hyjal Summit
diagrams from the original GPL-licensed drawings in
[Forever Dungeon Routes v1.7.3](https://github.com/Checkov23/ForeverDungeonRoutes/tree/9e8f3b382160c4a702b3152ed41575167cf05c3f).
The add-on does not declare the exact source game build for the drawings. The
live Forever table verifies the raid identities. It supplies no diagram-to-game
coordinate transform. The add-on's private floor identifiers stay out of the
companion's client map IDs. The diagrams fill gaps in the active Forever instance
atlas. The two outdoor entrance markers are in `raid-entrances.json`.

The main floors of **The Drowned City** and **Krol'dok Stronghold** offer
**Map version → Client floor artwork**. All 24 and 12 source textures
respectively match the original Forever 1.60.1.71619 terrain grids. The
crops use named city and fortress terrain chunks, with nearby context. The
previews attach to the existing Level 1 entries and preserve the atlas
marker frames. Reproduce the views with
`python -B scripts/Prepare-ForeverDungeonExteriors.py <maputils-zip> <drowned-city-source> <kroldok-source> <table-directory> <dungeon-sections.zip>`.
The source directories retain the exact-build tiles, ADTs and crop receipts.
[MapUtils 1.10.49 Forever](https://www.curseforge.com/wow/addons/maputils/files/10292604),
[The Drowned City](https://www.method.gg/wow-forever/dungeons/the-drowned-city),
[Krol'dok Stronghold](https://www.warcrafttavern.com/forever/guides/kroldok-stronghold).

**The Shaper's Terrace — Level 1** also offers **Client floor artwork**.
All 12 tiles in the pinned MapUtils layout match every occupied cell in
the Forever 1.60.1.71619 terrain index. The preview fits all 2,304 named
terrain chunks, from the summit domes to the southern paths. Three indexed
tiles outside the named area and four unindexed edge cells fall outside
that crop. The atlas and its marker positions retain their own frame.
Pass `--shapers-terrace-source <native-source-directory>` to the same
producer. The directory retains the `shapers-terrace-crop-receipt.json`
receipt and the exact-build WDT, tiles and ADTs.
[The Shaper's Terrace terrain and landmarks](https://foreverbase.org/en/db/instance/the-shapers-terrace/).

**Zul'Farrak — Level 1** offers the native city terrain in **Client floor
artwork**. The verified MapUtils layout covers all 21 cells of world 209
in Forever 1.60.1.71619. The preview uses the independently published
dungeon viewport for the city and its entrance path, retaining the native
terrain proportions. The atlas and its markers keep their original frame.
Pass `--zul-farrak-source <native-source-directory>` to the same producer.
Keep the `zulfarrak-crop-receipt.json` receipt, original terrain inputs and
the pinned add-on's `Floors.lua` as `ForeverDungeonRoutes-Floors.lua`.
[Forever Dungeon Routes floor viewport](https://github.com/Checkov23/ForeverDungeonRoutes/blob/c5361eb66dfa9d8ac83e361fbfa909a47419dfd6/ForeverDungeonRoutes/Data/Floors.lua),
[Zul'Farrak in Forever](https://www.wowhead.com/forever/guide/zulfarrak-dungeon-overview-location-rewards).

Blackmaw Hold offers **Client floor artwork** on Level 1 and Level 2.
The surface uses the complete 25-tile grid from Forever 1.60.1.71619
WDT 7011642. Nine published MapUtils positions establish the grid origin.
The crop covers 614 named terrain chunks and their immediate surroundings.
The Festering Grotto producer verifies 16 original textures and paints
the seven reviewed interior model groups. It shows the two groups omitted
from the older fragment and covers 98.0% of their combined model
silhouette. The connector uses the original texture clipped to its
verified outline. Both previews preserve the atlas marker frames.

Run `python -B scripts/Prepare-ForeverBlackmawArtwork.py <maputils-zip> <native-source-directory> <table-directory> <dungeon-sections.zip> <output.zip>`.
The source directory retains `blackmaw-artwork-input.json` and the
original WDT, terrain, models and texture payloads.
[MapUtils 1.10.100 Forever](https://www.curseforge.com/wow/addons/maputils/files/10708285).

Alcaz Prison offers **Client floor artwork** on Level 1 and Level 2.
Forever 1.60.1.71619 places the prison model in physical map 2994.
The two previews use the original textures for 21 prison groups and
nine Maximum Security groups, named in the native model area table.
The images cover 95.6% and 96.5% of the respective model silhouettes.
One Level 1 texture uses a verified six-pixel horizontal and one-pixel
vertical alignment correction. The atlas retains its own marker frames.

Run `python -B scripts/Prepare-ForeverAlcazArtwork.py <maputils-zip> <native-source-directory> <table-directory> <dungeon-sections.zip> <output.zip>`.
The source directory retains the `alcaz-placement-proof.json`,
`alcaz-model-group-proof.json` and `alcaz-native-verified-images.json`
receipts alongside the original native files.
[MapUtils 1.10.100 Forever](https://www.curseforge.com/wow/addons/maputils/files/10708285).

Alterac Mountains and City of Dalaran offer **The Underbelly** in **Interior fragments**.
The outdoor and dungeon placements use the same model, transform and named
groups. The receipt pins the outdoor placement and its own WDT and ADT hashes.
The preview keeps the 15 positioned native tiles from
[Forever Simple World Map 0.89.0](https://www.curseforge.com/wow/addons/forever-simple-world-map/files/10649678).
It uses the original opaque floor geometry and 21 material textures from
Forever 1.60.1.71619 to fill 108,058 missing or white-fill pixels within the
reviewed interior silhouette. Where the source model contributes no floor
texture, the preview retains the original tiles. The manifest includes the
material file IDs, SHA-256 digests and exact-build download URL template.

Reproduce the update with
`python -B scripts/Prepare-ForeverUnderbellyArtwork.py <CascLib> <Forever-installation> <table-directory> <forever-world-map-zip> <material-directory> <cave-art.zip> <output.zip>`.

Hyjal Summit offers **Client floor artwork** for the summit, The Undergrove
and Dreambound Pinnacle. **Interior fragments → Emerald Antechamber** shows
the verified part of The Rootspire. The original Forever 1.60.1.71619 textures
are previewed on the four existing raid floors. The preview has no marker
transform. Its 45 surface tiles match the raid's exact WDT grid. The 49
interior tiles belong to two verified models placed in that same raid.
The manifest records the individual texture hashes and client placement
evidence. The download URL for a recorded texture is
`https://wago.tools/api/casc/<fileId>?version=1.60.1.71619`.

**The Rootspire · Entrance and descent**, also under **Interior fragments**
on the Rootspire floor, adds the circular platform and lower passage to
the native art. The placed Rootspire model links group 79893 to group
83696 and then to Emerald Antechamber group 79722 through two verified
portals. The cutaway uses 12 original materials and crops the lower
passage at the height of its portal. Both panels use the same scale.
The separate Emerald Antechamber preview and the raid diagram are also
available from this floor.
[Hyjal Summit and the Rootspire descent](https://www.warcrafttavern.com/forever/guides/hyjal-summit).

**Hyjal Caverns · Connecting passages** opens on The Undergrove floor.
The exact group 79720 connects the Burial Chamber to the adjoining
underground passage through two native model portals. Its 33 opaque
materials show the bridge and passages from the original client model.
The source snapshot retains group file 7385537 and the pinned
`undergrove-caverns-sources.json` texture hashes.

[MapUtils 1.10.49 Forever](https://www.curseforge.com/wow/addons/maputils/files/10292604)
supplies the reviewed tile placements. The surface crops use bounds from
[Mapsterpiece 0.32.8](https://www.curseforge.com/wow/addons/mapsterpiece/files/10684529).
Reproduce the views with
`python -B scripts/Prepare-ForeverHyjalSummitArtwork.py <maputils-zip> <mapsterpiece-zip> <native-source-directory> <table-directory> <dungeon-sections.zip>`.

`native-raid-floors.json` supplies the two lower Barrow Deeps floors,
**Vor'danaar Prison** and **The Shadow Expanse**, alongside the existing
overview. The images use all 45 tiles in the
[Forever Dungeon Routes floor placements](https://github.com/Checkov23/ForeverDungeonRoutes/blob/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe/ForeverDungeonRoutes/Data/Minimaps.lua).
Forever 1.60.1.71619 ties those tiles to the WMO placed inside the raid.
The published 1.8.2 release uses the same 18 prison and 27 expanse placements.
The renderer fits each complete painted footprint to the canvas, including
the Vault of Chains on The Shadow Expanse floor. It keeps north and the
original tile placements relative to one another.
The images carry stable private atlas IDs. Verified group and area names
help follow an already observed room without creating player coordinates.
The source manifest records the World Map Object and the pinned source
archive. Reproduce the images with
`python -B scripts/Prepare-ForeverNativeRaidFloors.py <pinned-source-zip> <native-source-directory> <Map.csv> <table-directory>`.

The Barrow Deeps main floor offers **Map version → Client floor artwork**.
The view uses all 64 published main-floor tile placements and 25 verified
groups of the placed client model. The same floor retains the original atlas
diagram and its own marker coordinates. The preview has no marker transform.
[Forever Dungeon Routes 1.8.2](https://www.curseforge.com/wow/addons/forever-dungeon-routes/files/10659727)
supplies the tile placement data. Reproduce the preview by passing that
release archive and the main-floor source directory to the same producer
with `--main-floor-preview <dungeon-sections.zip>`. The source directory
retains `native-main-receipt.json` and the exact Forever client files.

Run `scripts/Prepare-ForeverRaidDiagrams.py <pinned-source-zip> <Map.csv>` to
reproduce the JPEGs. The script selects the five explicitly GPL-licensed
textures, crops their published content rectangle and preserves the full
diagram proportions. Keep the corresponding source archive with the release
sources and retain the GPL and credits in `forever-dungeon-routes`.

`native-spire-floors.json` supplies **Dragonspire Hall**, **Hall of Binding**
and **Blackrock Stadium** as a separate Upper Blackrock Spire wing of physical
map 229. It uses 31 client tiles from Forever 1.60.1.71619 and their
[published floor placement](https://github.com/Checkov23/ForeverDungeonRoutes/blob/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe/ForeverDungeonRoutes/Data/Minimaps.lua).
The world model, its group identities and room names are verified from the
client. The fallback atlas also offers the earlier overview and its
separately sourced boss markers. A room name shared by the two wings leaves
the current floor selection in place until other evidence is available.
Reproduce the JPEGs with
`python -B scripts/Prepare-ForeverNativeSpireFloors.py <pinned-source-zip> <native-source-directory> <Map.csv>`.
