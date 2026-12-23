# Extending AzerothAICompanion from Forever to Retail

For subsequent implementation and limits, see [ADR 0128](adr/0128-retail-and-forever.md).

Research snapshot • 22 December 2026 • Retail and Forever only

## Recommendation

Keep one portable .NET 10 WinForms application, one collector source tree and one advice engine. Select one installation at a time. Use Forever as the regression control. Prove Retail identity, observations, source isolation and a representative mapped journey before expanding coverage. See the [Retail data source assessment](retail-data-sources.md) for measured coverage and unresolved dependencies.

The [product brief](project-brief.md) pairs advice with automatically plotted travel. Reading a quest log proves only the first part. A text-only build is useful internally. A limited public pilot with markers and gaps in routing would require a product decision. Existing Forever support, packaging and startup behaviour stay intact. This study does not authorize implementation, installation, new data collection or redistribution.

## Which games are in scope?

Blizzard describes [Forever](https://worldofwarcraft.blizzard.com/en-us/news/24303862/world-of-warcraft-forever-whats-next) as a distinct product. Target only the current live releases of Forever and Retail Mainline. Verify the installed product, project, interface and build independently.

| Target | UI source sample | First useful test | Independent issue |
|---|---|---|---|
| Forever control | [1.60.1 / 71542](https://github.com/Gethe/wow-ui-source/tree/d3c9f5a2632e742b0314bd01ac547abf30d4b8f5/Interface/AddOns/Blizzard_APIDocumentationGenerated) | Replay existing exports unchanged | Preserve original terrain build and existing profiles |
| Retail / Mainline | [12.1.7 / 71586](https://github.com/Gethe/wow-ui-source/tree/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated) | Modern quest log, bags and location outside combat | Restricted values, account credit, phases, travel and content scale |

These are pinned samples from a public UI mirror. Verify versions against each actual installation before release. Reject unknown products and test clients. Suppress dependent recommendations when required rules cannot be verified.

## Measured API differences

For each linked revision, read eight files under Interface/AddOns/Blizzard_APIDocumentationGenerated. For each row append Documentation.lua to the file stem. Count each Name field immediately followed by Type = "Function" with whitespace allowed after the comma. Compare names within each file. Retail and Forever had identical function name sets in each of these files.

| File stem | Forever | Retail | Verification |
|---|---:|---:|---|
| QuestLog | 93 | 93 | Distinguish personal progress from shared credit |
| Map | 40 | 40 | Verify phases and transforms |
| TradeSkillUI | 90 | 90 | Verify recipe access, skill lines and quality |
| Bank | 26 | 26 | Distinguish character tabs from shared storage |
| SharedTraits | 53 | 53 | Verify active specialization and talent system |
| Container | 47 | 47 | Check returned fields and slots |
| TaxiMap | 3 | 3 | Verify node states and identifiers |
| ReputationInfo | 27 | 27 | Verify account and character scope |
| Total | 379 | 379 | Selected declarations only |

These counts do not measure feature coverage. Generated files omit some globals, aliases and functions. For example, the existing recipe reader also checks GetFilteredRecipeIDs, absent from the sampled TradeSkillUI declarations even on Forever. Presence cannot establish argument order, return types, event timing, restrictions or data completeness. No claim of runtime compatibility follows from these counts.

Start with [Collectors.lua](../addon/AzerothAICompanion_Collector/Collectors.lua#L152). Test collapsed headers, duplicate titles, missing IDs, objective counts, abandoned quests and repeatables. Never expand headers or change selection to improve coverage. Record unavailable completion history explicitly. A missing row cannot prove a turn-in.

## Application changes by boundary

| Current evidence | Proposed change and release condition |
|---|---|
| [BundledAssets.cs](../src/AzerothAICompanion.Bridge/BundledAssets.cs#L72) checks _forever_, wowf and Wow.exe. [CharacterChoice.cs](../src/AzerothAICompanion.Bridge/CharacterChoice.cs#L14) uses the same filter. [VisualLocationReceiver.cs](../src/AzerothAICompanion.Bridge/VisualLocationReceiver.cs#L81) searches Wow and matches the full executable path. | Introduce a verified installation descriptor. Check actual marker, executable, account root and export before binding. Detect multiple installations, show edition and path, require explicit installation per target. Never scan an unrelated window or accept a directory name as proof. |
| [AzerothAICompanion_Collector.toc](../addon/AzerothAICompanion_Collector/AzerothAICompanion_Collector.toc) requires camelot and 16001. [Collectors.lua](../addon/AzerothAICompanion_Collector/Collectors.lua#L7) checks that interface and treats a second name as a surname. | Generate a tested manifest for the selected installation from shared sources. Confirm public project and build at load. Handle realm names independently of Forever surnames. Register supported events individually. Report unsupported sections without losing valid sections. |
| [CollectorCore.lua](../addon/AzerothAICompanion_Collector/CollectorCore.lua#L400) keys characters by GUID. [SqliteCharacterStore.cs](../src/AzerothAICompanion.Core/SqliteCharacterStore.cs#L20) has a single character key and singleton strategy. | Resolve a stable local profile before any read or write. Reuse Forever storage unchanged. For new products isolate player stores by product, region and local account scope, then GUID. Preserve intentional sharing within its approved scope. Never include a patch number in durable identity. Keep raw account paths out of prompts. |
| [ObservationEngine.cs](../src/AzerothAICompanion.Core/ObservationEngine.cs#L20) reads schema 2 and legacy snapshots. [ContextMerger.cs](../src/AzerothAICompanion.Core/ContextMerger.cs#L18) requires Forever. [ResearchKnowledge.cs](../src/AzerothAICompanion.Core/ResearchKnowledge.cs#L17) generates keys only for Forever. | Validate installation, export and selected profile together. Retain the current legacy reader for Forever only. Version any changed wire contract explicitly. Bind visual baseline, delta, session, work queue and responses to the same scope. Reject mixed identities before mutation. |
| [AdviceFormat.cs](../src/AzerothAICompanion.Core/AdviceFormat.cs#L216), [GameplayProgression.cs](../src/AzerothAICompanion.Core/GameplayProgression.cs#L8), [CharacterVoice.cs](../src/AzerothAICompanion.Core/CharacterVoice.cs) and [ZoneLevelRange.cs](../src/AzerothAICompanion.Core/ZoneLevelRange.cs) include Forever-specific content. | Supply observed edition, build, ruleset, capabilities and applicable sources to the same general reasoning engine. Remove inapplicable Legacy objectives, race assumptions, zone bands and guide links from other editions. Also inspect general Chat without a selected character and visible completion summaries. |
| [QuestCatalog.cs](../src/AzerothAICompanion.Core/QuestCatalog.cs#L23), [WowheadItemResolver.cs](../src/AzerothAICompanion.Core/WowheadItemResolver.cs#L65), ItemReferences and DestinationCatalog interpret edition-specific links. | Create one source policy per supported product for link creation, parsing, tooltip lookups and validation. Test known matching and conflicting Wowhead pages with identical numeric IDs. Verify final destination and content applicability after redirects. Keep observed search completion, citations, source dates and expiry. A plausible URL alone proves nothing. |
| [LocalTerrain.cs](../src/AzerothAICompanion.Core/LocalTerrain.cs#L22) defaults to Forever 1.60.1/71139 and allows at most eight terrain map entries. [PublicReferenceVersions.cs](../src/AzerothAICompanion.Core/PublicReferenceVersions.cs) is Forever-specific. | Resolve immutable reference generations per request. Never fall back to another edition's bundled terrain. Measure required world frames, tiles and archive sizes before adapting limits. Eight terrain entries do not mean eight UI zones. Preserve bounded validation. |
| [BundledPublicReferences.cs](../src/AzerothAICompanion.Bridge/BundledPublicReferences.cs#L12) has one target, up to 2,048 files and a 768 MiB total bound. [PublicComponentUpdates.cs](../src/AzerothAICompanion.Core/PublicComponentUpdates.cs#L6) lists seven components. | Index signed-off datasets by product and original source version. Scope manifests, generations, checks and rollback. Budget aggregate size and test fresh offline installation. Review Prepare-PublicReferenceBundle, Prepare-LocalNavigation, Prepare-InstanceGuideLinks, source packaging, smoke checks, About and attribution together. |

### Collector and player experience

* **Retail.** Exercise restricted and secret values before comparisons, arithmetic, logging, hashing or serialization. Test nested tooltip results and event arguments. Omit restricted observations and keep unrelated sections usable. Verify account-wide versus personal quest credit, shared storage versus carried items, scaled levels, specializations, equipment variants, skill lines and recipe quality. Preserve the observed item link separately from base ID. Avoid combat coaching based on restricted state. [Blizzard's Midnight design](https://worldofwarcraft.blizzard.com/en-us/news/24246290) and [patch notes](https://worldofwarcraft.blizzard.com/en-us/news/24244455) explain the restrictions.
* **Forever.** Preserve [Legacy collection](../addon/AzerothAICompanion_Collector/ProgressionCollectors.lua#L136), its evidence and its event triggers. Verify they never appear in Retail advice or panels.
* **Both.** Validate map hierarchy, floors, phase, coordinates and bounds. Use the existing four section statuses with explicit diagnostics for unsupported capabilities. A permanently absent optional feature must neither block all advice nor masquerade as zero. Preserve freshness, ownership and original observation times.
* **Registration.** Show product, realm and character at selection. Preserve [explicit registration](adr/0123-explicit-character-registration.md) across the entire application. A new product store must not restart first-character onboarding. A disk export cannot establish current login. A file-only experiment should use synthetic or explicitly selected test fixtures and cannot prove registration works.
* **Switching.** Stop old watchers and capture, release local views, clear transient overlays, separate general Chat and debug views, then bind the selected installation. Late requests may only affect their original validated scope. Switching cannot start inference, reset budgets or cause unchanged failed batches to retry. Keep normal supported major events, 15 seconds of quest quiet and existing manual actions.

## Map and navigation feasibility

| Component | Evidence to acquire for each edition | Safe behaviour when incomplete |
|---|---|---|
| Terrain and transport | Walkable geometry, direction, entrances, eligibility, portals, boats, flight access, cooldowns and transitions | Stop at the last verified leg. Never draw a straight line as a walkable path |
| Map tables | UI map hierarchy, world transforms, continent, phased duplicates and floors | Display only matching local coordinates. Do not guess cross-map placement |
| Zone POIs | Quest phases, services, nodes, restrictions and provenance | Omit uncertain markers. Retain a researched textual destination |
| World artwork | Corresponding image revision, mapping, zoom and redistribution rights | Omit mismatched artwork and pins |
| Instance atlas | Private floor IDs, image hashes, room polygons, boss bindings and objectives | Follow [ADR 0127](adr/0127-instance-quest-objectives.md). Never reinterpret floor points as outdoor coordinates |
| Flight catalogue | Node identities, faction and class restrictions, connections and learned access | Public nodes cannot establish unlocks. Unknown fare stays unknown. Never reuse fares between builds |
| Fishing catalogue | Applicable catch tables, skill rules, water type and dates | Keep character samples separate. No inferred catch table from another game |

**Candidate sources and gaps**

1. [Shortest Path Forever](https://github.com/cjber/shortest-path-forever) is the existing control. Similar geography is insufficient evidence for reuse. Verify every new dataset independently against matching public maps and manual journeys.
2. [HereBeDragons](https://github.com/Nevcairiel/HereBeDragons/blob/master/HereBeDragons-2.0.lua) provides a comparison for transforms. Test representative known landmarks including nested maps. Coordinate conversion cannot prove access or provide artwork rights.
3. [FarstriderLib](https://github.com/Deathwing/FarstriderLib) describes cross-product travel graphs. Its [separate data package](https://www.curseforge.com/wow/addons/farstriderlib-data) warrants a bounded offline evaluation. Verify actual edition coverage, source availability, licenses, data format, graph connectivity and walking precision. Use only reviewed declarative data through the existing managed pipeline. Never run downloaded Lua or install a second routing addon.
4. See [Retail source measurements](retail-data-sources.md) for Wowhead checks, DB2 joins and licensing questions.

For the Retail pilot, sample a starting zone, capital, cross-continent trip, locked flight, unknown fare, disconnected destination and multi-floor instance. Include a phased Retail location. Compare reached endpoints, actual access, erroneous connections and missing legs separately. A verified waypoint graph may support transport guidance while street-level walking remains unavailable. Report those as separate capabilities.

Preserve [startup update rules](adr/0124-automatic-external-resource-updates.md). Define the launch set explicitly before supporting multiple installed editions. A conservative proposal checks enabled products once per launch, deduplicates identical source revisions, fetches only detected public updates and retains Skip, failed names and manual diagnostics. Avoid extra polling on switches. No automatic software or addon updates. Any reduced bundle or different startup scope needs approval.

## Delivery plan and cost model

The following ranges are engineering judgement in person-weeks for one developer familiar with the project, including tests and review. They assume access to representative installed clients and volunteer manual testing, one active client, existing .NET 10 tooling, unchanged provider and available data for a small pilot area. They exclude calendar delays, legal review, licensing negotiations, acquiring new world-scale datasets and ongoing patch maintenance.

| Increment | Person-weeks | Deliverable and decision |
|---|---:|---|
| Discovery across both products | 1–2 | Verify installations and APIs, document policy questions, inspect data rights and compare a representative route. Stop any unsupported capability |
| Shared foundation | 2–4 | Installation selection, store isolation, manifest generation, request binding, source filtering and Forever regression fixtures |
| Retail pilot | 2–4 | Character, quests, bags, restricted-value handling, dated advice, matching links and a small sourced map sample |
| Combined validation | 1–2 | Switching, offline smoke, update isolation, packaging, diagnostics and manual acceptance |
| **Retail pilot with Forever regression testing** | **6–12** | Limited map sample. Full data acquisition and complete navigation remain separate |

Full parity has no defensible upper bound until the terrain, licenses, artwork and atlas are known. Estimate each component after importing one representative region. Separate fixed importer effort, validation per distinct map family, manual corrections per region, licensing and release storage. Record coverage by region and travel mode, including failures. Do not extrapolate a flat starting zone to a phased capital or an instance complex.

### First ten working days

1. Days 1–2. Record actual launcher product, marker, executable, TOC metadata, project, public build and ruleset evidence for the two target installations. Check source and policy constraints before enabling experimental collection.
2. Days 3–4. Compare synthetic Forever and Retail exports with identical GUID and numeric IDs. Verify separate histories, registration, pending batches, preferences and map layers. Make unsupported identity fail before persistence.
3. Days 5–6. After explicit installation authorization, manually inspect observed quest transitions in Retail and Forever, including missing fields. Validate a character with substantial quest history and many recipes. If client access is unavailable, record manual checks as pending.
4. Days 7–8. Prove matching item and quest citations and reject cross-edition links. Compare one route per product, one deliberate gap and one inaccessible transport. Document licenses and screenshot-free measurement results.
5. Days 9–10. Compare export sizes, collection time, map coverage and failures. Re-estimate development from the measured gaps before committing to a public schedule.

## Safety and verification

The [Blizzard EULA](https://www.blizzard.com/en-gb/legal/08b946df-660a-40e4-a072-1fbde65173b1/blizzard-end-user-license-agreement) addresses unauthorized software and data collection. The [UI Add-On Development Policy](https://us.forums.blizzard.com/en/wow/t/ui-add-on-development-policy/24534/1) covers free distribution, visible code, advertising and performance. Review the current regional terms, subscription-linked functionality and external visual transfer separately. Public API availability and a one-way design do not establish Blizzard approval. If applicability is uncertain, seek clarification before enabling the affected new integration. Keep initial technical testing on generated frames and supported saved observations. This is a risk assessment, not legal clearance.

Maintain read-only outward collection, no game input, no protected-value reconstruction, no hidden capture, no memory access, no packet interception and no automated gameplay. Preserve the existing Forever settings and addon display control. Keep the official Codex OAuth child process, OS credential storage and subscription path. No new credentials, billing provider or model request trigger is required by this design.

| Verification layer | Required evidence before claiming support |
|---|---|
| Automated collectors | Fixtures for missing functions, positional returns, inaccessible fields, nested restricted values, localized names, partial recipes, closed banks, duplicate events, quest abandon versus completion and unobserved caps |
| Import and isolation | Reject wrong installation, ruleset, same GUID across products, stale session, wrong baseline hash, delayed packets and late AI results. Preserve evidence and historical Forever data on rollback |
| Scale | [CollectorCore.lua](../addon/AzerothAICompanion_Collector/CollectorCore.lua#L333) and [ObservationProtocol](../src/AzerothAICompanion.Core/ObservationEngine.cs#L20) enforce 2,000,000 bytes. Test just below, at and above the limit, including multibyte names. Measure visual page count, dropped frames, recovery and the [360-second source bound](../addon/AzerothAICompanion_Collector/VisualContext.lua#L404). Never silently truncate or renew evidence |
| Advice | Fake providers and explicit conflicting sources. No foreign links, Legacy prompts or capability leakage. Check goal retention, event pacing, unchanged failures, no login or movement request, and independent Chat |
| Maps and updates | Wrong-edition cache, corrupt archive, unavailable source, previous generation, bundled fallback, cancellation, no automatic retry and no replacement of character proof |
| Release | Use the managed build and publish scripts, 20 GiB budget, staged dependency smoke and closed-target lease. Verify clean offline startup per claimed edition without developer caches or player data |
| Manual game validation | Separately record product, region, build, locale, enabled modules and observed results. Test login, reload, logout, changing character, quest hub, bank, profession, map, flight and instance transition. Exercise two open clients and reject ambiguous binding |
| Authenticated research | Separate authorized live check per edition. Require observed completed search and matching citations. Keep credentials and paid calls out of automated tests |

## Decisions for the Product Owner

* Decide whether a clearly bounded map pilot is useful before full route coverage. Retain the current full Forever release contract unless explicitly changed.
* Confirm one active installation and how existing shared preferences should apply across editions. The proposed default isolates new products and preserves existing Forever preferences.
* Decide on release size and offline coverage after measuring actual inputs. Retain one executable unless a later decision changes the delivery model.

This study inspected repository sources, public UI revisions and published documentation. No game installation, player data, OAuth session, executable, live provider request or in-game test was used. No application code or approved decision was changed.
