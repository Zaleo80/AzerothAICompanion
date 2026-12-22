# ADR 0039: Research navigation only for cross-map journeys

## Decision

The Product Owner requested route updates only when main next steps require leaving the player's
current map. Same-map steps retain grounded destination markers and ordinary advice, without a
plotted path or a separate navigation research call. The native Navigation tab explains that the
markers are sufficient and disables its research button. Manual route requests for a confirmed
same-map plan are rejected before creating provider intent. Explicit research for unresolved
destinations remains available; unresolved maps never authorize automatic route research.

Windows classifies at most five current main actions from their existing plan pins and matching,
version-bound sourced navigation stops. It uses map identity, never player coordinates, viewport
selection or a hardcoded quest strategy. Alternative local/remote destinations remain unresolved
unless current evidence establishes a required cross-map journey. Automatic navigation still needs
a changed-destination ticket after successful advice and reuses sourced coverage before research.
A local or unresolved advice result creates no ticket; movement and map browsing cannot create one.
Existing local-only queued tickets are retired without deleting retained research or uncertainty.

For cross-map journeys, local roads on each relevant map still participate in the coherent route.
Same-map presentation intentionally supersedes retention of an earlier plotted journey under ADR
0036; the original advice, network and history remain saved. All other retention, event batching,
provider consent, request pacing, provenance and addon observation boundaries remain unchanged.
This changes the decision to request route research, not the cost of local rendering. Savings depend
on how often changed next steps would otherwise have required a separate navigation request.

## Validation

Fake-provider regressions cover zero provider calls for local steps, automatic cross-map gating,
unknown and alternative maps, ticket retirement, major-event advice and coordinate independence.
Native map regression covers preserved markers and no local route or quest-completion writes.
Build, test and staged portable smoke checks are separate from authenticated or in-game testing.
