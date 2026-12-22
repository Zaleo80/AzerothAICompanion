# ADR 0036: Retain advice and complete navigation during updates

## Decision

The Product Owner requested that the previous advice and navigation remain in memory and on
screen until a complete replacement is available. Unchanged destinations with usable local road
coverage must not cause another navigation research request. This supersedes presentation rules
that hid all advice and discarded a plotted journey when its assessment became stale. The event,
consent, revision-readiness, pacing, research-provenance and one-use navigation-ticket rules in
ADRs 0033–0034 remain unchanged.

The briefing displays the last applied advice during context transfer, event settling, inference,
failure and recovery. Work status remains outside the gameplay notes. It does not substitute a
newly generated local quest fallback for saved main steps.
Provider results are applied only after the existing complete-response validation; pending events
and immutable captured observations retain their existing ownership.

NavigationSession keeps each character's last complete presentation in memory, matched to the
observed client/build. Pending assessment, an unavailable origin, expired evidence or incomplete
new coverage cannot erase it. If only a sourced prefix has ever been available, that first visible
prefix is retained under the same replacement rule. A replacement is complete only when all required unfinished stops
are reachable on the sourced network with the locally known access and budget, without a research
gap. An explicitly completed journey can replace the display with its completed status. With no
previous complete plot, existing partial-route diagnostics remain on the route model, and saved navigation
prose remains readable as the last saved directions. No missing geometry is invented.

A retained route is labeled as previous navigation. Its geometry and citations remain visible,
but it cannot acknowledge an arrival, mark a stop completed or advertise a current Hearthstone
action. Retention does not renew evidence, reuse a route for another build, persist transient
visual coordinates, or authorize inference. Switching characters keeps their displays separate;
disabling pathfinding still hides navigation. A cached complete plotted route is session memory;
saved navigation text already persists across restarts. On cold start, an assessment may still be
pending before any plot enters that memory. Windows can reconstruct previous map coverage from the
saved assessed sections and timestamped persisted map position, using the existing planner and
current unexpired exact-build sourced references. This is a separate historical display projection:
it never marks current sections assessed, acknowledges pending events, relaxes inference readiness,
or uses a transient decoded visual position as its historical origin. A missing baseline, position,
matching build or valid sourced connection produces no invented geometry. The restored display keeps
the saved directions under the previous-navigation title and disables stop completion.

The Product Owner subsequently removed technical explanations from advice and navigation notes.
The heading `Navigation (previous)` identifies retained directions without a retention paragraph.
Assessment acknowledgements, recovery notices, missing-coverage reports, solver optimality claims,
map-geometry explanations and timing exclusions are not inserted into these reading surfaces.
Routing status, readiness, uncertainty, source provenance and recovery behavior remain intact;
existing status controls and menus still own operational feedback. Navigation contains travel
actions, approximate duration, fares, necessary detour reasons and a concise walking instruction
for a final approach. The advice prompt applies unchanged bind/discovery observations silently
instead of filling gameplay notes with observation reconciliation. Existing saved provider prose
is retained until a new assessment replaces it; it is not rewritten by a location-specific filter.

Incomplete proposed navigation directions do not replace previously published directions in the
character state. Their text and citation provenance remain in background request history. New
sourced connections still enter the existing reference merge and can support later local solving.
The one-use automatic research ticket still prevents repeated requests for a partial result.

Small native animated indicators appear beside `Your next adventure` and `Navigation` only while
the corresponding advice/navigation work is actually active for the selected character. Queued,
blocked, recovery-review and Chat work do not animate these titles. The previous text remains
visible. A completed provider request is no longer described as an updated route when local
coverage is incomplete.

## Verification

### Native session correction, 2026-12-09

The Product Owner observed a visible native route disappearing during advice inference after
an ordinary outdoor kill. Native session revisions included the pending-assessment flag and
current money, and cleared the published result before an asynchronous local replacement existed.
An empty pending/failed calculation could then replace the route. This violated the in-memory
retention decision above.

The native session now keeps its published plot through those calculations, labels it previous,
and removes current completion/Hearthstone controls while pending. Unchanged advice reassessment
timestamps do not change destination identity. Empty incomplete or failed replacements cannot
erase an existing plot. Explicit local refresh also retains a warm plot during its calculation.
The existing local progress projection continues to use fresh permitted observations; no provider
request, observation acknowledgement or checklist completion is created by retention.

Changed destinations, confirmed/manual stop completion, disabled pathfinding, character/client or
faction/class changes, changed public map frames and reference expiry retain their invalidation
boundaries. Current budget and access restrictions can invalidate an unsafe previous itinerary.
Cold-start historical drawing still requires explicit refresh under later ADRs. Tests exercise
held asynchronous replacements during advice, loot-money changes and unchanged reassessment,
empty/faulted replacement results, and the real native NavigationDisplay pipeline.

Fake-provider and native UI tests cover retained advice during unmatched priority context and
newer observations, retained complete plots through incomplete replacement and expiry, complete
replacement, disabled navigation, per-character/build isolation, and saved navigation directions
surviving incomplete research and persistence. Cold-start tests also cover restoration while exact
priority context is pending, missing/expired/mismatched recovery inputs, the native map's visible
route geometry and retained directions, and unchanged observations and player filters. The native UI renders both active title indicators
over retained text. Existing event, semantic destination, local coverage, batching, consent,
OAuth-button and provenance regressions remain applicable. Real in-game checks and authenticated
research are reported separately. Shutdown interruption behavior is outside this change.

Build and test output is isolated from the running executable. A portable candidate is staged
and smoke-checked before any deployment; the installed running application must never be
overwritten. This Windows-only presentation change requires no collector update or game reload.
