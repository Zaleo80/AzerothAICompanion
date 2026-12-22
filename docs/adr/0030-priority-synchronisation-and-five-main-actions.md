# ADR 0030: Priority synchronisation and five main actions

ADR 0033 subsequently restricts automatic advice to major events, adds fifteen-second quest quiet
batching and requires a changed-new-advice ticket for automatic navigation. Routine automatic
fallback and expiry-only route refresh described historically below no longer authorize requests.

## Decision and authorization

The Product Owner approved lifecycle/recovery snapshots, independent priority event delivery,
coherent context before inference, combined event bursts, valid sourced-road reuse before additional
research and a maximum of five main next steps. Deployment preserves existing settings. This extends
ADR 0014's visible transport and supersedes the uniform automatic timing in ADRs 0016/0028/0029 for
priority work. Provider, credential, consent, EULA and player-controlled action boundaries remain.

## Snapshots and coherence

Capture starts after world readiness and preserves the last valid in-world export on departure.
WoW owns SavedVariables writes on manual reload/logout; no forced save or automated reload is added.
Windows persists validated imports in SQLite. A fresh login checkpoint becomes durable in Windows
after receipt. Closed-window observations remain stale/unavailable with their original timestamps;
completing a transfer does not make every section fresh.

Exports and cumulative changed-section bundles carry a monotonic collectorRevision within their
session. Deltas still identify an exact immutable full baseline and import atomically. Equal-time
older revisions cannot replace newer context. Legacy exports without a revision remain readable but
cannot satisfy a new notice's revision barrier. A newer complete session clears an obsolete notice
from an earlier session. Strategic context stays coordinate-free; ADR 0029's explicit Chat exception
is unchanged. Transient visual locations are not persisted by this change.

## Independent visible channels

The opted-in strip contains recovery, changes and event grids beside the existing position encoding.
Each context grid has 96 columns, 8 payload rows and a distinct three-colour header, using the existing
1064-byte checked frame with 1024 compressed payload bytes. Context height increases from 9 to 27
cells. Existing identity, checksum, complete-transfer, UTF-8/schema/decompression bounds and 360-second
source-age checks remain. Checksums detect errors, not an authenticated sender or policy approval.

Recovery receives one page per export tick without delta interleaving. Changed sections have a
separate page per tick, independent of recovery. The previous changes baseline remains usable during
the replacement's first full pass. Recovery repeats cannot be starved by event/change traffic;
partial-delta churn cannot evict an incomplete recovery baseline. The legacy decoder is compatible.

The event grid repeats a bounded single-page schema-4 notice: character/session, major event
sequence/kind/time, observation time and required context revision. It contains no arbitrary code,
game command or preferences. The barrier stays fixed until a newer major event, rather than moving
with ordinary samples. Windows retains the notice in SQLite and marks context pending until an
import reaches the required revision and contains the matching event. Notices do not substitute for
observations, acknowledge gameplay events or themselves request AI. Replays do not create more work.

Delivery targets the next capture opportunity while visible, not a hard one-second SLA. Occlusion,
missed frames, scheduling, unavailable APIs and startup recovery can delay delivery. Windows drains
notices/imports on its one-second tick. Both capture and context-import opt-ins remain necessary;
disabled capture performs no screen APIs or game-process enumeration. This remains an experimental
public-observation channel without a claim of Blizzard approval or authorization to bypass restrictions.

## Priority scheduling and budget

A generic observation-kind policy covers major progression, quest lifecycle/completion, equipment,
learned ability/recipe, profession/reputation milestone, group, mount and Hearthstone events. No
quest-, class-, character- or profession-specific gameplay recommendation branches are added.

After corresponding complete context arrives, major events settle for three seconds, bounded by a
fifteen-second maximum burst window. Related events share an assessment. Priority assessments and
queued navigation research have a thirty-second minimum interval between automatic attempts.
Routine work retains the 60-second sliding/300-second maximum batch and 120-second minimum interval.
All automatic work additionally has a durable budget of twenty attempts per character per rolling
hour. Attempts count at start, including failures; manual requests do not consume this automatic
budget. It is an application request budget, not a provider quota or billing estimate.

Automatic consent, combat/NPC/transport blocking, recent context, serialized advice/navigation,
provider retry delay and reviewed uncertainty recovery remain. Explicit Chat retains its separate
lane. New changes during inference remain pending; successful assessments acknowledge only captured
events. Advice/navigation is paused while an announced major change lacks coherent context. Status
distinguishes event received/context pending, context ready/advice queued, route research queued and
budget/recovery pauses. Export/import/assessment timestamps stay separate. Capture availability and
page progress are logged locally at most every ten seconds, without images or game payloads.

## Five main actions and route reuse

Provider instructions permit at most five consecutive numbered main actions, fewer when appropriate.
Replies exceeding five or skipping numbers are rejected while pending changes remain. Briefing
fallback and route coverage include five actions. Graphs allow advice numbers 1 through 5, up to five
non-travel actions and fifteen physical stops. Transport transfer nodes do not consume main actions.

Current sourced-road coverage is checked locally before research. Ordered grounded destinations,
maps, coordinates, quest phases and goals identify navigation work; cosmetic prose or regenerated
pin IDs alone do not reset partial-research suppression. Unresolved actions retain text as a
conservative identity. Captured-advice fingerprints still reject outdated asynchronous results.
Changed destinations/access/budget/binding or expired/missing coverage can require research. Map
movement, filters and coordinates alone never request AI. Research requires observed search and citations.

## Verification and deployment

Tests use fake clocks/providers/Lua APIs, generated pixels and temporary SQLite. They cover independent
event/change/recovery delivery, exact baseline/revision readiness, restart retention, replay/damaged
notices, opt-ins, burst settling, throttle/budget/failure guards, five-action coverage, local route
reuse, semantic destination changes and prose-only partial-research deduplication. Existing lifecycle,
stale-window, OAuth button/callback, provenance, concurrency and rendering tests remain.

Prepare pinned helpers; build/test Release; publish to staging and run the published dependency
smoke using generated fixtures without screen capture or inference. Verify the destination is closed,
replace atomically and start a fresh process. Back up executable/settings and install the addon under
the Product Owner's explicit update authorization. Preserve SavedVariables, preferences, map settings,
chats, goals, provider selection and all automatic/capture opt-ins. The player manually reloads/login
once to load new addon code. In-game latency and authenticated live research are separate checks.
