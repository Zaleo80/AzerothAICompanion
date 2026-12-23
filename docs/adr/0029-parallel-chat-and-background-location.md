# ADR 0029: Parallel Chat and background location

ADR 0030 revises automatic priority-work timing and adds coherent-context readiness. The separate
explicit Chat lane, request ownership and narrow background-location exception remain unchanged.

ADR 0031 completes the separation of stored histories, narrows Chat's provider output contract and
decouples explicitly requested map annotations from the active itinerary's service-marker filter.

## Decision

The Product Owner authorized explicit Chat while advice or navigation research is running, with
selected-character context and without replacing the active plan. The Product Owner subsequently
authorized sending current coordinates and map identity as background Chat context, and clarified
that character context includes class. This narrowly supersedes ADRs 0013/0014's local-only provider
boundary for explicit Chat; it does not authorize location-triggered requests, extra capture or
coordinate-bearing strategic assessments/navigation research.

The Product Owner subsequently authorized independent Chat tabs and concurrent advice and
navigation research. Each tab owns one pending request per character. Selecting, creating or
renaming a tab keeps running requests attached to their original IDs. Close and Clear wait for
the affected tab. Advice and navigation each allow one request at a time. A request receives
the kinds of other requests running for its character at capture time. This summary excludes
other tabs' messages, names and attachments. In-flight inputs remain immutable.

Navigation uses the captured steps and rejects superseded results. Automatic route research
still needs its existing ticket and applicable evidence checks. New major events can qualify
for advice while an older route is being researched. Preserve pacing, budgets and recovery.

Chat reuses the selected provider and existing general context/evidence logic. Each Chat request
starts an independent full-context provider conversation, including recent conversation, character
class, observed sections, current plan, saved goals and preferences. It does not continue or replace
the assessment's provider response chain. No additional provider, automatic billing fallback, tool
permission or authentication path is introduced. EULA bypasses, cheating, exploits and game automation
remain prohibited. The official helper still owns OAuth tokens and refresh; its child processes
remain required for subscription operation.

## Result ownership and persistence

The observation engine captures immutable request context under its existing persistence gate,
performs provider work outside that gate and merges into the latest stored character under the gate.
Chat and advice have separate persistent uncertainty markers and active-request tracking. Recovery
requires the existing reviewed action and refuses to clear an active request. A completed request
cannot clear the other lane's failure marker, even after restart. Shutdown cancels and drains all
lanes before instance ownership can pass to another process.

Chat records its own question/answer pair and receipt. It never writes shared advice, objective order,
the active objective plan, navigation network, assessment baseline/timestamps or pending events.
Sourced Chat destinations are a separate bounded map overlay with exact-build provenance and a
seven-day maximum lifetime. Pins require observed completed research and matching citations; the
overlay never becomes the numbered route. Published script suggestions remain player-reviewed and
use a captured-value guard so neither lane overwrites a newer suggestion.

Advice/navigation results are applied only if their captured session, client/build, notes, preferences,
navigation settings and objective selections still match. Navigation also checks the captured advice
sequence. Superseded results return an explicit unapplied receipt, preserve the current plan and all
pending events, and force a full provider-context rebuild next time. Supported observations arriving
during a valid assessment remain separate; only successfully captured gameplay events are acknowledged.
State-change publication occurs under the engine's save gate so an older asynchronous bridge refresh
cannot replace a newer UI character snapshot.

The desktop correlates replies using their own request IDs and captured character. Chat and work
have independent busy controls, status and errors. The Chat composer remains usable during work;
duplicate Chat submission is disabled while its own reply is pending. A draft edited while awaiting
a reply is preserved. Provider completions are subscribed by thread before turn/start and checked
by turn ID, including search completions and token usage. A disconnect completes every subscription;
cancellation/disposal removes readers. No shared competing consumer can steal another turn's evidence.

## Background location exception

At explicit Chat submission the desktop reads the existing opted-in visual receiver's in-memory cache.
It does not capture a screen, enumerate game processes or change any consent setting. A matching
character packet must pass existing validity and three-second freshness checks. Otherwise Chat uses
the saved supported map/zone/coordinate observation with its original timestamp and a stale-data
description; a newer different map cannot inherit coordinates from the old map. The map name is
resolved from the existing embedded map catalog. Normalized coordinates are identified as 0–1 values.

Only the Chat provider payload includes this typed currentLocation background field. The visible
question, saved notes, assessment state, receipts and transient location cache are not rewritten to
store it. A sampled visual location is a point-in-time observation, not live tracking. No pixels are
sent to a provider. Disabled capture still performs no screen API access or game-process enumeration.
Automatic requests, local imports and navigation payloads do not include currentLocation coordinates.
All existing visual-display/capture/context-import choices and saved settings are preserved.

## Validation

Fake-provider tests cover both completion orders against advice and navigation, latest character
context, independent receipts/baselines, pending event ownership, saved-goal invalidation, failure and
recovery across restarts, duplicate rejection, provider event routing and an immediate turn completion.
Location tests cover matching fresh packets, expired/other-character rejection, saved fallback and
different-map coordinate invalidation. Optional-provider fixtures check full class/location context
without reusing an assessment response ID. Native button tests exercise concurrent Chat/work, reply
display before work finishes, lane-specific busy controls and preserving a newer composer draft.
The portable dependency smoke check, authenticated live research and in-game smoke test are reported
separately. Automated tests use generated data/fake providers and never real captures or credentials.
