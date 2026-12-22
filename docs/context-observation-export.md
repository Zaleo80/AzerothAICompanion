# Supported context export (0.6.13)

The existing Lua collectors, SavedVariables export, optional compact visual channel, Windows importer,
SQLite persistence and provider context carry the following observations. No new transport or input
mechanism is introduced. Each section retains status and observation time; export, import and assessment
times remain separate. `client.collectorVersion` identifies the code that produced a new observation,
independently of files installed on disk. Cached window observations include their observed client/build
when available; closing a window does not refresh that scope or its timestamp.

| Section | Exported observations |
| --- | --- |
| `inventory` | Carried contents, stacks, equippable item details, total/occupied/free slots and per-bag counts. Pending item details do not remove capacity. |
| `equipmentSets` | Native Equipment Manager set names/IDs, all reported equipped matches, counts and per-slot saved item assignments. Ignored, explicitly empty, unavailable and unknown slots remain distinct. Located instance links are matched to supported inventory reads; cached base metadata cannot establish instance stats or current possession. See [ADR 0084](adr/0084-equipment-manager-observations.md). |
| `quests.logSpace` | Original API-reported quest count and maximum standard quest capacity, with their API names. Optional missing, restricted or invalid values remain unknown; headers, partial active lists and hidden/nonstandard quests do not become invented free slots. Available from collector 0.6.35. |
| `statistics` | Individually guarded health/max health, power type/current/max power and effective primary attributes. Field availability preserves unrestricted values when another field fails or is restricted. No permitted observation means unavailable; missing values are never zero. |
| `talents`, `legacy` | Existing allocated nodes, purchasable choices, currencies, staged-change flags, Legacy tree observations and positive rewarded challenge criteria. Coverage remains bounded/partial. |
| `travel` | Existing supported flight access/fare observations, cooldown readiness and transport/hearthstone context. Coordinates remain outside strategic context. |
| `bank`, `recipes` | Existing character bank and positive learned recipe observations. Closed windows retain stale snapshots with original timestamps; filters do not erase learned recipes. |
| `trainer` | Up to 256 visible filtered services, names/ranks, service state, level/skill/ability prerequisites and quoted costs. Money is identified only when the trainer-type observation distinguishes it from pet training points. Up to 16 ability requirements are observed per service. |
| `merchant` | Up to 128 visible filtered offers, item identities, money price per purchase bundle, bundle quantity, availability/usability, up to eight extended item/currency costs, repair support and the current repair quote. Purchase prices differ from inventory vendor sale prices. |
| `auctions` | Up to 64 already-loaded results for the latest observed commodity/item search, exact item key, quantities, commodity unit prices or whole-lot item bids/buyouts, and API result-completeness flag. Seller/bidder identities are excluded. No search, replication, pagination request or transaction is issued. |

Window counts, truncation and failed row counts are exported. Missing/failed prices remain absent, not
free. These partial observations are not a complete database of trainers, merchants or the market.
The new trainer/merchant/auction sections retain the last snapshot after the window closes and across
restart, with the original date and stale status. New window/show/update/search-result events refresh
local context; reading these windows does not generate a gameplay/advice event. Existing consent,
60/300-second batching, 120-second cooldown and blocked-interaction rules remain unchanged. Opening an
auction house also blocks automatic advice while interacting. World exit clears window-open flags
and freezes the last complete export. No window is opened and no game input is automated.

Statistics are samples at the existing context collection cadence, not continuous combat telemetry.
Restricted values are rejected by the serializer before comparison/formatting and by protected field
reads. Unsupported observations stay unavailable; no restriction workaround is attempted. No AI code
or recommendations run in the addon. All advice must remain within Blizzard's EULA, without cheating,
bug exploits, automated input or bypassing game restrictions.

## API provenance and applicability

The saved client baseline is Forever 1.60.1 build 71139 / Interface 16001. API contracts were checked on
2026-11-30 against the Forever UI source mirror at commit
`d9c22e32cb240afb82bb2ecefbb78ef935333f59`. Runtime version/build is still collected, not replaced with
that baseline. Capability checks and guarded reads remain necessary; the source mirror and fake tests
do not prove the API availability of an installed running game client.

- [Unit observations and restriction declarations](https://github.com/Gethe/wow-ui-source/blob/d9c22e32cb240afb82bb2ecefbb78ef935333f59/Interface/AddOns/Blizzard_APIDocumentationGenerated/UnitDocumentation.lua)
- [Trainer service, requirement and cost reads](https://github.com/Gethe/wow-ui-source/blob/d9c22e32cb240afb82bb2ecefbb78ef935333f59/Interface/AddOns/Blizzard_TrainerUI/Mainline/Blizzard_TrainerUI.lua) and [trainer-type constants](https://github.com/Gethe/wow-ui-source/blob/d9c22e32cb240afb82bb2ecefbb78ef935333f59/Interface/AddOns/Blizzard_APIDocumentationGenerated/TrainerConstantsDocumentation.lua)
- [Merchant item structure](https://github.com/Gethe/wow-ui-source/blob/d9c22e32cb240afb82bb2ecefbb78ef935333f59/Interface/AddOns/Blizzard_APIDocumentationGenerated/MerchantFrameDocumentation.lua) and [merchant extended costs and repair quotes](https://github.com/Gethe/wow-ui-source/blob/d9c22e32cb240afb82bb2ecefbb78ef935333f59/Interface/AddOns/Blizzard_UIPanels_Game/Mainline/MerchantFrame.lua)
- [Auction result readers, events and units](https://github.com/Gethe/wow-ui-source/blob/d9c22e32cb240afb82bb2ecefbb78ef935333f59/Interface/AddOns/Blizzard_APIDocumentationGenerated/AuctionHouseDocumentation.lua)

## Loading the update

Collector 0.6.37 reserves a new numeric counter range on login using the wall-clock second
multiplied by 1,000, while retaining any larger persisted event/export counters. The normal
per-export/event increments continue within that range. This prevents a restored older
SavedVariables file from reusing recent visual event identities or staying below an unsaved
complete-context revision. Session identity, saved event history and original observation times
remain unchanged; the counters are ordering identifiers, not evidence timestamps. Windows keeps
its strict revision barrier and pending events. The status now says **Waiting for complete context**
and explains that an unresolved wait can refer to an earlier change. Only actual page reception
shows **Receiving context**. No new advice trigger, file write or inbound channel is added.

Collector 0.6.35 adds guarded quest-log space reads. The signatures were checked on 2026-12-07
against the [Forever API source at e52e9b10](https://github.com/Gethe/wow-ui-source/blob/e52e9b10ac9a55e7e3a7956f407da0872bf8a922/Interface/AddOns/Blizzard_APIDocumentationGenerated/QuestLogDocumentation.lua).
GetMaxNumQuestsCanAccept reports standard capacity; GetMaxNumQuests includes hidden/nonstandard
quests and is not substituted. No fallback capacity or free-slot count is invented. These facts
retain the quests section's original status/date on Windows assessment deltas; capacity bookkeeping
alone neither requests inference nor invalidates current advice/navigation. The installed running
client's observations remain authoritative; source inspection and fake APIs are separate checks.

Install the bundled addon using the existing backed-up installer, then manually reload the game UI
or log in. Existing export/display/capture/import consent choices are preserved. A new complete packet
from the already opted-in visual context channel can carry the updated sections; SavedVariables still
requires export and reload/logout. Trainer, merchant, auction, bank and recipe observations require
the corresponding normal player interaction. No API data is invented for windows not yet observed.

The historical [context audit](context-coverage-audit.md) describes the earlier imported snapshot; it
is not evidence that the installed update has already been loaded and exported.

## Validation and deployment (2026-11-30)

Pinned official helper assets were prepared and verified. Release build passed without warnings or
errors and all 268 tests passed using `-p:BaseOutputPath=bin-context-export/` to avoid the running
executable's output directory. Six new cases cover isolated/restricted statistics, window gating,
stale timestamps across restart, cost units, bounded/failed rows, interaction blocking and both
SavedVariables/visual-page imports through SQLite to a fake advisor. Local imports and window reads
made no provider request. Existing bank, recipe, bag, talent/Legacy, travel and visual-delta regressions
also passed. These checks use fake APIs/providers and generated packets, not game screenshots.

The staged self-contained 0.6.13 executable passed its dependency smoke check (SQLite, WinForms,
bundled helper/runtime, twelve embedded addon files and generated visual fixtures). The old desktop
closed normally before replacement. The installer backed up and verified all twelve addon files;
the executable was replaced atomically only after checking its lease was released, then a fresh
desktop process started. The deployed checksum matches staging. Settings were unchanged during
installation; no authentication token contents were read. A pre-update executable and local data
backup remain under `artifacts/context-export-0.6.13/before-update/`.

A map-collector edit appeared during packaging. The full 268-test suite was rerun against the
current source before the final package under `artifacts/context-export-0.6.13-final/` was published
and smoke-tested. The final installed twelve addon files match current source, the executable matches
that final package, and the restarted desktop reports product version 0.6.13. The previous map edit
was preserved; settings were verified unchanged during both installations.

The game has not been reloaded or operated by this task. A fresh in-game export of all new fields
and authenticated live research remain separate, unperformed checks. Installed files do not prove
that the updated collector is loaded in the game.
