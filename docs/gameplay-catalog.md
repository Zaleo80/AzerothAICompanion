# Gameplay catalog and evidence register

Catalog version 1 • Reviewed 1 January 2027

[GameplayCatalog](../src/AzerothAICompanion.Core/GameplayCatalog.cs) is the authoritative vocabulary.
It separates 14 domains, 114 elements and 118 activity types from concrete content. A technique,
location, item or quest receives an identity and applicability from the current request's evidence.
The activity type gives the expected kind of target. It cannot confer ownership, provide an
unlock, establish difficulty or confirm progress.

## Compatibility

The 19 established review keys retain their original spelling and order. The four additions
cover creative play, events, challenges and the remaining PvE work. A review key groups
evidence for assessment. It does not replace the identity of an activity or a player's goals.

| Domain | Review keys | Scope to preserve |
| --- | --- | --- |
| G01 Character Development | CharacterDevelopment, Talents, Mastery | Skills, builds and learning have separate meanings. |
| G02 World Exploration | Exploration, Travel | Discovery and travel can each have independent value. |
| G03 Questing & Storytelling | Quests | Quest phase, repetition and story dependencies matter. |
| G04 PvE | Dungeons, Raids, Outdoor, PvE | Keep dungeons and raids distinct. Use PvE for other work such as Delves. |
| G05 PvP | PvP | A narrow mode preference stays narrow. |
| G06 Professions & Tradeskills | Professions | Fishing has one identity even when pursued for recreation or income. |
| G07 Equipment & Optimization | Gear, Maintenance | Maintenance remains a support check across plans. |
| G08 Reputation & Progression | Reputation, Legacy | Account and personal credit require separate proof. |
| G09 Collecting & Completionism | Collections | Ownership, usability and collection credit differ. |
| G10 Economy & Trading | Economy, Inventory | Inventory remains a support check. Banked resources are separate. |
| G11 Social & Community | Social | Forming a group does not prove attendance or access. |
| G12 Lifestyle & Creativity | Lifestyle | Housing and Camping have separate implementations. |
| G13 Events & Special Activities | Events | Check region, phase and dates for each occurrence. |
| G14 Challenges & Alternative Playstyles | Challenges | Voluntary restrictions and game rules have separate sources. |

An old key is an alias for its own matching element when projecting historical records.
Keep the original value alongside any projection. For instance, an old Outdoor review
does not by itself establish combat, a creature, or a destination. New records can explicitly
identify open-world combat. Related domains describe additional contexts only. They never
create extra work, add goal weight or propagate a prohibition. Unresolved old keys stay
unresolved. When changing a saved ID, retain its historical meaning and provide an explicit
versioned reader. Never recycle it.

## Reading the evidence register

[GameplayCoverage.Register](../src/AzerothAICompanion.Core/GameplayCoverage.cs) projects
one row per element and requested client key. The two profiles below produce 228 rows.
These are the repository's [collector API declaration pins](../CONTRIBUTING.md), not observations of a running client.

| Fixture profile | Source declarations | Specific observation paths |
| --- | --- | --- |
| `Forever/1.60.1/71619` | [Forever pin](https://github.com/Gethe/wow-ui-source/tree/2b3f09328bec9bc7ccc08aa3a15090d0307d86ac) | Shared sections and Legacy trees and challenges |
| `Retail/12.1.7/71586` | [Retail pin](https://github.com/Gethe/wow-ui-source/tree/1b7e7107d1f403ecbffa334516e711861f8eb15e) | Shared sections, campaign, world quest, season, currency, upgrade and specialization observations |

To inspect the matrix locally in a debugger or a synthetic test, enumerate
`GameplayCoverage.Register(GameplayCoverage.Forever, now)` and
`GameplayCoverage.Register(GameplayCoverage.Retail, now)` with a Unix UTC timestamp.
Never include this entire inventory in an assessment. Resolve a real snapshot through
`GameProduct.ResearchContext` and `SqliteKnowledgeStore.ClientKey` before using its observations.

- The row key combines client and element. Each activity in the row carries its own ID,
  label and target type. The row also identifies prerequisites, timing, verification owner,
  applicable observation section, source lead, review date and next check.
- Implementation restrictions use the reviewed client lines only. Unrecognized or missing
  versions and malformed builds yield no register rows. A different build still requires
  exact-build evidence for content, access, status and provenance. The register never
  shares an observation or public record from another build.
- **Blocked** covers other-edition, excluded and planned implementations.
  **Conditional** means intent, a relevant collector path or a public source can be checked.
  **Unverified** includes unresolved mappings held for review. Only a
  grounded candidate with validated current facts can be selected.
- An observation lookup points to a section in the immutable `observations` dataset.
  Missing rows, older windows, restricted fields, filtered lists and partial rosters do
  not prove absence. A lookup lead may provide only one input. For instance, a character's
  skill row cannot identify a currently available gathering node.
- Public editorial sources have **unknown publisher builds** and no runtime validity period.
  Treat these as paths for verification. A recommendation needs applicable observed evidence
  or completed, cited research under the existing expiry rules. A present-day event requires
  its actual region, phase, window and reset. A historical reference cannot activate it.

### Coverage after the gap review

The [implementation decision](adr/0154-gameplay-evidence.md) assigns a first
verification route to each of the [78 original fixtures](gameplay-gap-audit.csv).
These totals count verification paths and exclusions. They do not measure live availability.

| Profile | Conditional | Blocked or planned | On hold | Total |
| --- | ---: | ---: | ---: | ---: |
| Forever 1.60.1 build 71619 | 96 | 16 | 2 | 114 |
| Retail 12.1.7 build 71586 | 106 | 7 | 1 | 114 |

### Historical baseline before the gap review

The register was enumerated for both pinned API profiles on 1 January 2027.
Each cell counts elements. Conditional means that there is a starting point for
verification. The totals do not measure verified playable activities.

| Profile | Conditional | Blocked or planned | Unverified | Total |
| --- | ---: | ---: | ---: | ---: |
| Forever | 59 | 14 | 41 | 114 |
| Retail | 70 | 7 | 37 | 114 |

These are the unresolved rows in that snapshot. The edition-specific columns
identify where a verification lead is missing. They do not establish which
edition offers the mechanic. Some rows concern subjective preferences that
require a player's own description rather than a new collector.

| Domain | Missing in both registers | Additional Forever gaps | Additional Retail gaps |
| --- | --- | --- | --- |
| G01 | Mastery, Alts | Specializations | |
| G02 | Secrets, RareCreatures, Treasures | | |
| G03 | | Campaigns, Lore | |
| G04 | Outdoor, Elites | | |
| G05 | WorldPvP, Duels, RatedArenas, RatedBattlegrounds | | PvP, Battlegrounds, PvPRanks |
| G06 | SupplyCrates | ProfessionSpecializations | |
| G08 | | SeasonalProgress | |
| G09 | Collections, PetBattles, Transmog, Appearances, Toys, Achievements | | |
| G10 | Trading, CraftingServices, Mail | Currencies | |
| G11 | Social, Guilds, Friendship, Mentoring | | |
| G12 | Creativity, Roleplay | | |
| G13 | DarkmoonFaire, WorldEvents, Competitions, CommunityEvents | Holidays | |
| G14 | Speedruns, ChallengeRuns, VoluntaryRules | | |

## Source register

The following sources establish the subjects worth checking. They cannot establish
a character's eligibility. IDs correspond to the register's optional Reference field.

| ID | Reference and boundary |
| --- | --- |
| F-Launch | [Blizzard's Forever launch overview](https://news.blizzard.com/en-us/article/24315820/world-of-warcraft-forever-now-live) describes leveling, zones, character options and quests. |
| F-Roadmap | [Forever roadmap](https://news.blizzard.com/en-us/article/24303862/world-of-warcraft-forever-whats-next-panel-recap) identifies instance and battleground work. Check each release phase. |
| F-Camp | [Forever Camping overview](https://www.wowhead.com/forever/guide/camping-overview-unlock-rewards) and the [launch description](https://news.blizzard.com/en-us/article/24315820/world-of-warcraft-forever-now-live) describe campsite features. No dedicated campsite state is collected. |
| F-Legacy | [Legacy overview](https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system) and [character-specific uses](https://news.blizzard.com/en-us/article/24315821/wow-foreverwhats-new-and-what-feels-familiar) distinguish shared progress and personal choices. |
| F-Combat | [Forever PvP guide](https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards) is a lead for modes, ranks and rewards. |
| F-Rules | [Blizzard's Hardcore announcement](https://news.blizzard.com/en-gb/article/24319210/the-world-of-warcraft-forever-hardcore-ruleset-goes-live-4-february) describes the ruleset and Self-Found. The planned block ends at 23:00 UTC on 4 February 2027. After that the state returns to unknown until live evidence confirms it. |
| R-Home | [Midnight Housing](https://news.blizzard.com/en-us/article/24230692/midnight-come-home-to-azeroth-with-housing) documents homes, decoration and neighborhoods. No dedicated housing section is collected. |
| R-Warband | [Blizzard's Warband introduction](https://news.blizzard.com/en-gb/article/24115313/get-the-band-together-for-warbands) describes sharing. Verify current scope for each reward. |
| R-Season | [Midnight season 2](https://news.blizzard.com/en-us/article/24315651/complete-your-wow-midnight-season-2-tasks-before-time-runs-out) describes limited rewards, Delves and Labyrinths. Check season and mode at the time of the request. |
| R-Hunt | [Midnight Prey](https://news.blizzard.com/en-us/article/24262569/hunt-or-be-hunted-with-the-prey-system-in-midnight) introduces hunts. No direct observation of access is assumed. |
| R-Patch | [Wowhead 12.1.7 overview](https://www.wowhead.com/guide/midnight/patch-12-1-7-overview-features-activities-rewards) identifies campaign and event leads. The [Eclipse roadmap](https://news.blizzard.com/en-us/article/24317870/eclipse-and-the-road-ahead-for-the-worldsoul-saga) concerns a later release. |

## Outstanding verification and fixtures

Use each row's FixtureId as the positive lookup case and the same element with a
mismatched client as its isolation case. [GameplayCatalogTests](../tests/AzerothAICompanion.Tests/GameplayCatalogTests.cs)
checks aliases, ancestry, unsupported clients, the announcement boundary, repeated edition
switches and the existence of the referenced Lua collector functions. A synthetic lookup
test confirms structural coverage only.

| Gap | Owner | Next verification |
| --- | --- | --- |
| Creative state, community participation and self-imposed restrictions | Research and player intent | Distinguish a player's stated goal from confirmed ownership or membership. Verify public requirements separately. |
| Events, reset windows and announced rulesets | Research | Verify region, active phase, access and expiry. Never promote a release date alone. |
| Missing or partial professions, collection, roster and lockout observations | Collector | Confirm the exact supported public APIs and add edition-specific positive, restricted and missing fixtures before expanding capture. |
| Rewards and shared credit | Host validation | Check the selected character, ruleset, objective scope and actual reward source. |
| Both live client builds | Field verification | Compare supported observations with the register. Report actual in-game behaviour and authenticated research separately from synthetic tests. |
