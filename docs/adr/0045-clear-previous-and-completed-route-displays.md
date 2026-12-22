# ADR 0045: Clear previous and completed route displays

## Decision

The Product Owner requested removal or renewal of completed navigation, including its map path,
because the existing Draw path button can restore saved journeys. Previous navigation is no longer
automatically displayed while current advice or complete replacement geometry is unavailable.
This supersedes ADR 0036's automatic retention on screen; retained advice remains unchanged.

NavigationSession retains its historical sourced presentation for local restoration. NavigationDisplay
projects it separately from the active presentation: historical geometry is hidden, historical prose
is cleared, and current verified replacement directions can remain without the old map overlay.
When all plotted travel geometry has been reached, its directions also clear. This local arrival
display never completes a quest or service interaction. Observed/manual completion of all navigation
stops cannot reattach still-current saved prose through NavigationDirections.

The Navigation Draw path button remains available when the Windows session has a saved sourced
journey. Explicit drawing restores its directions and geometry, including after a cross-map journey
becomes local to the destination map. This narrowly extends ADR 0039's presentation rule, without
authorizing same-map research. A manually restored presentation cannot acknowledge old stops or
advertise a current Hearthstone action. It remains drawn until its route context changes. New current
routes continue to use existing local solving and research triggers. Character/build changes and
disabled pathfinding do not expose another character/build's saved route.

Chat journeys also clear directions and geometry on local arrival; both the Navigation draw button
and the Chat reply's draw button can restore them. Chat evidence validation and expiry stay intact.
Route restoration does not persist transient coordinates, renew citation/evidence timestamps, alter
character state, create an automatic research ticket or send a provider request. Saved research,
conversations, goals, settings, consent and uncertainty are preserved.

## Validation

Fake-context regressions cover hidden historical directions and geometry, local Draw restoration,
completed-stop prose suppression, destination-map restoration, Chat arrival and replay, and disabled
pathfinding. A native map test exercises the actual Draw button after a pending cold start and
checks both the text and sourced map geometry without modifying character state or map filters.
Release build/tests are separate from in-game and authenticated research checks.
