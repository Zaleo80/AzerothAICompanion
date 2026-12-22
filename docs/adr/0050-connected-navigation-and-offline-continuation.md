# ADR 0050: Connected navigation and final logout continuation

## Decision

The Product Owner requested that navigation reliably follows the displayed progression route,
that drawing never calls the LLM, and that development continues with the game closed until
the final saved context can produce directions and a plotted route. Closing and restarting the
Windows application for deployment is explicitly authorized. Existing capture, provider and
automatic-advice choices remain unchanged; no addon installation is needed for this change.

Navigation-only requests receive up to six checksum-verified bundled public map images alongside
their ordered map IDs, exact client key, source URLs, artwork hashes and original reference dates.
This is a separate internal reference channel, not pasted Chat attachments or game capture.
No clipboard access, screen capture, game enumeration or private player coordinates are involved.
Images are bounded PNG inputs for the selected provider and are not retained in logs or state.
Their original expiry constrains resulting reference geometry. Images never establish observed
web search, fresh citations, NPC availability or confirmed transport access.

Windows checks ordered graph connectivity and action coverage after a navigation response.
An incomplete result can receive one targeted repair within the same serialized immutable job.
It receives the coordinate-free gap report and available public maps, preserves priorities and
source provenance, and must leave unsupported edges absent. The child request has a distinct ID,
is paced at least thirty seconds after the preceding attempt, and counts against the persisted
twenty automatic attempts per hour per character, including when its parent was manual. Automatic
repairs honor automatic-advice consent; explicit manual research retains its existing authority.
Changed goals or advice cancel the repair before dispatch. New gameplay events remain pending
outside the captured request. Failures retain uncertainty and the previous published content.
There is no recursive retry or new ticket caused merely by missing coverage or staleness.

A positive final logout snapshot remains a saved planning origin after visual coordinates expire.
An already queued navigation descendant may finish beyond the worker's five-minute freshness
window only when the final export has been assessed, context is exact and no priority events remain.
This does not authorize stale assessments, movement-triggered AI, inferred arrivals or automatic
stop completion. Known owned Hearthstone cooldown evidence from this final snapshot is marked
retained for saved planning, preserving its original observation and ready timestamps. A subsequent
session restores ordinary freshness handling. Source expiry and all access/budget checks still apply.

When sourced geometry is usable, both displayed directions and drawing derive from the same local
solver legs. Money changes, confirmed fares and cooldown readiness can change the local travel
choice without inference. Raw researched prose remains in history and is a fallback when geometry
is unavailable. A compound action may route an observed objective followed by a conditional future
turn-in for that same quest and advice step. Both remain manual interactions. Only an observed ready
state advances that phase; planning never claims readiness or changes quest progress. Completion
keys include the plan, quest and phase, preventing one interaction at an NPC from completing another.

## Validation

Generated PNGs and fake RPC/HTTP providers verify actual reference-image payloads, privacy,
redaction, provenance and channel bounds. Fake providers and clocks verify bounded repair,
immutable context, pending-event retention, pacing, budget, cancellation and uncertainty.
Saved-logout fixtures verify offline planning without live arrival or freshness renewal.
Route/display tests verify affordable transport alternatives, conditional returns, phase-scoped
completion and exact local pencil restoration with no inference. Release build, full automated
tests and staged portable dependency smoke checks precede replacement under the executable lease.
Authenticated research and native rendering checks are reported separately from automated tests.

## Departure coverage correction (2026-12-02)

A production result supplied Darkshire-to-Lakeshire directions and a flight edge without any
Duskwood walking geometry. The reference-image selector incorrectly limited images to maps
already represented by nodes in the bundled road graph, excluding the very departure map that
needed repair. Reference images now come from the checksum-verified map catalogue for the
captured journey, under the existing exact-client/date/expiry gate, independently of existing
road coverage. The coordinate-free coverage report explicitly identifies missing departure
roads and starts connectivity checks on ground geometry rather than arbitrary transport nodes.
The single repair allowance, consent, pacing, budget and no-work-from-missing-coverage rule remain
unchanged. Researched prose without a drawable route remains a fallback, not proof of completed
map guidance; acceptance must inspect the solver result and rendered maps for the actual journey.
