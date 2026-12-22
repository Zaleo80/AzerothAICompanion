# 0116 — Explicit player requests in Next steps

Accepted 2026-12-19.

An explicit instruction in character Chat to add work to Next steps creates a
character-owned commitment. Questions and marker requests alone leave the
checklist unchanged. This narrowly extends the separation of manual Chat and
progression in ADRs 0031 and 0076. Chat cannot replace the assessed itinerary,
acknowledge events or change goal weights through this operation.

The existing Chat request resolves references in context and returns structured
edits with literal excerpts from the current question. Windows validates the
batch and assigns stable IDs. Cancellation and completion target a captured ID
that must still be active. A local Cancel link and the existing checkbox also
work without a provider request. Supported quest phases can complete from
observations dated from the request onward. Manual confirmation never supplies
game evidence. Proximity, arrival, a new assessment, logout and a new session
do not by themselves resolve a commitment.

Windows prepends up to ten active requests in entry order, independently of
the configured limit on suggestions. An overflowing batch leaves existing
requests intact and reports the limit. The checklist and progression routing
share that numbering. Suggested actions retain their original confirmation
keys and strategic bindings. Independent Chat journeys omit these additions.

An explicitly bound Chat marker retains its original character, build, source,
eligibility and expiry. A missing or expired destination leaves the step active.
An existing authorized assessment may supply a newly researched destination
by request ID. Private floor pins cannot become outdoor stops. No new automatic
inference trigger, game communication, installation change or historical Chat
replay is introduced.
