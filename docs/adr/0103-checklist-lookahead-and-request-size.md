# ADR 0103 — Plan ahead from checklist progress and reduce repeated provider input

The player wants expected progress to stay local while useful actions remain.
Low remaining work is an additional trigger. It cannot block an independent
event, an explicit update or recovery. This revises the assessment triggers in
ADRs 0033 and 0092 for planned quest progress and explicit checklist changes.

Only a batch entirely explained by completed steps of the current character's
plan can be held. Match the exact quest and phase since creation. Removal needs
a matching turn-in. Keep events pending until a successful captured assessment.
Unmatched changes, reopened objectives, equipment, levels and lifecycle events
continue through ordinary scheduling. Movement and routine imports create no work.

Compare the square of remaining steps with completed steps. This allows the
reserve to grow with the plan without a fixed count. After the midpoint, also
consider whether observed completion pace would exhaust the plan within the
minimum request interval. Simultaneous checks supply no speed estimate.
Explicit checks create a plan-scoped ticket only in the lookahead or finished
window. Undo recomputes demand. A successful assessment consumes its captured
window, leaving later progress independent. Manual confirmation never becomes
game evidence. Retain the current plan during work and apply existing validation,
quiet time, character settings, pacing, hourly budget and failure boundaries.

Send historical outcome and evidence counts with immutable strategy_read
access to details. Keep source hashes, effective goal weights and constraints,
active recommendations and every quest objective. Refer to goals and checklist
text through the effective profile and numbered advice. Advertise only relevant
proposal tools and the three accepted development collections. Within each
lookup page, provenanceFrom references an earlier zero-based record with
identical serialized provenance. Filtering still uses original records.

Offline comparison of two earlier requests using o200k_base and compact JSON
estimated 67,773 to 47,589 tokens for turn input, 9,018 to 4,528 for tool
definitions and 27,568 to 19,245 for the same 85 lookup rows. This compares
projections, excluding instructions, output schema, repeated inference, search,
cache behavior and generated answers. It does not measure subscription usage.
