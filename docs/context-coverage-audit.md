# Imported context coverage audit (2026-11-30)

## Bag-space advice

The local persisted state and the last assessed inventory both contain carried items but no
`bags`, `totalSlots`, `occupiedSlots` or `freeSlots`. The saved Gear paragraph explicitly reports
unknown bag capacity and trainer prices. This is a real observation gap, not evidence of full bags.
The current collector already exports capacity independently of pending item details; the installed
addon files match the source. The imported payload still has the earlier schema shape, consistent
with addon code awaiting manual reload/login or an older export still being imported. File equality
does not establish which code is loaded in the game. The exact cause requires a new complete export.

Provider instructions now prioritize constructive actions supported by observations and cited
research, retain confirmed fields from partial sections, and omit routine missing-data reports.
Unsupported purchases, training claims and inventory detours are omitted. One essential clarification
may be asked in Chat when the player's request cannot otherwise be answered. Missing values are
never fabricated, treated as zero or converted into reassurance. The shared instructions covered the subscription provider and the then-supported optional
API-key providers. [ADR 0061](adr/0061-chatgpt-subscription-only.md) subsequently removed the
API adapters; the ChatGPT subscription instructions retain these evidence boundaries.

## In-game context coverage

Read-only inspection of the local SQLite character state found client Forever 1.60.1 build 71139,
Interface 16001. The exported snapshot is dated 14:03 CET; the latest assessment is dated 13:45 CET.
These are observations from the saved state, not a new in-game test or current real-time measurements.

| Context | Observed coverage | Follow-up |
| --- | --- | --- |
| Identity, level, XP, carried money | Present | Use the snapshot and its date. |
| Active quests, objectives, historical completion flags | Present | Preserve the distinction between objectives, lifecycle events and historical flags. |
| Equipped items and carried inventory | Present | Bag capacity is absent; the updated collector already supplies it. |
| Health, resource and basic attributes | Entire statistics section unavailable | The existing collector fails as a unit; this state does not identify the failing API or prove a restriction. Requires a refreshed observation and, if still unavailable, supported diagnostic review. |
| Learned skills and profession ranks | Present, partial visible-row coverage | Collapsed rows do not prove absence. |
| Learned recipes | Retained observations for five professions, 36 recipe entries; stale since 11:23:21 CET | Open the relevant profession window manually when fresh recipe context is needed. Filters may omit entries. |
| Character bank | Five retained entries; stale since 11:19:02 CET | Refresh on a normal bank visit when relevant. Account/reagent-bank contents are outside this coverage. |
| Known spells | 33 observed entries, partial coverage | Visible learned spell-book entries do not establish every rank or trainer offering. |
| Talents | Three allocated nodes and tree currencies present | Purchasable entries absent in this older snapshot; current source supports them. |
| Legacy trees and rewarded challenges | Section absent | Current source has the collector; verify a new export after manual reload/login. |
| Travel | Section unavailable with the older unimplemented-collector diagnostic | Current source collects partial public flight/access/fare/readiness observations; verify a new export after reload. Flight fares require a manually opened flight window. |
| Reputation | Partial visible rows present | Hidden rows do not establish absence. |
| Party | Solo state observed | The collector provides roster classes/levels/roles when grouped, not other players' gear or readiness. |
| Instance/progression | Current-instance observation only | Full dungeon history, attunements and access are not established. |
| Zone and bind location | Present | Coordinates remain local map context and never trigger advice. |
| Trainer offerings/prices, repair quotes, merchant purchase prices and auction prices | No dedicated collectors | Obtain applicable public facts through actual research when needed; do not invent personalized quotes or turn missing prices into routine advice. |

Manual `/acc update` or `/accupdate` loads installed addon changes. With visual context import already opted in, wait for
a complete packet; the SavedVariables fallback requires export and manual reload/logout. Neither
path is evidence of a successful new import until the receiving state contains the new fields.
No addon installation, game input, screen capture, provider request or consent change was performed
for this audit. Existing saved recommendations were not rewritten as if newly assessed.

## Validation

Pinned official helper assets passed `scripts/Prepare-BundledAssets.ps1`. The default Release build
encountered the running executable's file lease and failed to replace it. Validation was moved to
the separate `bin-context-audit/` output directory: `dotnet build AzerothAICompanion.sln -c Release
-p:BaseOutputPath=bin-context-audit/` passed without warnings/errors; `dotnet test AzerothAICompanion.sln
-c Release -p:BaseOutputPath=bin-context-audit/` passed all 262 tests. Four new fake-provider cases
check the constructive guidance contract and preservation of partial inventory or absent capacity.
The initial test run exposed two incomplete fake response fixtures; these were corrected before
the complete passing run. These tests establish prompt/payload handling, not real model adherence.

The running single-file executable was not replaced or restarted. This change is built/tested source,
not a deployed behavior check. In-game reload/import verification and authenticated live research
were not performed.
