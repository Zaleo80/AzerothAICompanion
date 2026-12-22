# ADR 0066: Fixed public transport connections and destination landmarks

Status: Accepted by the Product Owner, 2026-12-05.

## Reviewed display references after a client patch

Build 71309 caused the exact-build display guard to hide transport POIs sourced for
71139, despite enabled Boat/reference filters. On 2026-12-05, separately review the
public 71309 UiMap, UiMapAssignment, TaxiPathNode and AreaTrigger CSV snapshots. Their
complete table bytes match the pinned earlier records; preserve both URLs, hashes and
snapshots in `vendor/travel/build-71309`. `reviewed-map-points.json` binds that evidence
to the explicit client key, retained service identities/restrictions and 29 display POIs.

Use the current TaxiPathNode stop/mooring coordinates for ship/tower markers, rather
than certifying the older terrain-derived dry approach. Portal/tram display points use
current AreaTrigger entrance thresholds. Keep per-point record IDs and coordinate roles.
Review matching map tables permits the existing display hierarchy/projection for that
specific build. Destination links retain explicit POI identities and current coordinates.
Keep faction/eligibility and user filters. ADR 0068 subsequently supersedes build-based
disabling of these public references.

This evidence does not certify terrain, portal landings, schedules, character unlocks,
game observations or completion. Native terrain remains pinned to build 71139 and its
source provenance remains unchanged. ADR 0068 subsequently permits continued native use
across client updates without certifying the terrain for a new build. Missing terrain cannot request model terrain repair or
automatic work on its own. Reconstruction/verification is development tooling only;
the portable application uses embedded review data without a download or addon change.

## Decision

The Product Owner requested boat routing through Darkshore, paths while in Darkshore,
fixed boat/zeppelin/portal POIs, and the selected transport's destinations in Selected POI.
Show and use only eligible friendly/neutral transport stops. Enemy stops are hidden;
neutral stops remain available to both factions. A landmark does not establish an unlock.

Extend the existing exact-build Shortest Path Forever import at commit
`06c540a994c72d355e9caf27f7054fb67c7e37fa` with the directed passenger stop order and
current-build route geometry from `Data/Routes.lua`. Its source is build 71139
TaxiPathNode. Preserve each dry boarding surface and height. Match region membership
using the source's client zone-cell lookup; overlapping artwork rectangles cannot
establish that a dock belongs to a neighbouring zone. Keep source URLs and archive hashes.

Boats and zeppelins join the same native walking/transport graph as learned flights
and sourced tram/researched connections. They do not require learned-flight tokens.
Preserve faction and any supplied access restrictions. A multi-stop loop supplies only
its real forward legs; through-service destinations retain their intermediate stops
without inventing a reverse service or requiring a transfer at every stop. Compare
alternatives under the existing whole-journey time and shared-budget solver.
The two current outer tram thresholds likewise supply the existing free Alliance
crossing in both directions, with a 200-second planning estimate. Its fixed public
connection does not expire with an unrelated researched road network.

Do not import upstream arrival/departure/period values derived from older Classic
server schedules. Use explicit planning estimates: 30 yards/second cruise from the
current route geometry, 60 seconds per intermediate stop, and 120 seconds boarding
allowance per selected service. Teleport jumps contribute no invented sea distance.
These are estimated planning weights, never a live schedule or observed boarding wait.
Known public crossings are free; learned flight fares retain their existing unknown
sentinel/known subtotal rules. Current sourced research can still add applicable facts.

Walking candidate edges are solved lazily using an optimistic distance bound that
accounts for both endpoints' full snap radius. Before publication, replace every
selected candidate with its directed native terrain path, or remove it if no path
exists and solve again. No bound edge, guessed connector or transport trajectory can
appear in a published route. Native geometry and directions still use one solver.

Fixed reference docks/towers list their outgoing destinations in Selected POI, from
the same data as routing. Reference/category filters, faction/class/level eligibility,
client matching and existing local selection apply even with pathfinding disabled.
The tram entrance references are Alliance-only. Other researched service pins keep
their existing selected-stop/explicit-Chat relevance rules; an altered pin cannot
impersonate a fixed reference.

The Product Owner additionally requested distinct transport-portal and dungeon/raid
entrance icons and clickable destination labels in Selected POI. Use separate native
arcane-portal and stone-entrance artwork and tooltip labels. Existing atlas-matched
entrances keep the entrance symbol even when an older pin used category Portal.
Destination actions resolve explicit sourced endpoint identities: a dock links to its
arrival dock, the tram to its opposite entrance, and a paired public portal to its
counterpart POI. Preserve the portal's separate routing landing coordinate. Activation
opens the destination's map, centers/highlights that POI and replaces Selected POI with
its details. Same-map destinations work as well. This is local browsing, with eligibility,
filters, plan ownership and completion boundaries unchanged; no browser, provider,
capture or game interaction is initiated. Do not infer identity by matching prose names.

For fixed portals, the Product Owner additionally requested routing through eligible
fixed landing coordinates. `Data/Portals.lua` mixes current AreaTrigger entrances with
older classic-db landing references. Revalidate each public paired portal against the
opposite current-build threshold: require the referenced landing within 24 yards and
10 yards in height, and its reciprocal landing near the current departure. Preserve
the original reference coordinates, older provenance and measured threshold offset;
this verifies the local landing area, not an observed exact arrival. The native solver
must still find its approach/onward cells. Publish no invented landing or road.
Only these revalidated public connections grant their scoped local fixed-portal token
to a matching character; enemy/unknown factions cannot obtain it. Other portals retain
their existing researched access requirements. Darnassus/Rut'theran are Alliance-only.
The documented one-way Alliance Skyborne Dalaran portal has no bundled Dalaran display frame/native
terrain, so retain that coverage gap instead of plotting a fabricated position.
No portal marker grants race/quest/spell access. Missing or restricted portal evidence
does not become unconditional access.
Dungeon/raid entrances and their local atlas remain the existing separate display.

Map browsing, filtering, POI selection and local solving never request inference,
alter the progression plan, complete stops, acknowledge events, change consent or
send input to the game. Keep Chat journeys, previous-route restoration, source
expiry, capture opt-ins and executable-lease deployment boundaries unchanged.
