# ADR 0043: Sourced map route continuity

The Product Owner reported written cross-map navigation with a start ring but no Hearthstone action
or walking overlays. Separate navigation requests already include the captured next steps, character
observations, sourced destination pins and cached road network. They return structured geometry;
native Windows rendering owns map drawing. No model-side map-drawing tool or inbound game channel is added.

Inspection of the completed response found missing destination stops and missing destination-side
walking connections. Completed directions remain independently publishable under ADR 0041. Navigation
instructions now explicitly preserve grounded destinations despite road gaps and require sourced local
segments on departure, transfer and destination maps. Unknown edges stay absent.

Public references add the eastern Elwynn road, Redridge approach/bridge and short settlement access
segments. They contain no quest objectives or preferred itinerary. The separate review document in
`vendor/travel/navigation-reference-review-20261201.md` records observed source inspection, exact-build
applicability, approximate geometry and unchanged conservative expiry. Local planning still selects one
affordable ordered journey using current observed access, bindings, cooldowns and shared budget.

Network merging recognizes a uniquely matching permanent access token at the exact same map position,
so different flight-master display names do not strand an existing sourced road. Different tokens,
positions, builds, ambiguity and expired evidence retain the existing conservative handling.

A first-leg from-anywhere Hearthstone callout uses the actual local origin, rather than a nearby road
projection. Native rendering projects the action onto visible parent maps. Walking geometry may project
between ancestor/descendant maps, but overlapping sibling map artwork no longer leaks unrelated roads
into a zone. Cross-map transitions and transport remain undrawn as walking lines.

Routine zone/map handoffs do not mark the shared advice as awaiting assessment. Movement never
schedules inference, so it must not suppress local route rebuilding while waiting for such an
assessment. Actual major events, revision readiness, changed quests/equipment and binding changes
retain the existing assessment barriers. A regression starts a new map session with an updated
zone and a transient fixture position but no saved coordinates, then requires the onward map paths
without research; a following quest event retains that route while assessment is pending.

Regression coverage reconstructs three grounded stops from a partial response and shared references,
requires a complete ordered journey with a current Hearthstone callout and walking overlays on all
relevant maps, and renders local/continent views for inspection. Separate tests cover permanent-token
node reuse, differing access identity and sibling-map clipping. Tests use fixture state, never game
capture or provider requests. Deployment preserves existing data, opt-ins and model selections.
