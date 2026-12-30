# Third-party notices

## Retail references

The embedded `vendor/retail/references.zip` contains World of Warcraft DB2 exports for
12.1.7.71586 from [Wago Tools](https://wago.tools/db2/UiMap?build=12.1.7.71586).
World of Warcraft game data and artwork belong to their respective rights holders.
The archive manifest records each source URL, retrieval time and SHA-256 digest.
Retail base level ranges use [ContentTuning](https://wago.tools/db2/ContentTuning/csv?build=12.1.7.71586)
with UiMap and, for unique full-map areas, UiMapAssignment and AreaTable.
Named subareas and map search regions use the same build of
[AreaTable](https://wago.tools/db2/AreaTable/csv?build=12.1.7.71586),
[WorldMapOverlay](https://wago.tools/db2/WorldMapOverlay/csv?build=12.1.7.71586),
[UiMapArt](https://wago.tools/db2/UiMapArt/csv?build=12.1.7.71586) and
[UiMapArtStyleLayer](https://wago.tools/db2/UiMapArtStyleLayer/csv?build=12.1.7.71586).
Review redistribution permissions before external distribution. Retail flight maps use
Blizzard Entertainment artwork from [Wago Tools](https://wago.tools/db2/UiMapArtTile?build=12.1.7.71586)
and [Wowhead](https://www.wowhead.com/). Each image in `vendor/retail/flight-maps` has
a source manifest. The community JPEG publisher build is unknown. The manifest build
identifies the matching Retail coordinate and art tables. Additional world map artwork
and catch samples from The Salty Bobber are separate downloads.

Additional Retail journal artwork in `vendor/retail/instance-maps` uses Wago Tools
base tiles for the same Blizzard build. The `vendor/retail/map-art` archives contain
Blizzard Entertainment map backgrounds assembled from local Mainline 12.1.7.71586
base tiles using the corresponding Wago Tools map art tables. Each receipt records
the original file IDs, grid positions and digests. Raw game files and CascLib are
excluded. Review artwork redistribution rights before any publication.

Local road candidates in `vendor/retail/roads-37.json`
derive from Mainline terrain files supplied by Wago Tools, identified using the
[WoW community listfile](https://github.com/wowdev/wow-listfile/releases/tag/202612230304).
The derived grid in `vendor/retail/terrain.zip` uses static Mainline 12.1.7.71586
terrain heights, area identifiers, layer, placement, structure geometry and decorative model collision metadata
from a local installation. Water classification uses the same build's
LiquidType, LiquidMaterial and LiquidObject records from Wago Tools.
The same filename index
identifies road-like textures. Original game assets and CascLib are excluded from this archive.
Review rights to the derived data before distribution.
See [Retail data and isolation checks](docs/retail-isolation.md) for provenance and restrictions.
The optional [MatFinder archive](https://www.curseforge.com/wow/addons/matfinder/files/10215943)
is supplied by the user. No MatFinder archive or extracted data is distributed here.
Optional local inputs also include [GatherMate2 1.52.7](https://www.curseforge.com/wow/addons/gathermate2/files/9600843)
and [GatherMate2 Data v42.0](https://www.curseforge.com/wow/addons/gathermate2_data/files/9601113).
Neither archive nor its contents are bundled. Rights remain with their authors.
The Retail gathering rules use Blizzard DB2 records from Wago.tools for 12.1.7.71586
([SkillLine](https://wago.tools/db2/SkillLine/csv?build=12.1.7.71586),
[SkillLineAbility](https://wago.tools/db2/SkillLineAbility/csv?build=12.1.7.71586)
and [SpellName](https://wago.tools/db2/SpellName/csv?build=12.1.7.71586)).
Source URLs, hashes and retrieval times accompany the derived rules.

The archive also contains original [Mapzeroth Modern data](https://github.com/tr0tsky0/Mapzeroth/tree/ac3786e076f24b30cb0216fbc79935124c3a2fc2/Data/Modern)
and its LICENSE. The following license applies to Mapzeroth.

MIT License

Copyright (c) 2026 tr0tsky

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Public map image decoding

SkiaSharp and SkiaSharp.NativeAssets.Win32 **4.159.0**, from the official Microsoft/Mono
NuGet packages, provide bundled WebP/PNG/JPEG decoding for public map assets. SkiaSharp is
MIT-licensed; Skia and its codecs retain their upstream third-party licenses. Complete
license/notices are retained in `vendor/skia`, embedded in the EXE and available under
About. [SkiaSharp source](https://github.com/mono/SkiaSharp) and the official NuGet package
versions identify the corresponding upstream release. The native decoder is part of the
portable application; no browser engine, external image tool or downloaded code is run.

Public artwork and atlas updates preserve Blizzard's original game artwork credit,
Exehn's Dungeon Journal attribution through Forever Map, and each publisher/source URL.
Flight updates retain Forever Quest Log's declared source build and GPL source/license
page. Every activated data generation keeps original source bytes in `sources.zip` with
SHA-256 receipts and attribution, separately from normalized display JPEGs.

## LibDeflate

The bundled Lua compressor derives from Haoqian He's [LibDeflate](https://github.com/SafeteeWoW/LibDeflate),
commit `afc3b78d12fb3bcfa6b21e5332031ad3d7572e19` (1.0.2-release), under the zlib license.
The pinned original SHA-256 is `880e396fbaac7dcf99d33fc706a7f129147f2910f8414a143f8dea57e327c06b`.
Original source and license are retained in `vendor/libdeflate`; the complete copyright/license
notice is also retained in the bundled addon source. `scripts/Prepare-LibDeflate.ps1` reproducibly
creates a marked private copy with cooperative compression-loop checkpoints, without reusing or
replacing another addon's LibStub instance. Production uses zlib compression level 1 only.

## Game observations and direct references

**AzerothAICompanion** credits **Blizzard Entertainment** for World of Warcraft,
original game/map artwork and the supported in-game APIs used by the bundled collector.
Quest-log entries, objectives, progress and completed quest IDs are read through
`C_QuestLog` (including `GetInfo`, `GetQuestObjectives` and `GetAllCompletedQuestIDs`);
map, character, inventory, profession and travel observations use the corresponding
supported game APIs. This is not a separate external quest-data API subscription.
Game content and trademarks remain the property of their respective owners.

**Wowhead** is a built-in reference, independently of AI-returned sources. The app creates
Forever quest and item page links (`https://www.wowhead.com/forever/quest=ID` and
`https://www.wowhead.com/forever/item=ID`) and makes bounded public item metadata requests
to `https://nether.wowhead.com/tooltip/item/ID?dataEnv=16&locale=0`. Responses provide item
names, quality and tooltip details; their lookup URL, observation time, client context
and expiry are retained in the local reference cache. Hovering a reference does not
initiate a request. Wowhead travel/spell pages also contribute cited bundled transport
facts. These links/lookups do not establish that an AI web search occurred.

## General reference sources

The general credits name the APIs, services and reference datasets used across the
application. Publishers consulted for individual research findings are credited with
those findings and in the original reference records, rather than listed as general
application sources. Individual URLs, source dates, hashes and build restrictions remain
in the corresponding manifests.

| Publisher | Embedded use and source |
| --- | --- |
| Cillian Berragan and Shortest Path Forever contributors | [Native terrain, map frames and transport network](https://github.com/cjber/shortest-path-forever), detailed below. |
| Undying | [Map artwork, points of interest and reference map geometry](https://undying.app/zones). |
| Wago Tools | [UiMap](https://wago.tools/db2/UiMap/csv?build=1.60.1.71139) and [UiMapAssignment](https://wago.tools/db2/UiMapAssignment/csv?build=1.60.1.71139) client tables for map hierarchy and placement. |
| Efficient Games | [Supplementary map artwork](https://efficient.games/wowf/world-map). |
| Undying / Endgame Tools | [Forever dungeon guides](https://undying.app/dungeons) and [raid overviews](https://endgametools.com/en/wow-forever/raids). Reviewed links and source hashes are in `vendor/maps/instance-guides.json`; guide text and tactics are not copied into the app. |
| Forever Quest Log | [Flight identities, connections and list fares](https://foreverquestlog.com/flight-paths/). |
| Forever WoW Map | [Flight-master coordinates](https://foreverwowmap.com/flight-paths/). |
| Exehn / Forever Dungeon Journal | [Dungeon floor artwork and factual boss positions](https://foreverjournal.pro/about), observed 4 December 2026. Individual pages, image URLs and hashes are retained in `vendor/maps/instance-sources.json`. Original game artwork belongs to Blizzard; custom map illustrations remain their authors' work. |
| Forever WoW Map | [Dated raid and Blackrock Spire diagrams](https://foreverwowmap.com/), sourced from its Forever build 1.60.1.70938 snapshot. The app labels these earlier-build references and does not assert current layout or encounter availability. |
| Forever Dungeon Routes | [Forever raid entrance coordinates](https://github.com/Checkov23/ForeverDungeonRoutes/blob/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe/ForeverDungeonRoutes/Data/Entrances.lua) from its GPL-3.0 repository. The companion uses two factual reference points from the file's Forever 1.60.1.71346 world data. |
| Forever Dungeon Routes | [Shadowfang Keep floor titles and tile order](https://github.com/Checkov23/ForeverDungeonRoutes/blob/9e8f3b382160c4a702b3152ed41575167cf05c3f/ForeverDungeonRoutes/Data/Floors.lua) from v1.7.3. The four images are assembled from Blizzard's Forever 1.60.1.71619 client artwork. [Corresponding add-on source](https://codeload.github.com/Checkov23/ForeverDungeonRoutes/zip/9e8f3b382160c4a702b3152ed41575167cf05c3f). |
| Forever Dungeon Routes | [Vor'danaar Prison and The Shadow Expanse minimap tile placements](https://github.com/Checkov23/ForeverDungeonRoutes/blob/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe/ForeverDungeonRoutes/Data/Minimaps.lua) from the GPL-3.0 repository. The floor images use Blizzard's Forever 1.60.1.71619 client tiles. [Corresponding add-on source](https://codeload.github.com/Checkov23/ForeverDungeonRoutes/zip/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe). |
| Forever Dungeon Routes | [Upper Blackrock Spire minimap tile placements](https://github.com/Checkov23/ForeverDungeonRoutes/blob/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe/ForeverDungeonRoutes/Data/Minimaps.lua) for Dragonspire Hall, Hall of Binding and Blackrock Stadium. The floor images use Blizzard's Forever 1.60.1.71619 client tiles. [Corresponding add-on source](https://codeload.github.com/Checkov23/ForeverDungeonRoutes/zip/4f3fa40ef2b2aac262409d5bf4839d44c4e90afe). |
| Forever Dungeon Routes | [Five original Barrow Deeps and Hyjal Summit diagrams](https://github.com/Checkov23/ForeverDungeonRoutes/tree/9e8f3b382160c4a702b3152ed41575167cf05c3f) from v1.7.3, which [explicitly licenses these drawings under the GPL](https://github.com/Checkov23/ForeverDungeonRoutes/blob/9e8f3b382160c4a702b3152ed41575167cf05c3f/ForeverDungeonRoutes/maps/CREDITS.txt). The companion crops the published texture frame and converts it to JPEG. [Corresponding upstream source](https://codeload.github.com/Checkov23/ForeverDungeonRoutes/zip/9e8f3b382160c4a702b3152ed41575167cf05c3f). |
| OpenMap contributors | [Forever battleground tile identities and frames](https://github.com/openmap-world/openmap/blob/cb40f458f81d3bf12d868185f23fa854596e1b80/OpenMap/Data/Forever/Battlegrounds.lua) from build 1.60.1.70959 under the MIT license. The pinned input and license are in `vendor/maps/openmap`. |
| Wowhead | [Travel references](https://www.wowhead.com/forever/guide/flight-points-zeppelins-and-ships) and [Hearthstone facts](https://www.wowhead.com/forever/spell=8690/hearthstone), plus the direct links/lookups described above. |

The Forever raid entrance review on 26 December 2026 confirmed raid game-map IDs
3052 and 2981 against the live [Map export](https://wago.tools/db2/Map/csv?build=1.60.1.71619)
(SHA-256 `ad019a2827a030f5c9774a8557d2c2a69f37ad6d3182e18df417cf18b6725887`).
The [UiMap](https://wago.tools/db2/UiMap/csv?build=1.60.1.71619) and
[UiMapAssignment](https://wago.tools/db2/UiMapAssignment/csv?build=1.60.1.71619)
exports were byte-identical to the pinned tables in `vendor/maps`. The add-on
input SHA-256 was `16493bdb8c10bed81771b61d34ef2320384f790de0f8181d80719e7f28b01f29`.

The Forever battlegrounds use Blizzard minimap tiles read from the exact
1.60.1.71619 client. The preparation script verifies the OpenMap tile table,
the original map IDs and unambiguous frames against the build-matched client
tables. It retains the full normalized frames and source tile digests in
`vendor/maps/battlegrounds.json`. These maps support local display and search.
Their parent links have no geographic transform and supply no terrain routes.

The general reference datasets are in `vendor/maps`, `vendor/travel` and `vendor/local-navigation`.
Explicit public-map updates also read Shortest Path Forever's generated packed terrain and
literal transport data through managed readers derived from its documented GPL format and
the existing GPL importer. Each downloaded generation retains its exact upstream source
archive, commit URL, GPL LICENSE, THIRD_PARTY.md and hashes under `Data/PublicMapReferences`.
Current Wago map CSVs and their source receipts are retained alongside the converted data.
Bundled public facts are separate from gameplay recommendations; the app does not ship
a complete quest database. Retained older navigation references remain subject to the
native solver's existing geometry and source-eligibility boundaries.

Instance diagrams have private display identifiers and floor-relative coordinates, separate from
client UiMap IDs and outdoor routing. The pinned build 71139 `Map` table verifies physical instance
identity only; it does not verify earlier-build floor artwork. Boss positions are attributed public
reference facts, not observations of a living or defeated encounter. No third-party routes, tactics,
addon code or execution features are included with these map references.

## Provider and browser endpoints

**OpenAI** supplies the ChatGPT/Codex subscription connection through the bundled official
helper. ChatGPT subscription sign-in is the only supported AI connection.
**Microsoft Bing** supplies the browser search shortcut (`https://www.bing.com/search`)
when no specific information reference is available; opening that shortcut is not
observed research evidence. Provider-returned researched sources retain their separate
per-result citations and provenance. Official helper component notices follow below.

## Shortest Path Forever local navigation

The build-71309 transport display review additionally retains public Wago Tools client
table snapshots, exact versioned source URLs, record IDs and SHA-256 hashes under
`vendor/travel/build-71309` and `reviewed-map-points.json`. Current mooring/entrance
positions and unchanged display frames are verified separately from native terrain.

Public boat/zeppelin stop order, dry boarding surfaces and portal/tram thresholds also
derive from that pinned source. The local converter uses its client zone-cell lookup,
excludes older transport schedules and retains older portal landing provenance when
revalidating the landing area against current thresholds. The factual service review
in `vendor/travel/fixed-transport-review.json` credits Method's observed Forever routes;
no article prose or third-party map artwork is copied into that review.

Thank you to **Cillian Berragan and the Shortest Path Forever contributors** for their
navigation network data. [Project and source](https://github.com/cjber/shortest-path-forever).
The imported build 71139 terrain/taxi dataset is pinned to commit
`06c540a994c72d355e9caf27f7054fb67c7e37fa`, licensed GPL-3.0-or-later. This application
and its derived navigation data are distributed under GPL-3.0-or-later; see the root
`LICENSE`. Independent bundled components retain their own licenses below.

Complete upstream license/notices are retained in `vendor/local-navigation` and embedded
in the About dialog. Conversion changes and excluded older data are described in that
directory's README. Corresponding application source, converters, prepared data, build
instructions and the pinned upstream source ZIP accompany the portable release. No
GPL-covered runtime is obtained through a game-input channel or installed into the game.

## Official intelligence worker

The official package also contains Intelligence.exe, a proprietary .NET 10
Native AOT program. The public companion source includes the protocol, adapter
and test implementation. The proprietary implementation is maintained separately.
The source-only package omits this binary. The worker does not link the public
companion, navigation data or addon. See ADR 0129 for distribution assumptions.

## Flight reference facts

`vendor/travel/transport-identities.json` contains display-only flight-master identities with
separate client applicability, review time, expiry and provenance. Public player observations
are credited to Efficient Games (CC BY 4.0); original source URLs remain in that file.
Only factual names/identities are included; no article prose, coordinates, fares,
unlocks or older-build observations are promoted.

`vendor/travel/flight-points.json` contains factual names, identities, coordinates and list fares compiled from [Forever Quest Log](https://foreverquestlog.com/flight-paths/), [Forever WoW Map](https://foreverwowmap.com/flight-paths/) and the already attributed Undying map catalogue, reviewed 30 November 2026. The [Wowhead patch 1.60.1 travel guide](https://www.wowhead.com/forever/guide/flight-points-zeppelins-and-ships), updated 29 November, supplies current-version context. Each record retains its source URLs; the flight-table source build is explicitly 70938 and newer builds require verification. Article prose and third-party artwork are not included in this data file. Game content and trademarks belong to Blizzard Entertainment and their respective owners. Public references never identify which flight points a character has learned.

`addon/AzerothAICompanion_Collector/Lib/Json.lua` derives from [rxi/json.lua](https://github.com/rxi/json.lua), commit `dbf4b2dd2eb7c23be2773c89eb059dadd6436f94`, copyright (c) 2020 rxi, MIT license. The complete license is preserved in the source. Local changes attach the codec to the addon namespace, support explicit empty objects and sort object keys for stable signatures.

.NET dependencies and transitive dependencies retain their respective NuGet package licenses. MoonSharp is used only in automated tests; its package includes BSD-3-Clause license information.
The portable build embeds the unmodified official OpenAI Codex app-server v0.172.0, Apache-2.0. Its upstream LICENSE and NOTICE are embedded and extracted alongside the helper. Source: https://github.com/openai/codex/releases/tag/rust-v0.172.0. The pinned SHA-256 is verified by scripts/Prepare-BundledAssets.ps1. Microsoft .NET, Windows Forms and Microsoft.Extensions.Hosting provide the application runtime/UI/hosting. SQLite and its native runtime are bundled through Microsoft.Data.Sqlite and SQLitePCLRaw under their package licenses.
The official v0.172.0 codex-code-mode-host companion is also embedded unmodified under the same upstream license/NOTICE; its upstream SHA-256 is pinned in scripts/Prepare-BundledAssets.ps1.
## Quest typography

The unmodified Caudex font family (Hjort Nidudsson) and Metamorphous (Sorkin Type Co) are bundled under the SIL Open Font License 1.1. Their complete notices are retained in `vendor/quest-style/caudex-OFL.txt` and `vendor/quest-style/metamorphous-OFL.txt` and embedded with the fonts. Pinned Google Fonts source URLs and SHA-256 hashes are recorded in `vendor/quest-style/sources.json`. Fonts are loaded privately for this process without installation. These are independent open fonts, not extracted World of Warcraft fonts.

The parchment texture was generated for this project using the built-in image generation tool. Its generation prompt and integration notes are retained in `vendor/quest-style/README.md`.
The application icon was also generated and edited using OpenAI image generation; its
prompts and preparation notes are retained in `src/AzerothAICompanion.Bridge/Assets/README.md`.

# Reference map artwork and facts

Map navigation additionally embeds build 1.60.1.71139 client-table facts from [Wago Tools UiMap](https://wago.tools/db2/UiMap/csv?build=1.60.1.71139) and [UiMapAssignment](https://wago.tools/db2/UiMapAssignment/csv?build=1.60.1.71139), observed 30 November 2026. Original CSV snapshots, source URLs and checksums are preserved in `vendor/maps`. Five supplementary maps use publicly served client artwork from [Efficient Games](https://efficient.games/wowf/world-map), identified there as build 71139; individual source URLs and hashes are retained in the catalog. Original game artwork belongs to Blizzard Entertainment. See `vendor/maps/README.md` for preparation and placement limits.

Version 0.3.0 embeds publicly served Forever map art and reference POI facts from Undying (https://undying.app/zones and the corresponding /maps/{uiMapId}.webp files), retrieved 29 November 2026. Original World of Warcraft artwork belongs to Blizzard Entertainment. JPEG conversion and the generated catalog are prepared with scripts/Download-MapSources.ps1 and scripts/Prepare-MapAssets.py; per-image SHA-256 and source URLs are retained in vendor/maps/catalog.json. This is a local fan companion release, not a transfer of ownership or a claim of an asset redistribution license. Reference locations/area centers are not live sightings or guaranteed client-build matches. A comprehensive gathering-node database is not included.
# Chat emoji

Chat embeds unmodified Twemoji 17.0.3 PNG artwork by Twitter and other contributors
([source](https://github.com/jdecked/twemoji/tree/v17.0.3)), licensed under CC BY 4.0.
The graphics license and upstream MIT license are retained in `vendor/emoji` and embedded in the
application. Unicode Emoji 17.0 test data supplies sequence coverage and descriptions under
Unicode License V3, also retained in `vendor/emoji`. Pinned source URLs and SHA-256 checksums are
recorded in `vendor/emoji/sources.json`. No upstream JavaScript runs in the app.

# Fishing reference data and release snapshots

The Salty Bobber (https://thesaltybobber.com/forever/where-to-fish/) publishes Forever community
catch samples at https://thesaltybobber.com/data/catch-tables.json. The application bundles
these public factual samples and can fetch later updates with attribution, integrity hashes and original
publication/retrieval dates. No exact publisher build or explicit reuse licence is declared;
no permissive licence is implied. No scraped guide prose is bundled.
Original snapshots and attribution accompany each bundled or explicitly fetched generation.

Each portable release additionally embeds the validated public generations in
`vendor/public-references/bundle.zip`. Its manifest pins every member and the complete archive.
The original Shortest Path Forever GPL source archive, LICENSE and third-party notices travel
with the terrain generation. Each artwork/atlas/flight/fishing generation retains `sources.zip`
with original source bodies and attribution. Original publisher builds and retrieval dates are
preserved independently of the release target client and preparation date.

