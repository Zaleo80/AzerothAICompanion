# Retail data sources for AzerothAICompanion

22 December 2026 • Retail Mainline and Forever • Research only

For subsequent implementation and limits, see [ADR 0128](adr/0128-retail-and-forever.md).

## Decision

Start with build-specific Wago DB2 exports for Retail maps, flights and encounters. Evaluate Mapzeroth Modern for conditional transport links and entrances. Use public game observations to resolve the player's actual phase, unlocks and current objectives. Keep the existing Forever sources behind their own product key. A fallback from Retail to Forever would introduce plausible but incorrect locations.

The strongest result is a cross-source match from an outdoor entrance to a private encounter marker. The largest remaining gaps are verified walkable paths, distributable images and populated catch samples. The following measurements support an internal prototype. They do not establish production readiness. See the [two-product feasibility study](retail-forever-feasibility.md) for application changes and estimates.

## Coverage of the seven existing components

| Component | Current Forever basis | Retail recommendation | Evidence and gap |
|---|---|---|---|
| Map tables | Wago UiMap and UiMapAssignment | Same provider, Retail build, phase-aware transform selection | Strong candidate. 1,974 UI maps and 22,814 assignment rows. Multiple possible transforms need handling |
| Flight catalogue | Forever Quest Log and Forever WoW Map | Wago TaxiNodes and TaxiPath with LibTaxiData as a cross-check | 4,561 records with matching endpoints. Public connections cannot prove personal access or prices |
| Instance atlas | Forever WoW Map and Forever Dungeon Journal | Wago journal, floor and map-art tables plus observed encounters | 1,118 distinct encounters with a usable metadata join. Missing images, room polygons and manual validation |
| Terrain and transport | Shortest Path Forever | Mapzeroth Modern first, FarstriderLib Data second | Conditional links and travel graph available. No equivalent verified terrain grid established |
| Zone POIs | Forever-specific map pages and references | Wago AreaPOI, map observations and reviewed Mapzeroth towns | 3,946 raw records. Conditional events, services and gathering need separate evidence |
| World artwork | Undying and Efficient Games | Wago art metadata and a licensed image source | 1,946 maps link to tile and style metadata. Four sample JPEG headers succeeded. Artwork reuse remains unresolved |
| Fishing catalogue | The Salty Bobber Forever | Monitor its separate Retail publication | Empty on inspection. Pool locations and guide recommendations cannot substitute for measured catches |

Baseline sources are documented in [third-party notices](../THIRD-PARTY-NOTICES.md#L58) and [ReferenceAssetUpdater](../src/AzerothAICompanion.Bridge/ReferenceAssetUpdater.cs#L37). These choices apply to Retail only. Preserve existing Forever inputs and attribution.

## Reproducible example — Windrunner Spire

| Layer | Matched evidence |
|---|---|
| Outdoor entrance | [Mapzeroth Nodes_EK](https://github.com/tr0tsky0/Mapzeroth/blob/ac3786e076f24b30cb0216fbc79935124c3a2fc2/Data/Modern/Nodes_EK.lua) identifies journal instance 1299 on Eversong Woods UI map 2395 at 35.48%, 78.83% |
| Instance identity | [JournalInstance](https://wago.tools/db2/JournalInstance/csv?build=12.1.7.71586) links 1299 to game map 2805, Windrunner Spire |
| Indoor map | [UiMap](https://wago.tools/db2/UiMap/csv?build=12.1.7.71586) lists 2494 under 2395. [UiMapAssignment](https://wago.tools/db2/UiMapAssignment/csv?build=12.1.7.71586) associates 2494 with 2805 |
| Encounter | [JournalEncounter](https://wago.tools/db2/JournalEncounter/csv?build=12.1.7.71586) links Emberdawn 2655 to 1299. [JournalEncounterXMapLoc](https://wago.tools/db2/JournalEncounterXMapLoc/csv?build=12.1.7.71586) places it on 2494 at approximately 83.16%, 50.75% |
| Artwork reference | [UiMapXMapArt](https://wago.tools/db2/UiMapXMapArt/csv?build=12.1.7.71586) associates 2494 with art ID 2005 and phase field 0 |

The independent IDs join without matching by name. This validates the identity chain only. The outdoor marker comes from a community file whose exact game build is unspecified. Compare it with the current client before use. The indoor point must remain on its own floor. No route, quest relationship, eligibility or completion can be inferred from this join.

For the first test, check the entrance and the encounter against the displayed client map manually. Test an unrelated floor, a conflicting art hash and a character lacking travel access. Require suppression of each invalid marker or leg. Keep this example as a test case only. The production join must be generic.

## What the public tables actually contain

The sample uses Retail **12.1.7.71586**, matching the inspected [Mainline UI revision](https://github.com/Gethe/wow-ui-source/tree/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated) and [LibTaxiData live profile](https://github.com/Azeroth-Pilot-Reloaded/LibTaxiData/blob/22e28037d4e3c669a1699d83f4ddfe7a66a4ba83/Data/ClientProfiles.lua). Public CSV responses were read in memory and parsed with PowerShell ConvertFrom-Csv. The main table survey used an 8 MiB per-response limit. The build was requested in the URL. No installed game build was examined. Counts are snapshot measurements, not hardcoded release thresholds. Retain dated originals and hashes before any future import.

### Map transforms and pictures

* Applying the full-rectangle and positive-extent predicates from [PublicMapUpdates.Frames](../src/AzerothAICompanion.Core/PublicMapUpdates.cs#L115) produced 22,692 rows across 1,938 UI maps. Deduplicating by UI map, game map and four horizontal bounds left 2,049 combinations. **98 UI map IDs had multiple combinations** using the exported CSV values. The existing first-row selection loses alternatives. Resolve with the observed game map, area and relevant world context. If still ambiguous, keep local markers only.
* Join UiMapXMapArt (1,979 rows) to UiMap, [UiMapArt](https://wago.tools/db2/UiMapArt/csv?build=12.1.7.71586), [UiMapArtTile](https://wago.tools/db2/UiMapArtTile/csv?build=12.1.7.71586) (68,534 rows) and [UiMapArtStyleLayer](https://wago.tools/db2/UiMapArtStyleLayer/csv?build=12.1.7.71586) (9 rows). Count distinct UI maps with at least one tile and matching style. Result **1,946**, leaving 28 outside that join. A match does not prove complete tiles, current phase, correct orientation or permission to copy images.
* [UiMapGroupMember](https://wago.tools/db2/UiMapGroupMember/csv?build=12.1.7.71586) provides 842 rows with group and floor fields. Use additional [WorldMapOverlay](https://wago.tools/db2/WorldMapOverlay/csv?build=12.1.7.71586) metadata only when applicable. Never infer player exploration from an overlay.
* Tested the [documented community JPEG pattern](https://github.com/eXPeRi91/playermap#legion-735-notes) by HTTP HEAD only using candidate [AreaTable](https://wago.tools/db2/AreaTable/csv?build=12.1.7.71586) IDs. [Harandar](https://wow.zamimg.com/images/wow/maps/enus/original/15355-0.jpg), [Eversong Woods](https://wow.zamimg.com/images/wow/maps/enus/original/15968-0.jpg), [Murder Row](https://wow.zamimg.com/images/wow/maps/enus/original/16091-0.jpg) and [Windrunner Spire](https://wow.zamimg.com/images/wow/maps/enus/original/15808-0.jpg) returned HTTP 200 with image/jpeg. Candidate 16648-0 for Voidstorm returned 404. The suffix cannot be assumed to match a DB2 phase or floor. No pixels were inspected or bundled. Require a permitted source, landmark registration and per-floor hash before enabling artwork.
* [PublicReferenceAssets](../src/AzerothAICompanion.Core/PublicReferenceAssets.cs#L38) limits one manifest to 200 maps and 400 sources. Start with a bounded region. Design regional packages with aggregate limits before scaling. Avoid new unbounded downloads or simply raising the limits.

### Flights, travel and ground paths

* [TaxiNodes](https://wago.tools/db2/TaxiNodes/csv?build=12.1.7.71586) supplied 1,485 rows. Of 8,782 [TaxiPath](https://wago.tools/db2/TaxiPath/csv?build=12.1.7.71586) rows, 4,221 had at least one zero endpoint. All remaining 4,561 matched both node IDs. Do not expose zero endpoints as routes. A valid join is only the first filter.
* [LibTaxiData Retail](https://github.com/Azeroth-Pilot-Reloaded/LibTaxiData/tree/22e28037d4e3c669a1699d83f4ddfe7a66a4ba83/Data/retail) reports 1,014 included nodes and 471 excluded. Its generated TaxiPaths file contains 4,045 from/to records. Reconcile this smaller set against raw DB2 and character conditions before accepting connections. Both derive from Wago. They are not independent game observations. Keep base cost, estimates, confirmed access and exact-build observed fare separate.
* [Mapzeroth Modern](https://github.com/tr0tsky0/Mapzeroth/tree/ac3786e076f24b30cb0216fbc79935124c3a2fc2/Data/Modern) is the strongest transport lead. Its [Edges file](https://github.com/tr0tsky0/Mapzeroth/blob/ac3786e076f24b30cb0216fbc79935124c3a2fc2/Data/Modern/Edges.lua) yielded 335 literal rows starting with from, to and method fields. They include 204 portal, 74 walk, 30 taxi, 10 ship, 10 phase-switch, 4 zeppelin, 2 sleigh and 1 tram entries. These are source records, not validated player journeys. Preserve direction, faction, requirements and phase. A phase switch must never silently change player state.
* The Modern folder separates manually maintained nodes, generated geometry, movement assumptions, settlements, abilities and instances. Review only declarative travel facts. The movement model assumes capabilities such as a mount. Derive these from the actual character instead. Reject unknown constraints. Verify walkable bends, blocked passages, vertical separation and flight restrictions before drawing. Never import action buttons or execute downloaded code.
* [FarstriderLib Data](https://www.curseforge.com/wow/addons/farstriderlib-data) publishes Retail waypoint graphs separately from [the engine](https://github.com/Deathwing/FarstriderLib). Compare connectivity on the same fixtures if the first candidate falls short. [PeaversGetThereData](https://github.com/peavers-warcraft/PeaversGetThereData/tree/db7c64be45a66c4a807ab52f3b3c3af123dab963/src/Data) provides another comparison for entrances and transport. Its [listing](https://www.curseforge.com/wow/addons/peaversgettheredata) reserves all rights. Do not bundle it without permission.

### Encounters, POIs and current objectives

* The journal contains 216 instances, 1,161 encounters and 1,139 location rows. Join each location to a known encounter, its parent instance and a UI map with the art and style match above. Require both normalized coordinates strictly between 0 and 1 for this conservative count. **1,132 rows representing 1,118 unique encounter IDs** passed. Keep alternate locations separate. Evaluate difficulty, conditions, map group, source age and correct floor before display. The seven unmatched rows need investigation. No room polygon is implied.
* [Mythic Dungeon Tools](https://github.com/Nnoggie/MythicDungeonTools/tree/7e6802fd3befc7d94a17c6c0b6dc99393b9d0fc2/Midnight) contains dedicated dungeon files and textures. Evaluate as a limited secondary reference. Do not assume raid coverage or copy textures under the repository code license.
* [AreaPOI](https://wago.tools/db2/AreaPOI/csv?build=12.1.7.71586) includes positions, flags and conditions. Validate runtime visibility with [AreaPoiInfo](https://github.com/Gethe/wow-ui-source/blob/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated/AreaPoiInfoDocumentation.lua). Check [QuestLog](https://github.com/Gethe/wow-ui-source/blob/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated/QuestLogDocumentation.lua) and [EncounterJournal](https://github.com/Gethe/wow-ui-source/blob/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated/EncounterJournalDocumentation.lua) for available quest objectives, entrance and encounter reads. These declarations require in-game verification. Use only unrestricted observations. Preserve search and citation requirements for researched markers.
* [GatherMate2_Data Retail](https://github.com/Nevcairiel/GatherMate2_Data/tree/a4a6effebc51f695e3d6c82d5a220a0195fc1235/retail) has separate mining, herb and fishing node files. Its [distribution terms](https://www.curseforge.com/wow/addons/gathermate2_data) and [HandyNotes plugin license](https://github.com/zarillion/handynotes-plugins/blob/4e1f9662833941d24ddfc21ea6f53cb1bd484091/LICENSE) reserve rights. Treat as research leads only. A node ID cannot prove a profession, rank, active spawn or safe access.

### Fishing and item research

* [The Salty Bobber Retail](https://thesaltybobber.com/retail/where-to-fish/) has a dedicated [Retail JSON feed](https://thesaltybobber.com/data/catch-tables-retail.json). The inspected publication dated 2026-12-16 returned zero zones and zero catches. The [existing parser](../src/AzerothAICompanion.Core/FishingReferences.cs#L19) correctly rejects empty catalogues. Mark unavailable and retain the same-product fallback if one exists. Recheck only during authorized revision checks. Do not import Forever catches or send player logs. The [Retail guide](https://thesaltybobber.com/retail/fish/) may inform separately cited research.
* A [Wowhead item tooltip sample](https://nether.wowhead.com/tooltip/item/6948?dataEnv=1&locale=0) returned Hearthstone JSON. A shared item cannot verify edition or patch. Direct requests to the [item page](https://www.wowhead.com/item=6948) and [quest page](https://www.wowhead.com/quest=783) returned HTTP 403 in this environment. No bypass attempted. Keep Wowhead as a research source through the existing authorized search flow. Verify an edition-specific item and quest with citations before enabling a Retail resolver.

## Release criteria

1. Keep edition, source version, observed build, input URL, retrieval time, original bytes, hashes and license for each approved input. Use a separate source registry and immutable generation per product. Preserve unknown source builds. Do not poll every CSV at startup.
2. Verify rights for each input before shipping. [Mapzeroth's MIT license](https://github.com/tr0tsky0/Mapzeroth/blob/ac3786e076f24b30cb0216fbc79935124c3a2fc2/LICENSE) and [LibTaxiData's GPL license](https://github.com/Azeroth-Pilot-Reloaded/LibTaxiData/blob/22e28037d4e3c669a1699d83f4ddfe7a66a4ba83/LICENSE) require individual review of included upstream material. No general redistribution permission was established for Wago exports, Blizzard artwork or Wowhead assets. The [Blizzard Developer API terms](https://www.blizzard.com/en-gb/legal/a2989b50-5f16-43b1-abec-2ae17cc09dd6/blizzard-developer-api-terms-of-use) apply separately if that service is considered.
3. Use a reviewed, bounded managed reader for data only. Test missing and wrong-build data, duplicate map IDs across products, unknown player conditions, corrupt images and rollback. Preserve original evidence, read-only collection and current inference limits.
4. Require manual evidence for one external journey, a blocked transport, a phased location and a floor transition. Verify sourced walking geometry and artwork independently. If either fails, withhold that feature from the pilot. Changing the seven-component release requirement needs an explicit product decision.

No player data, client installation, credentials, game interaction or model calls through the application were used. No data packages, downloaded code or images were installed or added to the project.
