# Quest planning and source review

Reviewed 2026-12-25. This is a host-side knowledge projection under ADRs 0092,
0129 and 0134. It does not change the worker protocol, start searches or add
a runtime dependency. A fresh profile can have no chains. The first authorized
research turn can use its findings immediately in advice. Accepted, cited
findings become available to the graph on the next request.

## Source and compatibility decision

* [Forever Quest Chains](https://www.curseforge.com/wow/addons/forever-quest-chains)
  lists GPLv3 and Forever 1.60.1. The [OneMoreQuest addon license](https://github.com/Vidlec/OneMoreQuest/blob/545ae7fc2398831cb42b7fe25b2e22e53e2a237d/addons/OneMoreQuest/LICENSE.md)
  contains GPLv3. Its [database adapter](https://github.com/Vidlec/OneMoreQuest/blob/545ae7fc2398831cb42b7fe25b2e22e53e2a237d/addons/OneMoreQuest/Data/Database.lua)
  expects QuestieDB. Its [dungeon grouping](https://github.com/Vidlec/OneMoreQuest/blob/545ae7fc2398831cb42b7fe25b2e22e53e2a237d/addons/OneMoreQuest/Quests/DungeonRuns.lua)
  illustrates why an outside hand-in can separate visits. No addon code or assets were copied.
* [QuestieDB v1.1.16 licensing](https://github.com/Questie/QuestieDB/blob/5a68449a377a079b5266ded5ce8bcc132586de17/LICENSE.md)
  defers to individual notices and [Questie licensing](https://github.com/Questie/Questie/blob/master/LICENSE.md)
  for imported material. The maintainers support GPLv3 reuse but do not
  guarantee consent from historical contributors. No blanket redistribution
  clearance was established. No QuestieDB records, translations, Lua or
  generated derivatives ship with this feature.
* The [Forever conversion manifest](https://github.com/Questie/QuestieDB/blob/5a68449a377a079b5266ded5ce8bcc132586de17/data/Forever/conversion.json)
  targets 1.60.1.69893 from Era 1.15.9.69722. This is conversion provenance,
  not a current-build guarantee for every quest. The companion reference
  bundle reviewed here targets Forever 1.60.1.71542. The raw Forever quest
  file had 4,244 numeric rows and SHA-256
  621d4a1670232c047e7d171d8f1fdbd31581458935ee59dd70836016838dc942.
  [Generation](https://github.com/Questie/QuestieDB/blob/5a68449a377a079b5266ded5ce8bcc132586de17/docs/forever-data.md)
  applies additional corrections. Reading the raw table alone would lose them.
  Neither that table nor the Forever addon establishes Retail coverage.

## Automatic external updates

The first supported character for each edition per launch starts a bounded
revision check. A compatible published release newer than the installed
version, including the first verified release for an empty cache, is offered
to the existing startup download window. Skip cancels pending work. Failed
or unknown checks never authorize a download. No automatic retry occurs
during that launch. Help → About → External updates supports manual checks,
fetches, publisher links and failure details.

* Forever uses [CFWidget project metadata](https://api.cfwidget.com/1885474)
  for the CurseForge project ID, stable file ID, version, client and size.
  Only the fixed Forge CDN path for that ID and version is accepted. The
  initial release is pinned below. For newer releases CFWidget supplies no
  publisher SHA-256. The companion computes the digest locally for cache
  integrity and checks both faction tables, schema and client manifest.
* Retail checks the [GitHub release feed](https://api.github.com/repos/wheelbarrel00/EverythingQuests/releases/latest)
  for a stable version, fixed repository asset URL, size and SHA-256.
  The Retail manifest and Midnight tables must remain compatible.

Each download is capped at 20 MiB and read as data only. The companion
stores original bytes by digest and atomically switches the current receipt
under QuestChains in the state directory, separately for each edition. The
previous valid generation and original manually supplied ZIPs remain available
as fallbacks. An archive is never installed or executed. Updating references
does not request advice or renew any character evidence. The opt-in public
feed test uses AAC_TEST_QUEST_FEEDS=1 with temporary storage.

## Forever research leads

Both linked addons target Forever. [OneMoreQuest](https://github.com/Vidlec/OneMoreQuest)
uses QuestieDB at runtime. [Forever Quest Chains 1.1.0](https://www.curseforge.com/wow/addons/forever-quest-chains/files/10585054)
is self-contained. Its TOC declares interface 16001 and GPLv3. Its schema 1
faction files identify the same QuestieDB commit above and Questie 12.22.0's
blacklist. The Alliance and Horde tables contain 3,923 and 3,636 quest rows
respectively, with overlapping IDs. The archive has no exact client build.

For an offline fallback, keep the original ForeverQuestChains-1.1.0.zip
in the companion state directory (normally Data). Leave it zipped. The pinned
SHA-256 is C8D765D2177A5ED5594AE81A09FB3FD772FB68DB438900FC7418580390EE2B84.
Manual archives remain untouched. The collector supplies
the numeric class and race from UnitClass and UnitRace. Missing IDs exclude
restricted candidates. Missing faction, incompatible version, unknown client
or a changed archive yields no leads. For a local integration check, set
AAC_TEST_FOREVER_CHAINS to a directory containing just the pinned archive
before running the contributor suite. Ordinary tests use synthetic tables.

Forever 1.60.1 uses its own questLeads dataset. Up to 32 entries each
for active quests, class quests and dungeon candidates are retained per
request. The latter two groups look up to ten levels ahead. Faction files
associate entire chains with dungeon maps. This does not prove that a
specific objective requires entry. These IDs can guide an existing search
only. They cannot enter the graph, establish a citation, satisfy a
prerequisite or change progress. Current-build research must independently
establish each fact. Retail uses the shared graph with Retail evidence only.

## Retail research leads

For a Retail 12.1.7 offline fallback, place the original [EverythingQuests-v2.39.0.zip](https://github.com/wheelbarrel00/EverythingQuests/releases/download/v2.39.0/EverythingQuests-v2.39.0.zip)
in the same state directory (normally Data). Keep the original filename and
leave it zipped. No installation of Everything Quests or its tracker is needed.
The [release](https://github.com/wheelbarrel00/EverythingQuests/releases/tag/v2.39.0)
is 10,435,282 bytes with SHA-256
8b4a5fc3cf1cf66bcdf46bd7dc9bd08b8b62d11d187800e9a3625e901d2f40ca.
Modified manual archives and incompatible clients supply no leads.

The [tagged license](https://github.com/wheelbarrel00/EverythingQuests/blob/3c4f76c170836fb1f24477acbec2edcf2402b029/LICENSE)
is MIT, copyright 2026 Wheelbarrel00. The adapter is independently written.
No upstream code or tables ship with it. Preserve the copyright and permission
notice with any future distribution of substantial MIT material. This review
does not extend the MIT license to third-party assets or databases.

The [Retail manifest](https://github.com/wheelbarrel00/EverythingQuests/blob/3c4f76c170836fb1f24477acbec2edcf2402b029/EverythingQuests.toc)
includes interface 120107. No exact publisher build is asserted. Only the
seven Midnight overlay files listed there are read as literal numeric data.
The separate Catalyst table identifies older 12.1.5 inputs and is excluded,
as are coordinates, names, client-only quest lines and other editions.
The [upstream reader](https://github.com/wheelbarrel00/EverythingQuests/blob/3c4f76c170836fb1f24477acbec2edcf2402b029/Modules/ChainGuide/Database.lua)
indexes connections by destination. The adapter preserves incoming and
outgoing links per diagram, including optional and breadcrumb hints.

The 67 diagrams contain 584 memberships across 583 distinct quest IDs and
677 directed links. This is partial Midnight coverage. Look up questLeads
by id quest:N. Active and Related highlight observed quests and immediate
neighbors. Other lines remain searchable as Chain. These diagrams do not
establish class or faction eligibility, dungeon entry, completion, or which
branches are mandatory. The shared planner requires independently cited
current-build facts for those decisions. To exercise the real archive in
tests, point AAC_TEST_RETAIL_CHAINS at its containing directory.

## How to inspect a plan

Use the existing game_data_query tool with dataset questPlanning. The request
summary under priorResearch.questPlanning lists nearby class milestones by
level, regional pickups to verify, and candidate visit groups. All results are
conditional. The outer questPlanning field continues to describe quest difficulty.

| Question | Filter |
| --- | --- |
| Which steps precede this quest and what follows it? | id = quest:N |
| Which class milestones are known? | category = Class |
| Which objectives belong to a dungeon? | instance = zone:N |
| Which pickups are associated with a region? | text = zone:N, then check pickupZones |
| What supports an edge? | dataset = knowledge, id = the cited fact ID |

Only current, scoped facts for the observed edition, version and build enter
the projection. An unknown restriction, branch, progress flag or missing
source calls for verification. A class minimum can be in the future. An
unlock alone does not establish a mandatory prerequisite. Multiple one-of
edges describe a single alternative set. More complex conditions must stay
outside this representation. History never marks a checklist complete.

Visit numbers are lower bounds from the start of the evidenced mandatory
chain. Parallel paths use their maximum exit count. An objective with a
verified outside hand-in adds a visit only to its successors in that instance.
Unknown exits, group readiness, travel feasibility, budget and player goals
still require assessment. Cycles or traversal beyond 48 nodes suppress the
order and visit estimate. Querying the graph confers no search receipt or
citation credit. The underlying knowledge facts retain URLs and expiry.
