# ADR 0022: Observed travel facts and stable map navigation

The selected spending limit described below was retired by
[ADR 0059](0059-remove-character-spending-limit.md). Observed money and the shared justified reserve
now determine affordability; this does not relax access, cooldown or evidence requirements.

The Product Owner requires the application to use the character's money and learned flight paths, research normal travel facts, reason about upcoming costs through the existing LLM, and remove manual travel settings. Directions belong in a separate Navigation tab, visible only while the single Enable pathfinding option is enabled. Plot from the last planned location; do not continually reroute with position samples or intermediate transport zones. A transport handoff waits for arrival in the destination area.

## Evidence and budget

The existing supported collector reads explicit C_TaxiMap discovery flags on the current map and its public parent maps. At a manually opened flight window it reads current/reachable TaxiNodeInfo identities and directional TaxiNodeCost quotes. It never opens a window, buys a flight, calls protected movement, or infers learned access from a public marker. Missing/restricted flags stay unknown. The collector and Windows retain bounded per-character evidence across maps with original observation timestamps, isolated by exact client key. Unreachable flight-window rows alone do not establish an undiscovered node.

Available character.moneyCopper is used directly; zero is known zero. The existing selected spending limit still bounds affordability. The LLM derives reservedCopper and a justified total incidental detour allowance from shared goals, upcoming repairs/training/supplies, observed context and sourced costs. Retired manual reserves, access confirmations and readiness entries do not override game observations. Cooldown readiness comes only from bounded public spell/item cooldown observations, expires after two minutes, uses namespaced tokens and remains consumable once per journey. These are observations, not addon recommendations or automation.

Observed game fare quotes override only their direction, retain their observation time and expire after 24 hours or a relevant pricing-context change. Reputation, talents, Legacy and the collector's pricing revision invalidate old discounts. Reverse edges retain independently established reference prices; one quote cannot establish a reverse discount. Restricted or special-currency quotes are omitted. All travel state uses the existing observation/import path. Coordinates and transport-display samples never enter strategic travel evidence or cause inference.

## Public reference catalogue

The portable application embeds public factual records rather than fixed gameplay advice: 71 flight points, 69 sourced map coordinates and 296 published directional connections/list fares. Sources include Forever Quest Log, Forever WoW Map, existing Undying map references and the current patch 1.60.1 Wowhead travel guide. The catalogue records its source version, older build 70938, review time and citations. Relevant bounded records reach navigation research; the full catalogue does not accompany every request. A source-build mismatch or review older than seven days requires current-build verification by the existing research-capable provider. This is not a complete verified latest-build database, and two unlocated records have no invented coordinates. Public references never create learned-flight tokens.

## Presentation and lifecycle

Map → Enable pathfinding is the only travel settings control. Toggling it is local, per character and does not request AI. When disabled, the app hides the Navigation tab and route geometry, rejects explicit separate navigation work before provider invocation, omits the large graph schema/map-reference payload and rebuilds a provider conversation with the reduced policy. Normal gameplay advice remains available. Next steps omits the Navigation section; the new tab uses the native parchment/Markdown surface. Historical receipts are unchanged.

NavigationSession retains its plotted origin and geometry through routine position updates. Major gameplay/plan changes, cache expiry, local stop completion and a walking zone handoff can rebuild locally. Planned flight, boat, zeppelin and tram transfers latch the destination area; intermediate zones do not replace the plot, including after unrelated major observations while in transit. A supported taxi/vehicle end in that area, or walking arrival there when no direct vehicle flag exists, permits the handoff. This does not claim that every boat/tram has a public aboard flag or that a nearby boarding point proves the player boarded. Unknown transport evidence does not authorize a bypass. The player marker can continue updating independently. A red road-join ring clarifies the start of sourced geometry without inventing an off-road connector. The X remains only on the actual destination map.

Addon changes require explicit installation consent and one manual reload/login. Windows deployment preserves consent and character state, stages the self-contained executable, checks its dependencies and real replacement lifecycle, then replaces only a closed installed executable. Any separately authorized personal-pin removal belongs to that UI change and is reported independently.

## Validation

Fake API/provider and generated map tests cover discovery retention across maps/restarts/build changes, unknown flags, directional quotes and pricing invalidation, no coordinate leakage, public references not establishing access, optional detours/reserves from the shared plan, reduced disabled-pathfinding requests, separate tab visibility and transport destination handoffs. Full tests never contact a real provider or game. Published smoke, real repeated executable launch, actual addon installation, authenticated research and in-game travel verification are reported separately.
