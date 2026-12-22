# ADR 0107 — Reuse remaining stops and check interrupted work locally

The player authorized reducing repeated navigation and advice work, checking
interrupted requests for relevance, showing the reason and duration of active
work and measuring its result. This narrows the new-trip boundary in ADR 0039
and the recovery path for prior logout events. Ordinary major events, explicit
actions, failed-batch suppression, quiet periods and budgets remain unchanged.

On native terrain, removing completed actions creates no new navigation ticket
when all unfinished actions still resolve to the same ordered destinations
with matching quest phases and requirements. Reject partial coverage and
preserve the existing scheduling path when earlier work is pending. Local
solving still uses current access, cooldowns and budgets. This comparison
does not extend the lifetime of a node, route or citation.

For authorized native research, identify unresolved steps, missing inn evidence
and missing crossings using the same checks as the local planner. Send existing
step identities without private positions. Keep the complete ordered itinerary,
current constraints and applicable goals. Leave profile history, memory editing
and objective editing out of navigation. Keep objective source hashes in advice
and use request-owned lookups for detailed evidence and larger observations.

After an interrupted assessment of earlier logout events, a later confirmed
login can retain the plan when its relevant observations and build still match
and actionable steps remain. Preserve pending events and the interrupted ID.
Remember the deferred batch identity so routine updates do not restart it.
Fresh priority events change that identity. Recheck interrupted automatic
navigation and checklist tickets against current demand before sending.

Show the active character's reason and elapsed time independently of displayed
advice age. The local Request outcome debug event records provider duration,
serialized input bytes, reported token usage when available, research, citations,
candidate facts, step text changes or returned network size. This describes
the provider result before application. Byte counts exclude tool interactions,
instructions and output schemas and cannot predict subscription consumption.
