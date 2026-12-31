# Retail and Forever release readiness

Assessment of 0.9.2 at commit `3f741db`, 2026-12-22. This is a proposed work order for the Product Owner. No release, version change or scope change is authorized by this assessment.

The [product brief](project-brief.md) calls for useful advice paired with a map. [ADR 0128](adr/0128-retail-and-forever.md) accepts different levels of reference coverage for the two games. My proposed minimum is that a player can follow a sourced next step in either game, see what is known about the journey and resume after switching characters without losing or mixing progress. A missing route must be obvious.

## Edition isolation and the current development build

See the [functional coverage comparison](retail-parity.md) for updated measurements
and the remaining differences in the current checkout.

The counts below describe the earlier baseline. For the additions, source boundaries and remaining tests see
[Retail data and isolation checks](retail-isolation.md). The terrain preview is experimental. It does not establish
full walking coverage or a release decision.

## What is already available

Both products use the same companion, per-game collector installation, one active connection, per-character goals and plans, Chat, observations, saved baselines and visual updates. Retail has a separate identity namespace, atlas, update path, item and quest links, and product selection in the intelligence protocol. [Retail tests](../tests/AzerothAICompanion.Tests/RetailTests.cs) and [active character tests](../tests/AzerothAICompanion.Tests/ActiveCharacterTests.cs) cover these paths in part with fixtures. The supported Retail client in [code](../src/AzerothAICompanion.Core/GameProduct.cs) is 12.1.7, interface 120107. Check the actual live client again before distribution.

### Measured offline coverage

Counts come from the bundled [Retail atlas](../src/AzerothAICompanion.Core/RetailAtlas.cs) loaded without downloaded generations. The [archive](../vendor/retail/references.zip) identifies DB2 build 12.1.7.71586. Its SHA-256 is `49B112D4F8E2045A54773DE172B70C9238191E9C581238E0F027DDBEC4423C59`. No live sources or game accounts were queried for these counts.

| Area | Forever | Retail | Consequence |
|---|---|---|---|
| World maps | 53 base catalogue entries with bundled artwork | 398 world entries. 313 have a candidate artwork URL, across 211 distinct URLs | First use can be schematic. Test downloaded artwork and fallback separately. |
| Instances | 82 base floor entries with artwork, plus guide and room support where available | 261 dungeon and 225 raid floor entries, 973 boss markers. Only 8 floors have an artwork URL | Most floors are schematic. Multi-floor images cannot be inferred. |
| Points of interest | Base maps, public updates and eligible gathering layers | 5,117 POI lookup records. Static world maps contain 182 dungeon-category pins and 185 landmarks across 137 maps | Many records have no safe placement. Observed, learned and researched pins are additional layers. |
| Travel | Native walking grid and directed transport, subject to eligibility | 1,485 named taxi references, 682 with map coordinates. 123 non-walking transport records. No verified walking grid | Treat each connection as conditional. Verify personal access, phase, costs and transfers. |
| Professions and fishing | Eligible gathering layers and bundled catch samples | Shared skill and recipe collection, no gathering categories in the static atlas and no bundled catch samples | Verify actual ranks and recipes. Missing data must stay unknown. |

These are catalogue counts. An artwork URL does not establish a successful download or correct alignment. A boss marker does not prove a kill. A named taxi node does not establish usable access. The two games have different map structures, so a combined parity percentage would mislead.

## Implementation follow-up

The [phase 2 collector audit](retail-collector-audit.md) records the current development coverage, limits and remaining live checks.

The [game research tests](../tests/AzerothAICompanion.Tests/GameResearchTests.cs) exercise the provider payload and edition checks with synthetic observations. Character requests carry the observed game, version, build, interface when known and Wowhead edition. General chat has no assumed build. The host rejects citations with a recognized edition conflict before accepting a reply. A matching URL cannot establish build compatibility. Review the content and patch history of the actual sources during live acceptance.

Players can browse, use and compare their own local characters, quests, maps and preferences. The publication check applies to outgoing code and distributable artifacts. It must keep private player records out of those artifacts without limiting local use.

The four findings below describe the original 0.9.2 baseline. The working tree now uses the request's Retail atlas for continent selection and the compact taxi index, displays directed public links and learned taxi points, validates Retail quest markers against the active floor, and rotates cached artwork checks across launches. The atlas counts above remain baseline measurements. New public transport departure landmarks change the displayed pin count. Live validation is still required.

## Original findings and verification scenarios

| Order | Finding and player impact | Acceptance check |
|---|---|---|
| 1 | [Advisor](../src/AzerothAICompanion.Core/ChatGptAdvisor.cs#L65) calls [navigation context](../src/AzerothAICompanion.Core/NavigationRequestContext.cs#L22) without Retail map links. The default geography passes a [Forever-only check](../src/AzerothAICompanion.Core/PublicReferenceVersions.cs#L10). Retail loses continent detection, intermediate map context and some hearthstone alternatives. | Use the same immutable Retail hierarchy as the request. Verify a local trip, a two-continent trip, an eligible bind and an unreachable destination. Check the actual request payload, map labels and absence of Forever references. |
| 2 | [Flight planning](../src/AzerothAICompanion.Core/FlightReferences.cs#L41) reads the Forever catalogue and returns no compact reference for Retail. The separate atlas lookup still works. [Travel view](../src/AzerothAICompanion.Bridge/TravelMapPage.cs#L33) lists learned points without the equivalent connected journey. | Trace one usable transfer end to end. Preserve the difference between public endpoints, learned flights and a quoted fare. Test blocked access, one-way travel, an unknown price and insufficient funds. Keep the payload compact. |
| 3 | [Instance quest pins](../src/AzerothAICompanion.Bridge/InstanceMapCatalog.cs#L254) use the Forever-only check. A Retail boss can be visible while the related progression objective is missing. Chat pins use a separate path. | Resolve validated Retail floor and boss identities. Test two floors, a wrong floor, an ambiguous floor and a matching numerical ID in the other product. Keep private positions off outdoor maps and separate from completion. |
| 4 | [Artwork checks](../src/AzerothAICompanion.Bridge/RetailMapImage.cs#L226) take the first 70 cache entries. A larger cache can repeatedly miss the same maps. Cached receipts also depend on an exact atlas build. | Test more than 70 entries, a build change, missing ETags, a corrupt file, Skip and offline restart. Maintain bounded checks and show incomplete coverage. Verify that each eligible entry can be reached over successive launches or via manual review. |

Keep the Forever terrain guard in place. Apply any Retail eligibility changes to specific product-owned references. Test that browsing and changing products create no inference requests.

## Confirmed gameplay checks

**Passed — automatic game detection and switching.** The Product Owner tested automatic recognition of both Forever and Retail and confirmed reliable switching between them. The exact client builds, locale and whether both clients were running simultaneously were not recorded.

## Remaining release checks

Record a pass, failure or explicit scope decision for each row, with the tested build, interface, locale, scenario and redacted result. Preserve original evidence privately. Repeat affected checks after changes.

| Check | Evidence required before recommending release |
|---|---|
| Collection in both clients | Authorized install, login, reload, logout, fresh saved baseline, incremental visual updates and recovery from missed frames. Check quest bursts, inventory, equipment, talents, reputation, character bank, profession rows and recipes. Missing or restricted values remain unknown. |
| Local use and upgrades | Upgrade an existing 0.9.2 profile and start a clean profile. Confirm the simultaneous-client scenario, account changes and restoration after restart. Verify access to saved characters, quests, maps and preferences, including local comparison. Confirm that each selected character retains the correct observations even when identifiers overlap. |
| Text and map agreement | In each game, try a starting zone, capital, cross-continent trip, unusable transfer, detour and instance transition. Include a phased Retail location and a floor change. Compare displayed text, marker, actual entrance, next action and completion. Check that unavailable geometry leaves a visible gap. |
| Personalized advice | For each game, record one goal and a hard limit. Trace the first recommended action to that goal, a relevant observation and any applicable cited fact. Change the goal or an eligibility condition and check that the next assessment respects the change. Verify that account credit alone cannot prove personal completion. |
| Authenticated research | Use the official worker and actual subscription sign-in. Verify observed search completion and matching product citations for an item, quest and travel question per game. Check advice and Chat separately, including recovery after failure. |
| References and publication | Review source provenance and redistribution permissions for bundled inputs and artwork. Resolve outstanding items by review or exclusion. Validate each product's reference bundle, update rollback, attribution, source archive and privacy checks. See [source review](retail-data-sources.md) and [release inputs](../vendor/public-references/README.md). |
| Official package | Repeat .NET 10 Release tests and stage the exact candidate with the pinned native worker. Verify the digest, smoke report with native intelligence enabled, offline first start, actual sign-in and operation on clean Windows without developer tools. Check preservation of the previous package and player data. |

The [Windows run](https://github.com/Zaleo80/AzerothAICompanion/actions/runs/51117085445) passed 1,707 tests and 28 storage checks. Its [workflow](../.github/workflows/ci.yml#L20) uses `-LocalOnly`. [Native validation](https://github.com/Zaleo80/AzerothAICompanion-Intelligence/actions/runs/51100198821) is separate. A local 0.9.2 native smoke report exists. These results leave the combined live scenarios above open.

## Product decisions

1. Decide whether verified destinations and conditional travel instructions meet the first release promise. If full walking parity is required, first prove a usable, distributable Retail terrain source in one region. Include phased terrain, a blocked path and an actual transfer before committing to broader coverage.
2. Select representative Retail journeys for artwork, instance and POI acceptance. Prioritize missing or misleading pins on those journeys over total record count. Include a clear availability indicator for schematic maps, partial journeys and unknown access.
3. Decide which Retail-specific progression systems the first release should cover. Candidate follow-ups include renown, seasonal objectives, Mythic+, Delves, weekly rewards, equipment upgrades and profession specializations. Verify supported observations before adding any. Character bank coverage excludes account storage. Forever Legacy systems have no direct parity requirement.
4. Keep optional extensions separate unless explicitly included in the release promise. Examples include comprehensive instance art and room outlines, gathering datasets, fishing samples and terrain-dependent mailbox proximity hints. Document accepted differences in the player-facing feature matrix before distribution.
