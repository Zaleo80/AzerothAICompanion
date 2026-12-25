# Retail collector audit

Phase 2 covers the development collector 0.6.48. The application version stays unchanged. The API reference is the [12.1.7 generated interface documentation](https://github.com/Gethe/wow-ui-source/tree/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated). Check the installed client, interface, build and locale again during live validation. Signatures and simulated calls cannot establish which fields are loaded for a specific player.

## Shared coverage

The shared registry has 28 collectors. Mainline retains 27, including location in the telemetry channel. Forever keeps its Legacy collector. The separate map observation and visual transport use the same export boundaries as before.

| Existing collectors | Retail coverage and limits |
|---|---|
| client, character, statistics | Mainline 120107 and version 12.1.7, original build, player identity, class, specialization, role, primary stat, resources and public attributes. Restricted values remain unknown. |
| location, discovery, travel | Current map, visible overlays, observed flight access, prices and bind information. Public map markers alone cannot prove access. Coordinates stay out of advice. |
| quests, completedQuests | Active objectives, story and campaign metadata, frequency, scaling, task and account flags. Historical and account flags cannot establish a personal turn-in. |
| inventory, equipment, equipmentSets | Carried items, reagent bag when identified, gear, sets, durability and instance level when available from a link. Retain the original item-info level. Missing set locations remain unknown. |
| bank, merchant, trainer, auctions | Character bank tabs and player-opened windows or search results. Preserve dated observations. No account bank enumeration, automatic search or transactions. |
| professions, recipes | Visible skill lines and positively observed learned recipes. Add skill line, skill-up, first craft and quality fields when supplied. A filtered list cannot establish absence. |
| reputation, talents, spells | Visible reputation including account scope, active trait trees and visible player spellbook. Hidden rows and flyouts can be absent. |
| mounts, companions, stablePets, titles | Bounded journal observations, positive title unlocks and stabled pets when viewable. Ownership cannot establish usability or a personal unlock date. |
| party, progression, activities | Roster roles, current instance, loaded lockouts, honor, reset times and display season. Check up to 128 Traveler's Log entries for tracked or in-progress objectives and keep up to 12 reward thresholds. A location cannot establish a clear. |
| legacy | Forever only. Mainline excludes the collector and Legacy achievement handling. |

## Additional Mainline observations

[RetailCollectors.lua](../addon/AzerothAICompanion_Collector/RetailCollectors.lua) registers nine sections under the existing client gate. Each is partial or unavailable. Counts below are scan limits. Empty or truncated results cannot prove absence.

| Section | Supported observations |
|---|---|
| campaigns | Up to 48 available campaigns with state and current chapter when known. |
| worldQuests | Up to 64 current-map task rows checked for world quest classification and map identity. Keep observed expiry where known. Recheck eligibility and time before relying on an offer. |
| renown | Up to 64 major factions with unlock state, level, progress and threshold. |
| currencies | Up to 160 visible rows checked for discovered currencies. Keep weekly caps, account scope and transferability separate. |
| weeklyRewards | Up to 32 Great Vault activity slots, thresholds and reward availability. No claim inferred. |
| mythicPlus | Season, score, paired keystone map and level, and up to 32 run rows checked for completed runs this week. |
| delves | Loaded season, active tier, suggested item level and faction. No completion inferred. |
| professionSpecializations | Up to 64 skill lines, 32 visible expansion rows in the open profession and 12 specialization tabs per line. Preserve positive ranks and available knowledge separately. |
| itemUpgrade | Currently selected item during a confirmed interaction, up to 20 levels and eight currency costs per level. No suggested purchase or affordability inference. |

The [regression tests](../tests/AzerothAICompanion.Tests/RetailCollectorTests.cs) use simulated public APIs. They exercise the registry, export, Windows parsing, compact summary, dated detail lookup, unavailable fields and event isolation. Refresh notifications do not introduce advice triggers. Existing event handling, export size limits and original evidence remain in effect.

## Specialized map layers

The [Retail area POI interface](https://github.com/Gethe/wow-ui-source/blob/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated/AreaPoiInfoDocumentation.lua)
returns separate ID lists for events, Delves, dragonriding races and quest
hubs. Check up to 64 rows per list and 256 general landmarks on the current
map. Read each matching POI once across these layers. Skip locked markers,
unreadable fields and invalid positions. Require a positive observed lifetime
for timed pins. Event markers also require the current-event flag and a
known expiry. This conservative rule omits events without a readable timer.
Each list has its own availability status. A failed layer does not discard
other successful layers. Forever retains the original general landmark API.

Use the Landmark filter and preserve the specific type in the displayed name.
A current observation takes priority over a matching public landmark on the
same map. A journal entrance takes priority over a generic marker with the
same area POI ID. These positions do not establish quest acceptance, activity
completion or travel access. They create no new advice triggers.

## Observed instance entrances

The [Retail Encounter Journal API](https://github.com/Gethe/wow-ui-source/blob/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated/EncounterJournalDocumentation.lua)
supplies individual entrance IDs, names, map positions and journal IDs.
Check up to 64 current-map entries. Skip unreadable or out-of-frame rows.
Only the map export carries these markers. Windows resolves the journal
identity through the current build's JournalInstance and Map tables.
The selected entrance can open the first catalogued floor locally.
This selection cannot establish the player's floor, access or progress.
An observed entrance supersedes a matching public pin in map display
and search. Other confirmed entrances with distinct IDs remain separate.

## Timed map offers

[QuestTaskInfo](https://github.com/Gethe/wow-ui-source/blob/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated/QuestTaskInfoDocumentation.lua)
returns [QuestPOIMapInfo](https://github.com/Gethe/wow-ui-source/blob/1b7e7107d1f403ecbffa334516e711861f8eb15e/Interface/AddOns/Blizzard_APIDocumentationGenerated/QuestInfoSharedDocumentation.lua)
rows for the requested map. Only the map channel retains task positions.
Require a matching current map, world quest classification, readable name,
normalized coordinates and positive remaining seconds. The map layer and
observation section share a 64-row scan limit per read. Missing or restricted
locations do not suppress a readable strategic offer.

The Windows map treats timed offers as landmarks. A regular quest marker
with the same ID takes priority. An offer has no actionable quest ID,
route destination or completion effect. Expired offers disappear on refresh
and from newly captured map lookups. A selected search marker clears if
the offer expires or disappears. Original observations remain available
with their own expiry and timestamps.

## Live checks still needed

1. With an authorized installation, compare a fresh login, reload, visual changes and saved logout against the actual UI. Verify export size and frame time with a large quest and recipe history.
2. Compare personal, account-wide, collapsed, expired and restricted rows. Check a zone transition, a weekly reset and the difference between an offered and accepted world quest.
3. Open and close professions, bank, stable, item upgrades and trade windows manually. Compare filtered and linked lists. Check partial data with a low-level character and a character with seasonal progress.
4. Verify the Forever Legacy path separately. Keep player evidence local and publish only synthetic or redacted results.
