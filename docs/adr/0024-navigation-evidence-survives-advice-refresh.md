# ADR 0024: Navigation evidence survives advice refresh

The manual spending-limit input mentioned below was removed by
[ADR 0059](0059-remove-character-spending-limit.md). Eligibility still uses observed funds and the
shared justified reserve; merged research never renews evidence or creates a request.

An ordinary successful assessment returned a current quest destination with zero edges. Replacing the entire saved graph discarded still-valid road and transport evidence, so the map could no longer attach the player's position. A second failure occurred when an assessment returned no graph but changed the exact next-step prose: the advice fingerprint blocked reuse of the retained network.

## Evidence and itinerary lifetimes

The existing observation engine now merges compatible sourced connections when accepting a navigation update. The incoming graph owns stops, order, reserve, opportunities and advice/goal binding. Previous stops are never merged into a new itinerary. Only validated, unexpired evidence for the exact same client key survives. Equivalent nodes may be aliased only at the same map, matching name/access identity and effectively identical sourced coordinates. This remaps identifiers without drawing a connector. Changed node locations or access identities invalidate their old incident edges. Incoming edge identities take precedence. Merges must still pass all public graph bounds and citation validation.

The combined evidence retains the oldest research timestamp and earliest expiry; an advice refresh cannot renew old roads or fares. A separate update timestamp permits navigation-only updates to invalidate the in-memory plot. Learned access, current directional quotes, money, spending limit and Hearthstone eligibility continue to be evaluated from observations by the existing local planner. No live research request is added by a merge, import, map position update or rendering.

If no graph accompanies new advice, the planner can rebind a connected prefix of current numbered quest actions to current grounded quest pins, retained objective identities and existing exact road endpoints. It does not reuse old service stops or infer new service destinations from prose. A removed quest, changed phase, newly researched location or changed goals cannot resurrect an old itinerary. Missing later coverage remains explicit in Navigation while a valid earlier route stays visible. Geometry remains approximate sourced coverage, not a complete verified world routing database.

## Hearthstone observation and callout

Real imported observations showed a named bound inn and `owned=false` while the separate supported inventory collector observed the carried Hearthstone. The convenience `PlayerHasHearthstone` query therefore cannot establish absence from a missing return. The collector now also checks current supported bag item observations against the client's public `HEARTHSTONE_ITEM_ID` constant, without guessing localized names or embedding an item number. It observes the actual bag slot cooldown, with the existing item cooldown API as an alternative, and identifies spell information independently. Missing identity/cooldown results remain unknown with a diagnostic; public restricted values are never bypassed. The read-only APIs are documented in the [current client Container API source](https://github.com/Gethe/wow-ui-source/blob/forever/Interface/AddOns/Blizzard_APIDocumentationGenerated/ContainerDocumentation.lua).

When the selected affordable journey actually uses a supported Hearthstone edge, its origin map shows a schematic dashed action line to a native Hearthstone icon about 200 screen pixels from the action's start. The icon stays inside the current map, scales with DPI and labels any required cooldown wait and bound destination. It is an action callout, not a terrain path, world coordinate or automated use. It is absent on unrelated maps and when ownership, binding or readiness is unknown. The existing destination X rule is unchanged.

## Validation

Fake-provider assessment tests persist sparse and absent navigation responses through SQLite and reopen the saved character, proving that current quest routes survive while old service stops do not. Additional cases cover source expiry/client isolation, changed coordinates, aliases, budget ownership and removed/currently relocated quest destinations. Fake Lua APIs cover an empty convenience result with a real bag item, slot cooldown/ready/unknown states and unavailable observations. Rendering/layout and existing transport/session tests run without real game input, screen capture or provider calls. Published dependency checks, real executable replacement, approved addon installation and actual in-game data verification are reported separately.
