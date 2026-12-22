# ADR 0044: Independent Chat journeys and local route restoration

## Decision

The Product Owner authorized explicit manual Chat guidance to draw an incidental journey using
the existing map and navigation capabilities, while retaining the progression plan. They also
requested a draw button on a Chat reply that supplies a route, hidden drawing commands, and a
Navigation button for switching back and forth between the progression and incidental journeys.

Chat now has a separate bounded `chatRoute` response contract. General context-driven LLM reasoning
interprets the current explicit request; no destination, quest, language or profession dispatch is
added. Ordinary Chat has no route action. Subscription and selected optional API providers share the
contract. It contains a title, up to five ordered travel destinations, concise directions and the
existing sourced road/transport network. It cannot replace gameplay panels, the objective plan,
progression network or progression completion keys. This extends ADR 0031's narrow Chat output
contract and permits explicitly requested same-map Chat paths as an exception to ADR 0039;
automatic and progression navigation keep their existing cross-map rules.

Windows persists the journey independently and associates it with its manual conversation turn and
receipt. A later unrelated reply or background result does not clear or renew it. Known legacy data
and existing preferences, consent, goals, history and uncertainty remain intact. Each retained Chat
reply's native **Draw on map** button restores that reply's journey; the chat text contains no draw
commands or serialized geometry. Buttons become unavailable when evidence expires, the client/build
or goals no longer match, or pathfinding is disabled. Normal conversation retention still applies.

The Navigation tab offers **Progression** and **Chat journey**, with a **Draw this navigation path**
button. Selecting a source previews its directions; drawing changes only the displayed route.
The latest valid Chat route initially draws when its response arrives. Older Chat replies can restore
their own journey; the Navigation selector then switches between that journey and progression.
Selection is local to the Windows session. Both route sessions use the existing sourced-road solver,
map hierarchy, transport handoffs, current fares, affordability and access rules. Chat arrival and
the visited-stop command cannot complete progression stops. Progression panels always receive the
progression presentation, even while the map displays a Chat journey.

Research requires observed search completion and matching citations. Existing applicable coverage
is supplied first; a response with no new search may reuse only exact sourced nodes and edges with
their original research/expiry bounds. A model-supplied URL alone never establishes evidence.
The shared progression reserve remains protected. Unsupported geometry remains undrawn.
Transient explicit-Chat location context remains background only: it is not saved in the journey
or converted into a public reference node. Only the local solver attaches position to sourced roads.
No route restoration, map browsing, movement or drawing button calls a provider, acknowledges
pending game events or creates an automatic navigation ticket. No new provider tools, game input,
capture behavior, credentials, addon communication or deployment boundary is introduced.

## Validation

Fake subscription/API providers cover route parsing, observed research, exact cached reuse without
renewal, rejected unsourced geometry, disabled pathfinding and build/expiry/completion boundaries.
Temporary SQLite checks cover reply-specific persistence and preservation of progression, pending
events and provider state across Chat, restart and background navigation. Native button regressions
switch the map both ways, check hidden metadata and preview persistence, and assert zero provider
calls and unchanged progression completion. Generated native window previews are separate from
in-game testing and authenticated live research.
