# ADR 0021: Local affordable navigation through shared advice

The manual spending cap described below was removed by
[ADR 0059](0059-remove-character-spending-limit.md). The solver now budgets from observed carried
funds after the shared justified reserve, preserving cumulative costs and uncertainty.

[ADR 0022](0022-observed-travel-and-stable-map-navigation.md) supersedes the manual travel options, continuous position replanning and briefing placement described in this initial phase.

The Product Owner requires a general route through the next three or four advice actions, affordable transport, the free Ironforge–Stormwind tram, useful profession/service stops and a visible map-local path. Provider prose alone did not supply a connected route. The native application now solves a bounded, sourced graph locally; no quest name or map-specific dispatch exists in the solver.

## Network and coverage

Public reference nodes, directed connections and map-local walking centerlines carry citation URLs. Accepted provider data requires observed search completion and matching citation provenance. An explicit reviewed-reference import uses the same bounded validator and persists only the network. It neither calls a provider nor changes assessment timestamps, pending events or gameplay observations. Networks bind to the exact client key, advice order and player goals, expire within seven days, and contain at most 512 nodes, 2048 edges, 12 physical stops across four advice actions and 64 incidental opportunities. Internal start projection adds at most one transient node and two edges.

Sources are partial reference coverage, not a verified terrain mesh, exhaustive travel database, live spawn feed or promise of a globally shortest world route. A route is fastest by estimated edge times among the sourced usable connections. Access walks and estimated waits belong in those times. Unknown fares never become free. Walk/mount edges require same-map sourced endpoint-inclusive geometry; transport crossings have no fabricated walking geometry. A nearby saved or opted-in visual position projects onto an existing road. The gap is stated; no line is fabricated from the private position to the road. Unsupported starts or later stops produce an explicit coverage message or connected prefix.

Every ground edge declares its cited geometry basis: Road, Trail, Access or Unknown. Endpoint itineraries, breadcrumb guides and unconfirmed shortcuts remain Unknown and are excluded by the shared solver and start projection on every map. Road bends are preserved vertex-for-vertex, including reverse traversal. Independent historical provider Path pins are not rendered as active routes, so they cannot bypass this boundary. A straight road can legitimately have two vertices, but a straight line between destinations alone establishes no road. This is a provenance requirement, not an automated terrain-verification claim; source coverage still needs research/review. There are no Dun Morogh, quest-ID or destination-specific road-repair rules in the product.

## One journey and budget

The solver keeps nondominated cumulative time/copper labels across the full ordered journey, preserving funds for later transfers rather than choosing each leg greedily. It applies the lesser of observed balance and the character spending limit, after the shared reserved amount. Unknown balance permits only free travel. Faction, learned flight endpoints, mount access, spell/item ownership and readiness constrain edges. Cooldown readiness is consumed once per journey. Manual readiness expires after two minutes and cannot be saved as permanent access. Walk, mount, flight, boat, zeppelin, tram, portal, hearthstone and map transitions share this mechanism; the tram is free in either direction. Research must still supply each real connection.

Mandatory stops preserve the shared advice order. Quest-phase changes and removed quests invalidate their old stops locally. Arrival stops can complete only from a fresh nearby position; reaching a quest pin never claims turn-in. Flight pickups require observed learned status or explicit local completion. The menu can mark the current physical stop visited. Profession opportunities require known eligible skill requirements and a sourced connected road; service opportunities must already be relevant selected advice. At most two are inserted within one total detour allowance (default 60 seconds, bounded to 300), with no extra fare. Their reason and added time are shown; resource references do not assert a current spawn.

## Separate requests and presentation

Navigation-only research captures the existing next steps, panels, goals and budget. Its policy and response normalization preserve them even if a provider returns unrelated replacement advice. It may update navigation and its network, but cannot acknowledge pending gameplay events or advance assessment baselines. New arrivals remain pending. Fingerprints prevent a result for older goals/advice from silently becoming the active route.

Native GDI+ draws the local walking route on each displayed map using thick red dashes and a painted X only at the primary destination, excluding transfers and incidental resources. Route visibility is independent of unrelated landmark filters. Written steps include transport transfers and access conditions. Local replanning remains available during AI recovery; the existing uncertain-request review still protects a new provider retry. This does not remove the provider recovery safeguard or infer that an uncertain request was free.

The selected provider, OAuth helper/keyring ownership, consent settings, batching and game-observation boundaries remain unchanged. Coordinates and local navigation changes never request or enter AI inference. Deployment stages and dependency-smokes the self-contained EXE, checks that the installed executable is closed, replaces it atomically, then starts a fresh desktop while retaining settings and character data.

## Validation

Fake-provider and generated-reference tests cover four-action cumulative budgets, unknown funds/fares/access, free tram directions, cooldown consumption/expiry, multiple maps, destination-only X, skill-gated bounded incidental detours, local completion, provenance, expiry/fingerprints and coherent separate requests with pending gameplay changes. A native map-filter regression checks route visibility and map switching. Provider research, published dependency smoke, real repeated executable launch, installation and any in-game travel verification are reported separately; automated tests use no live credentials, paid inference or game capture.


## Road access and evidence correction (1 December 2026)

A sourced destination beside an existing road can use a bounded nearby road-access projection for local routing. Only the sourced centerline is split; no off-road connector is added, final-approach time is excluded, and the original destination marker/completion identity stays intact. The UI explicitly asks for a manual final approach. Unknown geometry, cross-map shortcuts and reverse travel on one-way roads remain excluded. Uncovered later stops retain only the connected prefix and identify the coverage gap instead of claiming that travel is unaffordable. The failure message distinguishes missing connections, unconfirmed access, unknown fares and a constrained fare/cooldown budget.

Older explicit TaxiWindow/TaxiQuote unlock proof outranks a newer passive unknown hint on the same client key. Its original timestamp remains; it cannot renew a fare or cross a build boundary. This repairs cases where recent map hints hid already observed flight access.

Durable work intents now retain whether advice or navigation was running. A failed navigation request preserves fresh gameplay advice, while changed inputs still invalidate obsolete actions. Only the owning live work lane suppresses its in-flight intent's recovery warning in the UI. Reviewing recovery is explicitly shown before any request is sent. No uncertainty marker is cleared or request retried without the existing review, and movement/imports/missing coverage alone still do not schedule AI.
