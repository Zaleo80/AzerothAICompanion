# ADR 0093: Local quest-map destinations and rejected navigation replies

On 2026-12-09 the Product Owner reported advice with a visible Dun Algaz destination but no
drawn path, with local refresh and navigation research returning to the same status.

Local native routing can approach an unambiguous supported quest-map marker for the exact
quest and phase required by an accepted action when no current research binding or matching
navigation stop resolves it. A known ordered prefix of a compound action can be approached while
its later requirements remain unresolved; the action and journey remain incomplete, and no later
action can bypass that gap. A partial earlier research binding remains unresolved. Multiple conflicting
markers, another character's marker, a mismatched phase or an ineligible/completed objective
cannot supply this fallback. No quest names, IDs, regions or gameplay strategies are hardcoded.

The marker remains an approximate quest area, with its original observation timestamp and
game-map provenance. Native-only graph data identifies it as `game:quest-map`; public provider
networks cannot use this source. It never becomes web research, an exact spawn, arrival evidence,
checklist completion or an inference trigger. Research/scheduling identity remains independent
of local map observations. A grounded earlier prefix can be drawn while later destinations
remain unresolved. Terrain, transport eligibility, budget and previous-itinerary boundaries remain.

Navigation schemas and runtime validation share the same fixed modes, quest phases, completion
values, factions, geometry kinds and opportunity categories. A supplied navigation network that
fails validation rejects the completed provider reply rather than reporting successful research
and silently retaining an unchanged network. Citation/source and exact-build checks remain strict;
unsupported coordinates or prose in enum fields are never repaired into evidence. Existing
failure retention, manual actions, pacing, budgets and no-automatic-retry rules apply.

Native calculation and failure status describe the local operation or known-destination failure,
without repeatedly directing the player to refresh the same failed calculation. Missing later
facts do not turn a failed first walking connection into a request for terrain research.

Validation uses fake provider replies and generated character observations, plus the bundled
native Wetlands terrain. Read-only local replay of the reported position finds a native path to
the exported quest-map area. Authenticated research and an in-game smoke test are separate.
