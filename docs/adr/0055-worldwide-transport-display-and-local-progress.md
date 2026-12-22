# ADR 0055: General transport identities and automatic local travel progress

Accepted by the Product Owner, 2026-12-02.

The visible strip also previews the selected itinerary's next transport when reaching
its departure is a separately numbered action. Keep the current interaction instruction
and label the preview as after that action, with destination, departure, arrival identity
and fare. The preview does not advance the action or confirm its completion. Preserve it
for a published retained route and after approach geometry has been consumed locally.

Use one transport presenter for the whole supported Forever world. All bundled flight
endpoints expose their actual selection name and region; no NPC-specific strategy branch
is permitted. Resolve optional service/NPC names from current supported map observations,
fresh character-owned exact-client research, current sourced transport nodes, verified
display facts, then an applicable exact-build flight catalogue. An unknown NPC name falls
back to the sourced stop name and region. Never promote older build identities, fares,
coordinates or access assumptions. Existing individual reference facts remain optional data.
Import both public and class-restricted build-matched taxi endpoints. Preserve their faction
and class constraints as data, and require observed learned access in every case. A researched
connection cannot bypass these restrictions. Unknown class/faction eligibility never grants access.

Display the next connection needed before the current interaction stop, including departure,
arrival, fare and applicable wait. Use general labels for Flight, Boat, Zeppelin, Tram,
Portal, Hearthstone and map Transition; show walking/riding directions when no transport
is needed before that stop. Internal snapped-surface joins are not transport choices.

Track travel progress in memory from fresh permitted location observations. Advance only
along the current directed leg, trim only existing sourced walking segments, and hand off
to the next transport after supported arrival. Retain the selected connection through
intermediate zones while on an observed taxi/vehicle. Existing travel flags are reused;
no collector, capture, game-input or provider channel is added. Normal map refresh updates
the strip automatically; no manual refresh is needed as the player follows a published route.

Arrival at a quest/service destination pauses guidance at its interaction boundary and
never confirms a quest or checklist. A subsequently confirmed quest phase or manual main
step confirmation removes that phase/step through the existing local planner. Saved, stale,
out-of-order and historical coordinates cannot establish arrival. Overlapping portals need
separate departure/arrival evidence; proximity alone cannot skip an overlapping connection.

Once an applicable current route has been displayed, continue its local travel guidance
while assessment is pending, labelled Previous route. This supersedes pending geometry
hiding only for that already-published in-memory itinerary. A different character, client,
advice/assessment or expired source invalidates it. Cold-start historical routes still require
explicit local refresh. Chat retains its own independent native routing/progress session.

Coordinate fallback must validate the current route revision before retaining a published
itinerary. Older saved coordinates cannot freeze assessment state, completed checklist steps,
disabled routing or finished local calculations. When a changed itinerary has no usable origin,
clear its superseded plot and resume local solving when fresh coordinates become available.
This changes no observation, completion or inference boundary.

Preserve original map identities across continent projection, including Hearthstone bind
applicability. Build, fake-provider regressions and published dependency smoke checks remain
required. Replace the closed executable atomically with the tested portable release and
corresponding-source archive, then start a fresh process with all user data/opt-ins retained.
