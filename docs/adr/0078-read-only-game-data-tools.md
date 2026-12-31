# ADR 0078: Read-only game-data tools for subscription advice

Status: Accepted by the Product Owner, 2026-12-05.

## Decision

The Product Owner requested query tools for imported assets and known game data, including
POIs, fishing areas and bosses per dungeon/raid, with source/build provenance and less automatic
outbound context. Extend the existing pinned official Codex app-server integration with two
client-supplied dynamic functions: `game_data_catalog` and `game_data_query`.

The catalogue lists available datasets and counts. Queries accept a dataset and literal text,
exact ID, map, instance name/slug or category filters, with stable offset paging. They expose
active world/instance map artwork metadata, public and exported POIs, placed/unplaced bosses,
all downloaded fishing samples (including unmapped and off-plan spots), public flights,
directed transport, terrain coverage/transforms, map hierarchy, installed resource metadata,
source/asset hashes, applicable cached items/research, character observation details, historical
game events and retained sourced navigation. Binary artwork/collision tiles remain owned by
native rendering/pathfinding; tools expose their metadata rather than arbitrary binary files.
Unfetched or absent catalogues are explicitly empty, never proof that game content is absent.

Capture and serialize one immutable data view per existing authorized AI request. Pin public
reference/navigation generations while capturing it, separate character-owned research, retain
original timestamps/expiry, and reject tool requests outside the registered thread/turn lifetime.
Concurrent Chat and background work have distinct scopes. Later imports, character switches or
resource activation cannot change an in-flight lookup view. Queries perform no HTTP, game/reference/
settings writes, capture, game access, inference, opt-in changes, updates or event acknowledgement.
Existing bounded LLM communication diagnostics may record tool traffic. Arguments
cannot select a character, file, URL, SQL query or executable operation.

Preserve original publisher source/build/revision, source snapshot/image hashes, observation and
retrieval times, expiry, faction/class/skill requirements and public-versus-character evidence.
Fetched-for client and verified physical map identity are not artwork publisher builds. Unknown
publisher builds remain unknown. Fishing remains partial sample counts without coordinates,
probabilities, skill thresholds or visible-pool evidence. Private atlas display IDs and floor
coordinates never become outdoor UiMap positions. Unplaced bosses have no invented floor.
Ineligible/unknown gathering nodes remain hidden. Reference lookup is not observed web research,
does not renew evidence, and cannot grant learned flights, quote current fares or establish
ownership, spawn presence, encounter availability, arrival or completion. Existing provenance,
expiry and observed-search requirements for new research pins remain unchanged.

Bound queries to 50 records and 48 KiB of UTF-8 result text, 64 calls and 512 KiB per request;
return explicit errors for invalid/unsupported requests or exhausted budgets. Tool results are
untrusted data. The RPC reader answers only registered data functions; approvals, credential
injection and all other client tool requests remain rejected. Shell/apps/browser/computer-use,
delegation and filesystem access remain disabled. Code-mode orchestration and standalone web
search stay enabled. Use the pinned version's experimental dynamic-tool protocol capability;
do not change OAuth storage or add an API-billing fallback.

Ordinary Chat/advice inputs retain core observations, goals, preferences, events and active plan
context. Replace automatic map-catalogue, fishing, flight-reference, cached item/research and
navigation-reference dumps with a compact dataset index and instructions to query relevant
facts first. Navigation-only work retains its existing scoped itinerary/coverage context.
The map remains an output visualization capability: the model returns structured pins/journeys
through the existing schemas and Windows validates/renders/routes them locally. These tools
do not add a separate drawing or gameplay action channel.

This supersedes ADR 0065's exclusion of instance atlas metadata from provider context only for
explicit, bounded read-only lookups. Its private coordinate, rendering, routing and completion
boundaries remain. It replaces ADR 0077's preselected fishing samples in request payloads with
on-demand catalogue reads. It changes no automatic AI trigger, startup polling, addon/deployment
behavior, consent or Chat/progression separation.

## Assessment travel comparisons, 2026-12-30

The Product Owner requested that the advisor consult the local journey comparison
during an authorized assessment. Extend the existing lookup group with
`compare_travel` for progression advice with pathfinding enabled. Bind a new
set of opaque stop identifiers on every turn, including deltas. Only currently
offered, verified destinations and unambiguous supported quest markers qualify.
The origin, terrain, eligibility, fares and budget belong to the host. A tool call
cannot supply or override them. No coordinates or path geometry are returned.

Reuse the native solver for the proposed order, independently of any pending
replacement for an older itinerary. Keep the speculative result out of route
presentation, stop completion, citations, research triggers and persistence of
the plan. Keep existing diagnostics and request limits. Permit at most three
distinct comparisons of up to ten stops each per turn with a forty-second limit
per comparison. Replayed results still count against the lookup byte budget.
See [travel comparisons](../advice-travel.md) for output semantics.

## Validation

Use fake RPC/provider/HTTP inputs and temporary data to cover real catalogue wiring, bosses and
unplaced names, off-plan/unmapped fishing, provenance/build differences, source hashes and
timestamps, literal filters, stable paging, UTF-8/cumulative bounds, immutable views, character
isolation, stale/expired evidence, coordinate exclusion, concurrent turn routing, calls arriving
before `turn/start` returns, cancellation/cleanup, rejected capabilities, snapshot/delta input
reduction and unchanged observed-search semantics. Report authenticated inference and in-game
checks separately; fake tools do not establish that a live model chose to query them.

Protocol reference: pinned official [dynamic tool definitions](https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/protocol/src/dynamic_tools.rs)
and [client tool request/response](https://github.com/openai/codex/blob/rust-v0.172.0/codex-rs/app-server-protocol/src/protocol/v2/item.rs).
