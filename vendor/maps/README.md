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

To regenerate after preparing the base catalog, download with `scripts/Download-MapHierarchySources.ps1 -SourceDirectory <temporary-directory>`, set `AZEROTHAICOMPANION_MAP_HIERARCHY_SOURCES` to that directory, then run `python scripts/Prepare-MapHierarchy.py`. This is development tooling only; the portable application uses embedded JPEG/JSON and no network, Python or browser for map browsing. Reverify and update the pinned build before preparing another client's reference.

## Instance atlas

`instance-guides.json` contains reviewed Forever guide links and source instance/physical-map name
aliases for 42 atlas entries. Prepare with `scripts/Prepare-InstanceGuideLinks.ps1 -SourceDirectory
<directory>`; the directory caches reviewed public pages and should be fresh when updating the
observation date. Undying supplies dungeon tactics and current raid notes; Endgame Tools supplies
the remaining Forever raid overviews. No tactics text is embedded. Selection and guide display are
local; only activating a guide link opens the browser. Shared names produce a visible list of choices.

`instance-catalog.json` adds 82 floor diagrams and 312 factual boss markers: 65 dungeon floors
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
Missing Shadowfang Keep floor 4 and Blackmaw Hold floor 7 images are omitted. Lower Blackrock
Spire uses the explicitly dated Blackrock Spire atlas. Missing boss positions remain listed as
unavailable, never placed at an invented point. New raids without published maps are not fabricated.
