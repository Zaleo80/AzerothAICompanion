# ADR 0097: Grounded destinations and Hearthstone departure alternatives

Date: 2026-12-14. Status: accepted scope correction from the Product Owner's navigation report.

The sleeping-bag journey appeared in advice without its map guidance. Original local request
evidence showed percentage coordinates outside the renderer's normalized range, with references
from an earlier client build and no observed search in the latest assessment. The malformed pins
were discarded while their structured destination keys and prose were accepted. Later explicit
navigation research established usable destination nodes, but omitted the bound inn as a transport
alternative. The Product Owner clarified that Hearthstone and learned flights should form the
fastest practical affordable journey; slower money-saving alternatives belong when funds are
insufficient after necessary reserves.

Both pin and navigation schemas now constrain x/y and shape coordinates to 0..1. Compact advice
instructions explain guide-percentage conversion and the difference between applicable cached
evidence and remembered URLs. An explicitly declared destination key must resolve to a valid
current-client sourced Point/Area pin in the captured research or the researched answer. Otherwise
reject the completed assessment and retain pending changes and prior guidance. Genuinely
unresolved destinations may keep empty keys; never infer coordinates to repair the response.
Client/build changes start a fresh provider thread instead of extending an earlier-build conversation.
Cached evidence keeps its original owner, source, observation date and expiry.

Existing authorized navigation work also checks whether an owned Hearthstone with known readiness
has a sourced arrival for its actual observed bind. A missing inn arrival is a transport fact even
when a slower cross-continent connection exists. Research supplies the cited inn node, cast duration
and exact bind/item edge; Windows enforces the observed bind, cooldown, one-use boundary and local
terrain approaches, then compares it with learned flights and other eligible travel. The existing
time-minimal solver and cumulative known-fare budget remain authoritative. Unknown flight fares
remain unknown and do not exclude learned eligible flights (ADR 0056).

Missing transport facts alone never create a new automatic ticket. Existing changed-advice tickets
and explicit manual actions retain readiness, pacing, budget, failed-batch and no-retry boundaries.
No player coordinates enter research, no proposed bind becomes an observation and no game input
is sent. No quest-, region- or profession-specific recommendation branch is introduced.

Validation uses fake provider responses and generated character evidence, including malformed
percentages, missing search evidence, cached pin ownership/build/expiry, changed-client threads,
and native Hearthstone-to-flight routes with sufficient and insufficient spendable funds. Any
authenticated research replay and in-game acceptance are reported separately.
