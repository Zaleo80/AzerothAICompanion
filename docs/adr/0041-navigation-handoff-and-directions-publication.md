# ADR 0041: Navigation handoff and completed directions

## Observed failure

The Product Owner reported changed cross-map advice followed by unchanged navigation. The captured
advice selected three remote stops. Complete navigation replies with observed searches and citations
contained new directions, but no destination stops in their partial navigation networks. Publication
required complete map geometry, so the replies were retained in history while old directions stayed
on screen. Separately, quest-log row reordering alone made the assessed context appear changed;
automatic preparation could then discard the navigation ticket instead of waiting.

## Implementation correction

Compare active quests by their positive, unique quest identities and historical completion IDs as a
set. Row order is not a gameplay change. Status, membership, objective progress, readiness and all
other quest facts remain significant. Unknown or duplicate identities retain conservative comparison.
Comparison never changes stored observations or the immutable assessed baseline.

A matching changed-advice navigation ticket survives a temporary assessment/context barrier. The
barrier still prevents inference. A local journey, changed goals/destinations, disabled navigation,
complete reusable coverage or a consumed attempt can retire authorization as appropriate. No import,
coordinate, map movement or reference expiry creates new authorization. ADR 0039's cross-map rule,
exact-context readiness, serialization, pacing, backoff and hourly budget remain unchanged.

Completeness of written directions and completeness of plotted geometry are distinct. A completely
received, validated, applied response can publish its directions after observed research with valid
citations, or with complete existing sourced route coverage. It need not supply every missing road
to replace the navigation text. The publication records the captured destination, goals, client/build,
text fingerprint, request identity, completion time, sources and expiry. Cached evidence is not renewed.
An incomplete/failed response, ungrounded result or superseded plan cannot replace the last directions.
Explicit clearing remains clearing. Manual Chat cannot publish navigation or change the shared plan.

The renderer shows current published directions even when previous geometry is retained. The map
labels retained geometry `Previous route`; retained geometry cannot complete a current stop or
advertise a current ability. Unsupported roads remain absent, source provenance stays available,
and a partial research result still consumes its one-use automatic ticket. This does not introduce
automatic repeated research until a network is complete. Same-map presentation remains local-only.

## Verification

Fake-provider tests reproduce changed cross-map advice with quest-row shuffling during inference,
then require one automatic navigation request to publish its completed sourced directions with no
complete graph. They preserve pending routine events and the assessed baseline, and prevent repeat
requests. Other regressions cover real progress/status changes, duplicate identity uncertainty,
waiting tickets, changed goals, publication expiry and plan matching, persistence, and native text
rendering over retained geometry. Provider/search traces from the reported attempt are inspected
separately from automated tests. No new provider request is needed to diagnose the failure.

Deployment follows the existing staged portable smoke check, verified normal shutdown, executable
lease and atomic replacement procedure. Settings, data, uncertainty and opt-ins remain preserved;
no collector update or game reload is required.

