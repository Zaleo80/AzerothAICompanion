# ADR 0060: Map-anchored travel context

Accepted by the Product Owner, 2026-12-03.

Compact display amendment, 2026-12-03: the departure callout shows only the transport
selection caption, such as "Fly to Sentinel Hill, Westfall", with its arrival-map link.
Remove the repeated icon inside the box. On the arrival map, omit the floating off-map
departure box and use one anchored "Departure: <place, region>" label that opens the
departure map. Preserve a sourced subplace where present; omit arrival NPC detail and
duplicate region lines. Unrelated map browsing needs only a small departure-map link.
Keep full identities, fares, waits, sources and uncertainty in the underlying directions;
the compact label does not rewrite them. Previous/conditional-route distinctions remain.
This amendment supersedes the earlier detailed callout layout described below.

The map must explain the next selected transport without depending on the travel strip
above it. Replace that strip with always-readable callouts attached to the actual
departure point, with transport symbol, selection/destination name, departure and verified
arrival identity, fare, applicable wait and retained/in-transit status. Keep the existing
map title and local refresh action. This supersedes ADR 0054's strip placement only.

When the arrival is on another map, name that destination in the departure callout and
allow the player to open its map locally. On a parent map containing both endpoints,
or on the arrival map, label the arrival at its sourced position. Do not invent a
flight trajectory or place an off-map endpoint on the current map. Overlapping sibling
artwork does not establish that an endpoint belongs to that region. An endpoint outside
the viewed map remains named in the map canvas without a fabricated position.

Use the same selected route and TransportDirections identities, fares and sources.
Keep a separately numbered earlier interaction visible and label its upcoming transport
as after that action. The selected connection remains visible independently of incidental
POI layer filters. Labels wrap, follow pan/zoom and DPI, and avoid covering each other or
the player when space allows. Clear them when their journey is cleared, completed or
replaced. Retained journeys keep their previous label and existing restoration rules.

Selection, map browsing, annotation layout and link activation remain local. They cannot
request inference, grant access, alter the progression plan or confirm checklist/quest
completion. Unknown fares remain unknown, with no free-fare or total-affordability claim.
Only show a fare when known; omit the fare label and value entirely when unknown, as
explicitly requested by the Product Owner on 2026-12-03. This supersedes ADR 0056's
visible unknown-fare label, while preserving all of its routing and budget semantics.
Transport access, faction/class/build, provenance, source expiry and cooldown checks remain.

Verify departure/arrival/parent projection, overlapping artwork, unknown fares, separate
action stops, in-transit retention, local map activation, wrapping and mouse targets using
fake providers and generated map previews. Published smoke checks do not capture the game
or send inference requests. Live gameplay validation remains a separate check.

On 2026-12-05 the Product Owner requested automatic caption movement because a destination
caption obscured the approach path. Caption placement now evaluates the actual displayed
route segments with DPI-scaled clearance, alongside other captions, player and transport
markers. It tries nearby positions on all sides and viewport corners, preferring clear
geometry before proximity and minimizing covered route length when space is crowded.
Placement recalculates from the current route and viewport for drawing and hit testing;
endpoint anchors and local map links retain their existing meaning. No request, route
evidence, completion or observation boundary changes.
