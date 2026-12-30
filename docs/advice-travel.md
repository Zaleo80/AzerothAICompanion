# Connecting local travel to ordered advice

## Street and building surfaces

The first two reviewed full city extents are Stormwind and Dornogal in Mainline 12.1.7.71586.
Their exact [map assignments](https://wago.tools/db2/UiMapAssignment?build=12.1.7.71586)
select terrain and placed building records. No player, route, quest or NPC coordinates enter
the packer. It records source file IDs and hashes in the archive index. The development
reader and all original assets stay outside the application. This supplement contains
derived connectivity only. The existing road grid and Forever inputs remain independent.

Use the [terrain prerequisites](retail-isolation.md#mainline-terrain-preview) and
[Recast 1.6.0](https://github.com/recastnavigation/recastnavigation/tree/6dc1667f580357e8a2154c28b7867bea7e8ad3a7/Recast)
with Zig 0.14.1 outside the checkout. Use a private development directory for the DLL.
The runtime does not link Recast. The extraction uses the same placement convention as
Build-RetailTerrain.py. Compare the [material flags](https://github.com/TrinityCore/TrinityCore/blob/master/src/tools/vmap4_extractor/wmo.h)
and [collision selection](https://github.com/TrinityCore/TrinityCore/blob/master/src/tools/vmap4_extractor/wmo.cpp).
Run the following in PowerShell with the indicated paths set.

```powershell
$code = (Get-ChildItem "$recast/Recast/Source/*.cpp").FullName
zig c++ -shared -std=c++17 -O2 -I "$recast/Recast/Include" scripts/CitySurfaces.cpp $code -o "$scratch/CitySurfaces.dll"
python -B scripts/Prepare-RetailCities.py $casc $retail "$scratch/CitySurfaces.dll" "$scratch/cities.zip"
```

The grid uses half-yard columns and one-eighth-yard height bands. The offline Recast
pass excludes terrain holes and liquid cells, uses a 40 degree slope limit, 2.5 yards
of headroom, a 0.75 yard step limit, ledge filtering and one cell of erosion. Only
reciprocal cardinal links are retained. The model omits dynamic obstacles, doodads,
phase access and actual player movement. It is an estimate. Components smaller than
128 cells are discarded. The base terrain remains the fallback outside these extents
and when no city surface walk is available.

The solver requires a common component for each walk and checks vertical separation
when an observed height is available. Walks meeting at an explicit action on different
floors are shown separately with an unresolved transition. Proximity never confirms
an action or the portal unlock. No segment is drawn across the missing floor change.

## Riding, swimming and flight

The Mainline 12.1.7.71586 and Forever 1.60.1.71619 archives were checked separately
for generated API documentation files 4637144, 4637296 and 5524528. Mainline also
uses 4637160. The collector reads the active mount, outdoor status, [speed components](https://warcraft.wiki.gg/wiki/API%3AGetUnitSpeed)
and [swimming state](https://warcraft.wiki.gg/wiki/API%3AIsSwimming). The active
ground speed competes on a solved dry first leg within the observed map. A measured
mounted swim speed can change the water portion of an existing first leg. It cannot
turn water into land or open an unverified crossing. Unsuppressed equipment is a
lookup lead only. The client observations do not establish an active water-walking
effect from the equipped item alone.

Only the Retail adapter supplies personal flight. Skyriding requires a usable,
active collected flying mount, [local flight support](https://warcraft.wiki.gg/wiki/API%3AIsAdvancedFlyableArea),
the style unlock and a positive [player gliding capability](https://warcraft.wiki.gg/wiki/API%3AC_PlayerInfo.GetGlidingInfo).
Steady flight requires the character actually flying on a mount without gliding,
a flyable area and a measured flight speed. The unmounted state is deliberately
conservative. No inferred unlock based on class, level, continent or journal
ownership is carried forward. The queries never change journal filters.
Mount, indoor and gliding changes refresh travel observations locally. Restricted,
missing, expired and logout observations do not grant flight access.

The local solver compares a usable mount with ground and transport routes for the
current departure on the observed map. The airborne time weight uses a five-second
allowance and 20 yards per second for Skyriding or measured steady flight speed.
It is an estimate. A city landing requires a
clear column near the destination and an independently solved walk. Outside the
reviewed city surfaces a same-zone option can accompany the ground fallback
without claiming a landing. No airborne line, flight path unlock, new event or
extra provider call is generated.

Personal portal requirements pair each travel ability with its matching readiness
token. The navigation request distinguishes fixed destinations and self travel
from temporary gateways and summons that require a group. Class alone grants no
access.

## Local travel profile and route comparison

The native planner captures access, travel observations, current quotes, reserved
gold and sourced transfers for one departure. The optional profile projection
keeps coordinates out of the comparison. It records the client build, reference
revision and evaluation time. Learned flight points keep their original sources
and dates. The journal counts visible entries, including usability when every
entry has a public flag. These counts describe the journal at its observation
time. Current ground, swimming and flight speeds require separate departure
evidence. The Skyriding speed is the planning estimate described above.

The Retail adapter can observe area support and a style unlock while on foot.
A missing or restricted flag remains unknown. Even positive flags do not
establish personal flight. The solver still needs the active mount checks and
a suitable landing. Mount equipment alone never authorizes water walking.
Service modes identify candidate links before terrain, cost and timing checks.
Only sourced portal abilities with matching observed readiness are listed.

With the desktop closed, use the existing local report command with an imported
character and a private output path.

```text
AzerothAICompanion.exe --navigation-report --character <id> --report <path-to-json>
```

For native routes the report includes `travelComparison`. Its selected route
drives the existing report and maps. Alternative solves run only on request,
with the same data revision, time, advice order, access and budget. They
exclude selected modes individually, test walking and ordinary swimming, and
test known-free travel when the selected journey includes a charge or unknown
fare. A learned taxi with an unknown fare remains eligible for normal routing.
It never qualifies as known-free. Different restrictions can produce the same
route. No variant changes the accepted plan or calls a provider.

- `segments` identify the original numbered advice step, maps, mode, source,
  duration, separate waiting time and fare. Internal path joins are omitted.
- `routedStops` counts stops reached by the graph. Use `connected`, `gaps` and
  `firstBlockedAdviceStep` to check continuity across floors and approaches.
  No count establishes in-game arrival or quest completion.
- `routedSeconds` includes waits and can describe a partial journey.
  `totalSeconds` requires a connected journey. `extraSeconds` compares two
  connected estimates only. Conditional terrain and phase access remain explicit.
- `knownCopper` is the known subtotal. Unquoted flights can carry an estimated
  range while `totalCopper` remains unknown. A city-only return appears
  separately as `uncostedReturn` and never competes on invented timing.

## Comparing stops during an assessment

The advisor can use `compare_travel` within an existing progression request.
With native routing enabled and an observed departure, eligible entries in
`sessionBrief.reusableDestinations` and `questAreas.observedStops` carry a
temporary `travelId`. Pass an ordered array of these strings in `stops`.
The identifiers expire with the turn and cannot bind an action in the final
answer. A newly proposed point with no local evidence still needs the ordinary
destination research and validation.

Windows compares that order using the captured character and pinned travel data.
The first blocked ordinal counts from one within the proposed list, independently
of preparation actions or multiple stops in a single advice step. A pending
turn-in stays conditional. A mode named Flight means a learned taxi service.
Only PersonalFlight represents independent flying. Unknown prices and missing
approaches retain the same meaning as in the local report.

Choose the activities by player priorities, prerequisites and available session.
When order is flexible the advisor can compare another sequence of the same
visits. The lookup retains estimates for at most three attempted orders per turn.
`sameStops` compares identical sets of temporary IDs. Changes are the current
estimate minus an earlier one. Total time needs two connected journeys. Total
cost also needs known fares throughout both journeys. Waits are included once.

If both routes break at the same point, `beforeGapOnly` compares just the visits
through the last common stop before the gap. This requires the same prefix
membership, endpoint and remaining sequence. Even the solved part of the leg
towards the gap is excluded. No difference establishes gameplay duration or
justifies overriding a dependency, dropping a goal or assuming a taxi is free.

The selected progression route supplies its own checks beside the affected
actions. These use the actual numbered destinations, independently of any
preview order or preparation steps. Missing approaches and unquoted fares
stay local. An unresolved floor transition is flagged at the entrance, even
when the next visit is the first blocked destination. Boarding removes the fare check for that ride. A previous route,
a different client or character, changed destinations and disabled routing
cannot supply these checks. Neither the saved advice nor completion changes.

The preview is advisory. It can inform the ordering of relevant activities and
highlight an uncertain transfer. It never saves a route, grants access, starts
a new request or changes the player's objectives. Chat, bank advice, setup and
dedicated navigation research do not receive the tool.

## Reading a crowded map

Red dots show the route to the next interaction. Orange and yellow dots show
the ground routes to later visits, including return walks. All ground legs
of a visit share its colour, even when separated by transport. On shared
streets the red dots are drawn last. At an interaction the following walks
stay orange until the next visit becomes active. No line spans a transfer
or a gap in ground geometry.

For an unresolved arrival or floor change, a gold ring marks the end of the
solved walk, even when the stop marker lies beyond it. Neither the preview
nor the marker establishes a door, a floor connection or arrival.

Nearby service symbols can move a short distance to keep the player, numbered
stops and transport visible. Fine leaders point back to the original locations.
Select the visible symbol to open its details. Zooming recomputes spacing.

## Ask for help at a stop

The map shows **AI✦** only at the specific stop where the current local route
has an unresolved approach, walking connection or floor change. An unknown
fare, conditional quest or approximate marker alone does not show the button.
It disappears when the route resolves. The other markers remain available.
Click **AI✦** to send one question directly to the current character's Chat. The question names the selected stop and its
source map, keeps conditional quest phases explicit and asks for landmarks,
entrances, levels and access details. The separate **AI✦** beside an advice
step still attaches that step to a draft for a question of your own.

The map button uses the original stop identity even when nearby markers have
been separated for readability. It rechecks the character, client, current
step and eligible location before sending. A pending Chat request prevents
another send. The existing Chat draft, attached images and saved-note choice
are separate from the map question. Browsing, hovering, panning and route
updates do not request help. The reply appears in Chat and does not confirm
arrival or completion.

## Returns to a bound city

A verified arrival continues to compete in the existing solver with its cooldown,
one-use resource and fare budget. If no arrival is available, a unique exact city
match can offer a ready Hearthstone for an incoming leg that takes at least two
minutes by the alternative or has no solved alternative. The two-minute cutoff is
a display heuristic. No exact time saving is known. The departure can be shown at
the preceding action. The city is never converted to an arbitrary inn or an
arrival marker. A new position inside that city invalidates the return and supplies
the route origin. The existing navigation request distinguishes entrances, interior
services and sourced landings without changing the advice request or its triggers.

Before a navigation network exists, a transfer lookup can reuse previously
cited advice markers as manual stops. The host checks character ownership,
client, lifetime, selected action, phase, exact identity and coordinates.
These markers cannot establish new access rights, automatic arrival or
transfer evidence. The combined result keeps the earliest evidence expiry.

## Keeping partial journeys useful

The terminal transfer pass runs only for a remaining crossing between physical
worlds. It keeps existing direction, faction, requirements, source and cost
checks. A reachable service ending on the target map within 1,200 yards may
end the display at the real arrival with the onward walk unresolved. With
no first route, a departure within 250 yards may show its independently
solved onward journey from the station. The approach is explicitly missing.
No straight line bridges the missing part. The entrance notice and actual
transfer are anchored separately on the map.

An observed objective-area hint without a measured height can use a connected
street within one base terrain cell (100/24 yards). Named contacts and transport
endpoints retain the two-yard city bound. The original hint stays in place and
walking there cannot complete the quest.
