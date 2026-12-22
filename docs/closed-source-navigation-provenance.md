# Navigation code provenance and a separate open-data distribution

Date: 2026-12-14. Follow-up to [the initial feasibility investigation](closed-source-feasibility.md).
Status: research and a proposed boundary; no runtime, licence or accepted ADR has been changed.

## Decision supported by the evidence

Keeping navigation functionality while distributing a proprietary Windows application is a
credible engineering direction. Replacing the world terrain dataset is not currently necessary
to demonstrate technical separation. Existing navigation can read external copies of the same
prepared data, with identical sampled results.

However, the present C# implementation cannot be certified as wholly independent of Shortest
Path Forever (SPF). Development history confirms upstream source access before the terrain
reader was written, and several decoder operations closely correspond to that source. Moving
only the datasets outside the EXE leaves that issue unresolved.

The recommended boundary is an independently licensed, open, development-time conversion
toolchain and public prepared-data packages, with a proprietary application that reads a
documented data contract. Keep or replace the application's reader/search code according to
its specific provenance assessment. This avoids making the player run a GPL converter,
install Python, obtain game files, or lose offline navigation.

Technical feasibility is established to the limited extent described below. Permission to
distribute this particular combination under proprietary terms is not established by this
research; the source-informed portions and ownership record need a targeted legal decision.

## Method and evidence limits

Reviewed eleven current C# files, their original creation/read events where recoverable,
seven relevant files from the pinned upstream source, existing route regressions, resource
loading and update paths. This is a focused navigation provenance review, not a forensic
authorship audit of every C# file in the application or a complete native binary SBOM.

The local checkout has no valid Git HEAD. Instead of assuming this means history is unavailable,
the investigation recovered the relevant Codex development threads through read-only chat
tools. An agent's file-creation event demonstrates when code entered this project; it does not
prove originality, human copyright ownership, or the absence of another source.

[Current file fingerprints](closed-source-navigation-provenance.csv) identify the exact review
snapshot. Seven extracted upstream files were each checked against their original ZIP members.
All matched. The ZIP SHA-256 is
`ae2666cd939426d79e203f2cb95fbdbba221b4f26a9d6a8889a8d02559a08b68`, commit
`06c540a994c72d355e9caf27f7054fb67c7e37fa`.

Private original evidence is retained outside OneDrive under:

`%LOCALAPPDATA%/AIAssist/BuildEvidence/-1162631777/license-provenance-2026-12-14/`

- `source-origin-events.json`: sixteen relevant original read/creation events, including
  complete available creation patches for five C# files. Unrelated gameplay/database logs
  and account data were not included.
- `upstream-source-hashes.json`: fingerprints and archive-member verification for the seven
  upstream comparison files.
- `Probe-ExternalNavigation.ps1`: the executable developer experiment.
- `external-data-probe.json`: first successful route comparison.
- `external-data-probe-with-asset-parity.json`: successful extended comparison including
  complete asset hashes. The earlier evidence was retained.

The evidence contains no model chain-of-thought. Historical command text records past
operations; those operations were not rerun as part of this investigation.

## Recovered development chronology

| Date and record | Observation | What it establishes |
| --- | --- | --- |
| 2026-12-02, thread `01a235c5-7761-78c3-9dc7-b30c500bd5c0`, “Borrow shortest-path-forever logic” | Existing `NavigationGraph.cs` and `NavigationPlanner.cs` were read and compared with SPF; the existing solver already handled access, fares, cooldowns and ordered stops. SPF `PathGrid.lua`, `Path.lua` and `Planner.lua` were then fetched. | The existing product route planner predates the native SPF integration. It is not evidence that every earlier line has independently cleared ownership. |
| 2026-12-02, thread `01a2362f-a0fb-74b3-9aba-75e3807d1e47`, turn `01a2367e-67e2-7781-91f5-b807ad5d4ea5` | Before adding `LocalTerrain.cs`, commands read upstream `nav_reference.py`, `PathGrid.lua`, `refresh_nav_graph.py`, `pack_nav.py`, `gen_nav.py` and `Path.lua`. | This was source-informed development, not a clean-room implementation. |
| Same turn, creation event `exec-7e080fae-1a55-4b6f-ae4b-2fb41f8d13ff` | Added the original C# `LocalTerrain.cs`. | Recoverable initial reader/search implementation, compared with the current version and upstream. |
| Same turn, creation event `exec-11a66218-4550-4347-bc63-641115dab2d7` | Added `LocalNavigationPlanner.cs`; retained the existing general travel solver. | New native-terrain adapter/product integration, rather than a replacement of all prior planning. |
| 2026-12-05, thread `01a24387-6950-7d50-ad8f-282fef87a1d9`, turn `01a245e4-6cd8-72e2-9703-a49922ba94ed` | Upstream decoding/generation source and our Python converters were read before adding managed download importers. | The runtime importer did not originate only from observing black-box file behavior. |
| Same turn, event `exec-4a453e1b-128a-4ef4-a742-6551e5a769c8` | Added `PublicLuaData.cs` and `PublicTerrainImport.cs`. | Original managed parser/importer patches are available. |
| Same turn, event `exec-9bdfb46f-35ed-4e9c-b786-5edbc26e4b33` | Added `PublicTravelImport.cs`. | Recoverable origin of the managed transport conversion, following the earlier local Python conversion pipeline. |

The user authorized reuse of SPF data and handling its licensing at the time. The resulting
ADR 0053 deliberately adopted GPL distribution of the application and source. That historical
choice is not evidence that all application code was copied, nor permission to withdraw rights
already granted to recipients. A future change must distinguish owned code from third-party
material and retain older release evidence/source obligations.

## Function-level comparison

These are observed correspondences and differences, not infringement findings. Ordinary
algorithms, numerical conventions and file-format requirements are not automatically protected
expression. Conversely, producing C# syntax from source-informed logic does not establish a
new independent copyright lineage.

| Current implementation | Upstream comparison at the pinned commit | Finding and disposition |
| --- | --- | --- |
| `PublicTerrainImport.cs:15`, `Symbols.Take/Delta` | `tools/refresh_nav_graph.py:37`, `Reader.take/delta` | Same base-64 numeric reader and extended delta convention. Mostly format-constrained in isolation; retain provenance and evaluate with the larger decoder. |
| `PublicTerrainImport.cs:84`, grid/height decoding in `Tile` | `tools/refresh_nav_graph.py:126-169`, `decode` | Same palette/run branching, previous-row/previous-cell height predictor, repeat/delta state and escape conventions. Shared variable roles and operation sequence make this a priority source-informed-code review, beyond a matching file extension. |
| `PublicTerrainImport.cs:99`, floor/landing decoding | `tools/refresh_nav_graph.py:172-224`, floor records, masks and implicit landing overrides | Reconstructs the same floor-layer/mask/override protocol. Our C# adds bounds checks and omits unsupported paths, but these differences alone do not clear the common expression. |
| `PublicTerrainImport.cs:138`, `Graph` | `tools/baker/gen_nav.py:1614-1650`, graph varints, perimeter-cell mapping and twelve-stream directory; `Routing/PathGrid.lua:1132-1245` | The four-case perimeter calculation and graph-stream interpretation closely match upstream. Some arithmetic is required by the format. Place this reader on the open conversion side rather than asserting it is proven proprietary code. |
| `LocalTerrain.cs:123`, `Load` | Our `Prepare-LocalNavigation.py` output layout | Reads our bounded little-endian tile representation using .NET `BinaryReader`, rather than the upstream Lua packed decoder. This creates a useful separation point, but is not by itself a complete independence assessment of the containing class. |
| `LocalTerrain.cs:215`, `Snap` | `Routing/PathGrid.lua:1887`, `snap` | Same six-cell search allowance and ten-yard height tolerance. The upstream implementation searches rings and scores horizontal distance plus a height gap; ours searches a square and rejects ambiguous floors with additional connectivity rules. Evidence of influence, not an identical implementation. |
| `LocalTerrain.cs:265/296`, `Moves` and `Search` | `Routing/Path.lua:196`, `search`; `PathGrid.lua` adjacency | Both implement directed terrain search and charge destination water. Ours uses .NET `PriorityQueue`, dictionaries, cancellation and a different node encoding; upstream uses custom heaps, reusable stamped arrays, preference costs, hazards and cooperative game-frame slicing. No wholesale solver port was established. |
| `LocalTerrain.cs:339`, `FindNodes` | `Routing/Path.lua`, endpoint/coarse/fine search | Shares the standard hierarchical search pattern over supplied entrance data. Different implementation and control structures. Independently document or replace the uncertain implementation portions if proprietary clearance requires it. |
| `LocalNavigationPlanner.cs:161`, `Build` | Existing product `NavigationSolver` plus SPF-inspired terrain/travel arrangement | Product-specific binding to accepted advice, observed access, unknown fares, budgets, map pins and checklists. Preserve this integration; isolate its terrain calls behind the data contract. Source access to SPF Planner prevents claiming a pristine clean-room origin. |
| `PublicTravelImport.cs:9`, `Convert` | Our `Prepare-LocalTravel.py`, SPF Taxi/Routes/Portals/Zones/ZoneCells inputs | Primarily transport normalization and product eligibility rules over imported facts. Move conversion and its source-specific region/landing interpretation into the open toolchain. This preserves the data rather than trying to erase provenance through JSON conversion. |
| `PublicLuaData.cs` | Upstream literal-table tooling and our generated-data requirements | Small project-specific bounded parser; a literal-table grammar does not by itself make it a protected code copy. Opening it with the converter removes the need to resolve this peripheral issue inside the proprietary binary. It never executes Lua. |
| `NavigationGraph.cs`, `NavigationPlanner.cs`, `LocalNavigationSession.cs` | Recovered earlier project code and subsequent product changes | Evidence supports treating the general solver and lifecycle/integration code separately from the sensitive packed-data decoder. Retain contribution/ownership checks; no reason for a wholesale rewrite was found. |

### Resulting confidence categories

1. **Confirmed upstream dependency:** the Python preparation script directly imports SPF
   decoder/generator modules. Those modules and the GPL-labelled input/derived datasets
   must keep their applicable terms. They are developer tooling/data, not required player runtimes.
2. **High-priority uncertain code:** `PublicTerrainImport`, especially its height/floor/graph
   decoding. The history and structural comparison are too source-informed to label this
   confidently independent. Keep it open or obtain adequate permission.
3. **Mixed integration with targeted uncertainty:** `LocalTerrain`, `LocalNavigationPlanner`
   and `PublicTravelImport`. There is substantial product-specific/different implementation;
   no whole-file originality guarantee or exact wholesale-copy finding is justified.
4. **Earlier/product-owned lineage supported, ownership still to verify:** the general route
   solver, application state/UI, persistence and local asynchronous lifecycle. Their dependency
   on GPL-labelled input data alone is not evidence that all those files require replacement.

## What law/licensing sources do and do not resolve

The Court of Justice's SAS Institute explanation distinguishes software functionality and
file formats from protected expression. It also explicitly warns about constructing similar
elements using the original source/object code. That qualification is relevant because our
historical development did access source. It supports a careful file/function review rather
than either an automatic full rewrite or automatic proprietary clearance.
[Court explanation of case C-406/10](https://curia.europa.eu/site/upload/docs/application/pdf/2012-05/cp120053en.pdf).

The GPL permits independent aggregation; translating covered program code into another
language does not remove its copyright lineage. Tool output does not become GPL solely
because a GPL tool produced it, but rights in its inputs remain. A process, archive or
directory boundary alone does not determine whether works are independent.
[GNU GPL FAQ, available static mirror](https://www.southampton.ac.uk/~qs2g22/mirror/www.gnu.org/licenses/gpl-faq.en.html).
The original GNU URL was attempted but unavailable to the research tool; the retained local
licence and pinned upstream licence remain original release evidence.

The SPF publisher labels its terrain GPL and records multiple upstream rights. This proposal
keeps that designation; it does not assert that reformatting removes it or that a maintainer
can clear third-party rights alone.
[Pinned upstream provenance](https://github.com/cjber/shortest-path-forever/blob/06c540a994c72d355e9caf27f7054fb67c7e37fa/THIRD_PARTY.md).

## Concrete proposed separation

### A. Public conversion and reference project

Create a separate source project containing the source-specific conversion pipeline,
its required models/parsers, input pins and attribution. Publish that covered work under
the applicable GPL-compatible terms; retain exact upstream archives and modifications.

Move or extract these responsibilities:

- `Prepare-LocalNavigation.py`, `Prepare-LocalTravel.py` and their upstream tooling dependencies.
- `PublicTerrainImport`, `PublicTravelImport`, literal-table parsing and the conversion part
  of `PublicMapUpdates.Prepare`. Extract small shared data models into a separately licensed
  contract rather than making this public project reference proprietary Core/Bridge.
- Build-time conversion inputs currently obtained from `Travel.map-hierarchy.json` and
  `Travel.map-points.json`, with their source-specific rights intact.
- Preparation of terrain, transport, region frames and any flight reference content whose
  provenance belongs with that public package. Flight rights remain separately assessed.

The output is reusable public reference data, without character identity, chat, preferences,
player unlocks, game control, inference or application-specific executable instructions.
Conversion is run by a developer/release maintainer, not automatically on a player's machine.

### B. Prepared data package

Use a documented, versioned data format that describes frames, tiles, directed connections,
floor identities, restrictions, provenance and integrity. It must not be a disguised program
or template that injects runtime algorithm code.

The existing prepared tile representation is a feasible starting point. A more explicit graph
representation is possible if it helps isolate uncertain decoding, but would need size and
performance measurement. Do not promise that arbitrary format changes preserve routes without
comparison. Retaining exactly the same bytes provides the simplest regression baseline.

Keep the GPL source, conversion recipe and licence/notices with or properly available alongside
each covered data generation, under an assessed compliance arrangement. Document how others can
inspect, rebuild and use the package independently. The application's terms must explicitly
preserve the separate rights in that material.

### C. Proprietary application

The Windows app loads validated, non-executable prepared data through a small, documented
reader. Keep the existing travel/access/budget/itinerary and display logic. Have the specific
reader/search functions cleared for proprietary use or replace their uncertain expression
from an independently documented functional specification. Prior source exposure must remain
recorded; a rewrite by the same source-exposed agent must not be advertised as clean-room proof.

For a clear physical distribution boundary, a portable release ZIP can contain one Windows
application EXE plus public `References` data/source/licence files. The collector can remain
public and bundled as readable Lua. This adds data files, not a second navigation executable,
service, Python installation or new player-side helper. The existing official OAuth helper
boundary remains unchanged. This packaging change is a proposal, not an implemented ADR.

Remove both embedded navigation sets from proprietary assembly resources: the old Core fallback
and the navigation portion of Bridge's newer reference bundle. Deal consistently with the
mixed-provenance flight catalogue. Credits remain visible. There is no claim that merely
extracting currently embedded content at launch already establishes the necessary independence.

### Updates and offline behavior

The player updater reads a small static manifest and fetches prepared compatible data packages
on the existing explicit Fetch action. It no longer converts arbitrary SPF source ZIPs inside
the proprietary assembly. Preserve the underlying upstream commit/build as well as a separate
package-format revision and conversion provenance. A prepared-package availability change is
not new source observation evidence.

Continue bounded once-per-launch metadata checks for all supported components. If an upstream
commit exists but no compatible prepared package is available, show that distinction rather
than offering a fetch that cannot succeed or silently falling back to the removed converter.
No reference content is fetched automatically. Keep existing one-attempt/no-retry boundaries.

Ship validated prepared data in the portable distribution so fresh offline installs retain
the accepted functionality. Preserve current/previous/bundled fallbacks and one immutable view
per local search. Existing cached normalized generations may be reused after validation; do
not sweep player Data or reinterpret old evidence as newly observed.

Update `Publish-Portable.ps1`, `Create-SourceBundle.ps1`, CI and notices to separate private
application reproducibility archives from public converter/data source. Retain historical
GPL application archives and any existing recipient rights. Formal future ownership/licensing
and ADR decisions are still required before proprietary publication.

## Functional separation experiment

Executed a developer PowerShell probe against the existing compiled Core and Bridge assemblies.
It loaded external data using the existing `LocalTerrain(Stream, TerrainManifest)` constructor.
It did not modify source, rebuild, launch the application, read player data, call a provider,
capture pixels, access the game or download resources.

| Dataset | Scenario | Embedded and external result |
| --- | --- | --- |
| Fallback build 71139 | Darkshire outdoor route | Identical nine-point path, 156.47247163775 yards |
| Fallback build 71139 | Ironforge route with known endpoint heights | Identical 21-point path, 431.3135616642665 yards |
| Fallback build 71139 | Same Ironforge origin with unresolved floor | Both return no path |
| Release build 71309 | Darkshire outdoor route | Identical nine-point path and length |
| Release build 71309 | Ironforge route with known endpoint heights | Identical 21-point path and length |
| Release build 71309 | Same Ironforge origin with unresolved floor | Both return no path |

All six comparisons passed. Serialized returned points, distances and swimming flags matched,
not just the number of plotted points. Five SHA-256 equality checks also passed: the complete
fallback terrain ZIP, manifest, frames, travel JSON and the entire current public-reference
bundle matched their embedded counterparts. Thus all their existing transport and terrain
records can be retained unchanged when relocating the data.

This proves a technical input boundary and preservation of the tested behavior. It is not
licence clearance or a complete updater/installation/transport regression run. No claim is made
that a future reader rewrite or new package format has already passed these checks. Full
route/direction, fare/access, async lifecycle and deployment checks remain implementation work.

## Remaining work and revised estimate

The original 24-48-hour optimistic scenario assumed that the existing app code could be cleared
and only its data/distribution boundary needed work. The recovered history shows that packed
conversion should conservatively be removed from the proprietary runtime. A prepared-package
update path also needs release infrastructure. Plan **48-96 active engineering hours**, with
roughly the following work:

| Work | Range |
| --- | --- |
| Extract independent public converter/models and reproducible packages | 16-24 hours |
| External package loading and fresh-install/offline/fallback integration | 8-16 hours |
| Prepared-data revision feed and explicit updater integration | 8-16 hours |
| Component licences, private/public release packaging and source delivery | 4-8 hours |
| Regression and published dependency validation | 8-16 hours |

The rows total 44-80 hours; the headline range includes integration margin. If legal review
requires replacement of uncertain `LocalTerrain` reader/search expression, allow **another
16-40 hours** for that bounded work and its focused tests. That is not a full terrain-data
replacement. Legal fees, permission negotiations, external hosting operations and publisher
response times are excluded. These are engineering estimates, not measured durations or legal
assurance.

Before a future proprietary publish, settle three concrete questions:

1. Which source-informed C# functions may remain proprietary, and which must be open,
   independently replaced or separately licensed?
2. Does the proposed generic-reader/open-data arrangement qualify as independent works for
   this actual distribution, including any adapted code and data/database rights?
3. Are ownership and contributor permissions sufficient for future application relicensing,
   while leaving historical GPL grants and other asset rights intact?

The next implementation can therefore preserve the existing world network and route features.
The unresolved issue is the protected-code/licensing boundary, not the technical ability to
route from data outside the EXE. No publisher was contacted and no proprietary release was made.
