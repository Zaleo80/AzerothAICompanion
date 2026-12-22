# ADR 0052: Journey-scoped navigation context

## Decision

The Product Owner requested that navigation receives the current Next steps, selected quest
observations and relevant regional/island road coverage rather than full advice panels, the whole
quest log or unrelated world networks. Compact spell and bag observations remain necessary for
portals, Hearthstones and future teleport/travel items and are explicitly retained.

A local, read-only projection captures the numbered main actions, grounded destinations, selected
quest identities/readiness and conditional future phases. It excludes other quest-log entries and
retained plan steps and all Quests/Professions/Gear panel prose. The existing numeric shared
spending reserve is passed with its original research/expiry timestamps instead of full preparation
panels; omission of those panels never authorizes lowering that reserve. Saved human preferences
remain travel constraints and cannot add itinerary stops. Item/spell identities and names, carried
counts, observed Hearthstone bind, ownership and cooldown remain available without full tooltips.

Exact-client bundled map hierarchy supplies geographical grouping, reusing the existing sourced
hierarchy asset. Current and selected destination maps seed the scope. Known map connections retain
the relevant travel corridor, free/overland alternatives, nearby signed transitions and containing
regions/cities. A journey on one island excludes unrelated distant areas and off-island detours
when its required maps are already connected locally. A sourced off-island transfer needed to join
those maps is retained. A journey whose main destinations cross continents widens its references.
Unresolved geography selects known journey connections and never falls back to the world cache.

Road graph data, connectivity reports, flight observations/fares, public flight references, available
map metadata and attached public map images use this same scope. Removed images and metadata are
filtered together so image indices remain correct. Flight evidence referenced by selected public
connections remains available even when its observed map ID is a continent map. Missing discovery,
access or fares remain unknown. Scope selection does not authorize any gameplay fact or access.

The full cache remains local, unmodified and available to the route solver, explicit Chat and other
journeys. Provider deltas merge back through the existing provenance/expiry validation. Main advice,
quest selection, pending events, request consent/budget/pacing and history/restoration do not change.
This adds no inference pass, navigation ticket, capture or gameplay input.

## Validation

Fake-provider fixtures verify selected quests and future phases, retained spell/bag/bind/cooldown
evidence, reserve and timestamp retention, geographical narrowing, intermediate/free alternatives,
required cross-island transfers, world-journey widening and unknown-geography behavior. All three
providers exercise removal of off-island image bytes and metadata together. Release build, full
automated tests, saved-state payload replay and published dependency smoke are reported separately
from any authenticated live research or in-game route traversal.
