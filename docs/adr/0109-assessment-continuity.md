# ADR 0109 — Reconcile advice with the current journey

The player requested corrections based on the levelling session, including
timeout handling, reuse of local evidence and progress during assessments.

## Evidence and progress

An explicit structured destination may select a current sourced point or area
even when its nextStep flag was false. Require unique keys, a complete stop
and matching quest and phase for each promoted pin. Apply selection to the
itinerary view only. Keep the original flags, research dates and expiry.
Apply the normal phase supersession rule before checking refreshed points.
Translate an unknown opportunity dependency only if it names an explicit
earlier action dependency with exactly one opportunity. Run normal source,
cycle, constraint, objective and resource checks on the resulting graph.

For new steps, check relevant in-flight quest events from the request snapshot
within the same session. Only captured events are acknowledged. Confirmed
partial requirements and objective readiness for a planned turn-in can stay
local. They do not prove the turn-in. Independent major changes and relative
checklist lookahead retain their normal triggers.

## Provider and recovery

Prefer changed subjects and related facts over coincidental word matches.
Supply current location identities and phases. Prefer targeted proof lookups.
Keep exact observations on demand and summarize routine bag events. Use
medium effort for routine quest changes on an established structured plan.
Other assessments retain high effort. Chat and navigation retain low effort.

This revises the quarter-window rule of ADR 0108. Start the next authorized
assessment with fresh context when the final input reaches 15% of the reported
window. Repeated tool rounds had carried large history into subsequent turns.
This is a tuning choice, not a new inference trigger or a measured saving.

Narrow exception to ADR 0098: after an observed search on an advice turn
with this large an input, allow three minutes of inactivity for structured
output. Other turns retain two minutes. Keep the absolute ten-minute deadline,
turn isolation, a single bounded interrupt, uncertainty and failed-batch
suppression. Log elapsed time and reported usage on timeout. No partial message
can establish an answer. Historical timing can test a deadline, but cannot
predict whether the provider would have finished with more time.

Offline checks use supplied request projections and earlier owned receipts.
Never write a replay to character state or include private data in the package.
