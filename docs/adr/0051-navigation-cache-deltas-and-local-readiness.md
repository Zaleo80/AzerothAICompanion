# ADR 0051: Navigation cache deltas and local readiness

## Decision

The Product Owner reported new directions labeled as previous, missing map paths and navigation
requests lasting several minutes. Navigation keeps its existing separate provider operation,
local solver, exact-client source checks, immutable jobs and one bounded repair. This change
does not add a transport, change consent or create work from missing coverage.

Navigation supplies a focused observation projection: character/client/map identity, quest
identity and readiness, party/profession context, known spell and carried item identities, and
travel access, fares and cooldowns. Full item tooltips, trainer offers, recipes, auctions and
other assessment-only sections are excluded. Selected destinations and the complete sourced
public graph retain their evidence. Computed duplicate node positions and classifications are
omitted from serialization; road bends and requirements remain intact. Navigation requests use
low reasoning effort and request only missing/changed nodes and edges with all ordered stops.

Windows resolves references to exact cached node IDs and merges the graph locally. With no
observed search, every supplied public fact must exactly match applicable cached evidence;
changed geometry or newly exempted non-travel actions are rejected. Reuse retains original
citations and conservative expiry and never claims a new search. Chat journey parsing remains
independent and does not inherit progression graph data through this delta contract.

Partial objective counters do not block navigation waiting for an assessment they never
schedule. Quest membership/readiness changes, supported major events, revision readiness and
assessment uncertainty still gate it. When an initial position is unavailable, the first usable
position retries local plotting; movement leaves an already usable journey stable. No position
sample requests inference or renews evidence.

An unmapped final approach to a nearby manual destination does not erase the supported journey.
Within the existing six-percent public-road projection bound, Windows can plot the actual roads
toward that destination while leaving the final gap undrawn and explicitly unmapped. That route
remains incomplete and needs evidence; it never creates automatic arrival or stop completion.
Arrival and flight-learning stops retain the stricter approach bound. The coordinate-free coverage
report still records these unresolved approaches. They alone do not spend a repair turn when
the public graph already reaches the vicinity of every manual stop; missing roads or transitions
between those approaches still qualify for the single authorized repair.

Completed current directions are published separately from an older plotted journey when
replacement geometry is incomplete. They are not labeled previous and cannot restore unrelated
old paths. Subsequent pending work retains those completed directions and their display age.
Source history, explicit historical drawing and completion boundaries remain intact.

## Validation

Fake-provider and generated fixtures cover cached delta resolution, citation/expiry retention,
rejection of new facts without search, compact input, independent Chat journeys, ordinary quest
progress, readiness changes and the first available position. Required Release build and full
test results, published dependency checks and any authenticated research/native rendering checks
are recorded separately in the navigation validation artifact.
